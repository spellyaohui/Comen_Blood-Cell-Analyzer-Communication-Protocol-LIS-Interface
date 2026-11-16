using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using ComenDemo.App.Models;
using ComenDemo.Protocol;

namespace ComenDemo.App.Services;

/// <summary>
/// LIS TCP 服务端：按设置中的小组/仪器处理 ORM 工单查询与 ORU 结果回传。
/// 收到 ORU 后做通道映射预览，并在开启「启用结果写库」时回写 ZKLIS.RequestItem。
/// </summary>
public sealed class LisTcpServer : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, TcpClient> _clients = new();
    private readonly ChannelMappingCache _channelCache;
    private readonly FileLogSink _fileLog;
    private InterfaceSettings _settings;
    private LisDbReader? _dbReader;
    private LisDbWriter? _resultWriter;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    public event Action<LogEntry>? LogReceived;
    public event Action<ParsedResultItem>? ResultReceived;
    public event Action<IReadOnlyList<MappedResultLine>>? MappingPreviewReceived;
    public event Action<string>? ClientConnected;
    public event Action<string>? ClientDisconnected;
    public event Action<bool>? RunningChanged;

    public LisTcpServer(InterfaceSettings settings, ChannelMappingCache channelCache, FileLogSink? fileLog = null)
    {
        _settings = settings.Clone();
        _channelCache = channelCache;
        _fileLog = fileLog ?? new FileLogSink();
        RefreshDbReader();
    }

    public bool IsRunning => _listener != null;
    public int Port { get; private set; }
    public InterfaceSettings CurrentSettings => _settings.Clone();
    public FileLogSink FileLog => _fileLog;

    public void ApplySettings(InterfaceSettings settings)
    {
        _settings = settings.Clone();
        RefreshDbReader();
    }

    private void RefreshDbReader()
    {
        _dbReader = string.IsNullOrWhiteSpace(_settings.ConnectionString)
            ? null
            : new LisDbReader(_settings.ConnectionString);
        _resultWriter = string.IsNullOrWhiteSpace(_settings.ConnectionString)
            ? null
            : new LisDbWriter(_settings.ConnectionString);
    }

    public async Task StartAsync(int? portOverride = null, CancellationToken cancellationToken = default)
    {
        if (IsRunning)
            await StopAsync();

        if (_settings.SectionNo <= 0 || _settings.EquipNo <= 0)
            throw new InvalidOperationException("请先在「接口设置」中配置检验小组和仪器");

        Port = portOverride ?? _settings.ListenPort;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _listener = new TcpListener(IPAddress.Any, Port);
        try
        {
            _listener.Start();
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            _listener = null;
            _cts.Dispose();
            _cts = null;
            throw new InvalidOperationException(
                $"端口 {Port} 已被占用（可能被另一个实例或其他程序占用），请在设置中更换端口。");
        }
        catch
        {
            _listener = null;
            _cts.Dispose();
            _cts = null;
            throw;
        }
        RunningChanged?.Invoke(true);

        Emit(LogDirection.Info, "LIS",
            $"服务已启动 端口={Port} 小组={_settings.SectionNo}({_settings.SectionDisplayName}) " +
            $"仪器={_settings.EquipNo}({_settings.EquipDisplayName}) 查询键={_settings.SampleQueryKey} " +
            $"通道缓存={_channelCache.Count} 写库={(_settings.EnableResultWrite ? "开" : "关")}");

        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
        await Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;

        foreach (var kv in _clients.ToArray())
        {
            kv.Value.Close();
            _clients.TryRemove(kv.Key, out _);
        }

        if (_acceptTask != null)
        {
            try { await _acceptTask; } catch (OperationCanceledException) { }
        }

        _cts?.Dispose();
        _cts = null;
        RunningChanged?.Invoke(false);
        Emit(LogDirection.Info, "LIS", "服务已停止");
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(token);
                var endpoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
                var clientId = Guid.NewGuid().ToString("N")[..8];
                _clients[clientId] = client;
                ClientConnected?.Invoke(endpoint);
                Emit(LogDirection.Info, "LIS", $"仪器已连接: {endpoint}");
                _ = Task.Run(() => HandleClientAsync(clientId, client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Emit(LogDirection.Error, "LIS", $"接受连接失败: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(string clientId, TcpClient client, CancellationToken token)
    {
        var endpoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        var buffer = new List<byte>();
        var readBuffer = new byte[8192];
        // 默认出站起始符；收到完整帧后改为与入站一致（0x0B 或 0x1B）
        var replyStartBlock = MllpFramer.StartBlock;

        try
        {
            // 关闭 Nagle，便于立刻回 ACK
            client.NoDelay = true;
            using var stream = client.GetStream();
            while (!token.IsCancellationRequested && client.Connected)
            {
                var read = await stream.ReadAsync(readBuffer, token);
                if (read == 0)
                    break;

                var chunk = new byte[read];
                Buffer.BlockCopy(readBuffer, 0, chunk, 0, read);
                buffer.AddRange(chunk);

                while (MllpFramer.TryExtractFrame(buffer, out var frame) && frame != null)
                {
                    replyStartBlock = frame[0];
                    var hl7 = MllpFramer.Unwrap(frame);

                    // 握手/心跳包：静默 ACK，不写 UI / 文件日志
                    var peek = Hl7Message.Parse(hl7);
                    if (Hl7ResultParser.TryGetHeartbeat(peek, out var hbControlId))
                    {
                        var ack = Hl7MessageBuilder.BuildAck(hbControlId);
                        await SendAsync(stream, ack, endpoint, replyStartBlock, token, silent: true);
                        continue;
                    }

                    Emit(LogDirection.Info, endpoint,
                        $"收帧 {frame.Length}B: {MllpFramer.ToHexPreview(frame)} " +
                        $"[起始={MllpFramer.DescribeByte(replyStartBlock)}]");
                    await ProcessMessageAsync(stream, hl7, endpoint, replyStartBlock, token);
                }

                // 缓冲过长仍无起始符：记日志后丢掉 1 字节，避免卡死/静默丢光
                if (buffer.Count > 0
                    && buffer.IndexOf(MllpFramer.StartBlockEsc) < 0
                    && buffer.IndexOf(MllpFramer.StartBlockVt) < 0
                    && buffer.Count > 4096)
                {
                    var junk = buffer[0];
                    buffer.RemoveAt(0);
                    Emit(LogDirection.Info, endpoint,
                        $"丢弃无法识别字节 {MllpFramer.DescribeByte(junk)}（缓冲已>{4096}B 且无 MLLP 起始符）");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Emit(LogDirection.Error, "LIS", $"处理连接异常 [{endpoint}]: {ex.Message}");
        }
        finally
        {
            _clients.TryRemove(clientId, out _);
            client.Close();
            ClientDisconnected?.Invoke(endpoint);
            Emit(LogDirection.Info, "LIS", $"仪器已断开: {endpoint}");
        }
    }

    private async Task ProcessMessageAsync(
        NetworkStream stream, string hl7, string endpoint, byte startBlock, CancellationToken token)
    {
        var message = Hl7Message.Parse(hl7);
        var msgType = message.MessageType;
        var controlId = message.MessageControlId;

        Emit(LogDirection.Inbound, endpoint,
            $"收到 {msgType} [小组{_settings.SectionNo}/仪器{_settings.EquipNo}]", hl7);

        if (msgType.StartsWith("ORU", StringComparison.OrdinalIgnoreCase))
        {
            await HandleOruAsync(stream, message, controlId, endpoint, startBlock, token);
            return;
        }

        if (msgType.StartsWith("ORM", StringComparison.OrdinalIgnoreCase))
        {
            await HandleOrmAsync(stream, message, controlId, endpoint, startBlock, token);
            return;
        }

        Emit(LogDirection.Info, "LIS", $"未处理的消息类型: {msgType}");
    }

    private async Task HandleOrmAsync(
        NetworkStream stream, Hl7Message message, string controlId, string endpoint, byte startBlock, CancellationToken token)
    {
        if (!_settings.Bidirectional)
        {
            Emit(LogDirection.Info, "LIS", "当前设置为单向模式，忽略 ORM 查询");
            var reject = Hl7MessageBuilder.BuildOrrResponse(
                Hl7ResultParser.GetOrmSampleId(message) ?? "",
                controlId,
                success: false);
            await SendAsync(stream, reject, endpoint, startBlock, token);
            return;
        }

        var sampleId = Hl7ResultParser.GetOrmSampleId(message) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(sampleId))
        {
            var reject = Hl7MessageBuilder.BuildOrrResponse(sampleId, controlId, success: false);
            await SendAsync(stream, reject, endpoint, startBlock, token);
            return;
        }

        WorkOrderInfo? order = null;
        try
        {
            if (_dbReader != null)
            {
                order = await _dbReader.FindWorkOrderAsync(
                    _settings.SectionNo,
                    sampleId,
                    _settings.SampleQueryKey,
                    token);
            }
        }
        catch (Exception ex)
        {
            Emit(LogDirection.Error, "LIS", $"查询工单失败(小组{_settings.SectionNo}/{sampleId}): {ex.Message}");
        }

        if (order == null)
        {
            Emit(LogDirection.Info, "LIS",
                $"未找到工单 SectionNo={_settings.SectionNo} {_settings.SampleQueryKey}={sampleId}，回退示例 ORR");
            var fallback = Hl7MessageBuilder.BuildOrrResponse(sampleId, controlId, success: true);
            await SendAsync(stream, fallback, endpoint, startBlock, token);
            return;
        }

        var items = order.Items
            .Select(i => (
                Code: string.IsNullOrWhiteSpace(i.EName) ? i.ItemNo.ToString() : i.EName,
                Name: string.IsNullOrWhiteSpace(i.ItemName) ? i.EName : i.ItemName))
            .ToList();

        var orr = Hl7MessageBuilder.BuildOrrFromWorkOrder(
            order.SampleNo,
            controlId,
            order.PatientName,
            order.SexText,
            order.Age,
            order.PatNo,
            items);

        Emit(LogDirection.Info, "LIS",
            $"工单命中 {order.PatientName} 样本={order.SampleNo} 项目数={items.Count}");
        await SendAsync(stream, orr, endpoint, startBlock, token);
    }

    private async Task HandleOruAsync(
        NetworkStream stream, Hl7Message message, string controlId, string endpoint, byte startBlock, CancellationToken token)
    {
        var parsed = Hl7ResultParser.ParseOru(message);
        ResultReceived?.Invoke(parsed);

        var mapped = new List<MappedResultLine>();
        foreach (var item in parsed.Items)
        {
            // 优先用英文名（科曼 OBX 第二段），再回退完整 Code
            var channel = item.Name;
            if (!_channelCache.TryMap(channel, out var binding))
                _channelCache.TryMap(item.Code, out binding);

            mapped.Add(new MappedResultLine
            {
                ChannelCode = string.IsNullOrWhiteSpace(channel) ? item.Code : channel,
                ItemNo = binding?.ItemNo,
                ItemName = binding?.ItemCName ?? string.Empty,
                Value = item.Value,
                Unit = item.Unit,
                ReferenceRange = item.ReferenceRange,   // OBX-7 参考范围
                AbnormalFlag = item.AbnormalFlag        // OBX-8 异常标识
            });
        }

        MappingPreviewReceived?.Invoke(mapped);
        _fileLog.WriteMappingPreview(parsed.SampleId, parsed.TestMode, mapped);

        var mappedCount = mapped.Count(m => m.Mapped);
        var role = string.IsNullOrWhiteSpace(parsed.TestMode) ? "常规" : parsed.TestMode;

        // 未开启写库：仅预览
        if (!_settings.EnableResultWrite)
        {
            Emit(LogDirection.Info, "LIS",
                $"ORU 通道映射 成功={mappedCount}/{mapped.Count} 仪器={_settings.EquipNo}（仅预览，未写库；如需回写请在接口设置勾选「启用结果写库」）");
            var ack = Hl7MessageBuilder.BuildAck(controlId);
            await SendAsync(stream, ack, endpoint, startBlock, token);
            return;
        }

        // 开启写库但未配置连接串
        if (_resultWriter == null)
        {
            Emit(LogDirection.Error, "LIS",
                $"ORU 通道映射 成功={mappedCount}/{mapped.Count} 仪器={_settings.EquipNo}（已开启写库但未配置连接串，无法回写）");
            var ack = Hl7MessageBuilder.BuildAck(controlId);
            await SendAsync(stream, ack, endpoint, startBlock, token);
            return;
        }

        try
        {
            var r = await _resultWriter.ExecuteWriteBackAsync(
                parsed, mapped, _settings, _settings.EquipNo, _fileLog, token);

            Emit(LogDirection.Info, "LIS",
                $"ORU ({role}) 通道映射 成功={mappedCount}/{mapped.Count} 仪器={_settings.EquipNo}" +
                $" 回写 生成{r.Generated}条UPDATE 影响{r.Affected}行" +
                (r.ZeroAffected > 0 ? $" 0行命中={r.ZeroAffected}" : "") +
                (r.MultiAffected > 0 ? $" 多行命中={r.MultiAffected}" : "") +
                (r.Skipped > 0 ? $" 跳过={r.Skipped}" : "") +
                (r.Error != null ? $" 错误={r.Error}" : ""));
        }
        catch (Exception ex)
        {
            Emit(LogDirection.Error, "LIS", $"回写执行失败: {ex.Message}");
        }

        var ackOk = Hl7MessageBuilder.BuildAck(controlId);
        await SendAsync(stream, ackOk, endpoint, startBlock, token);
    }

    private async Task SendAsync(
        NetworkStream stream,
        string hl7,
        string endpoint,
        byte startBlock,
        CancellationToken token,
        bool silent = false)
    {
        var frame = MllpFramer.Wrap(hl7, startBlock);
        await stream.WriteAsync(frame, token);
        await stream.FlushAsync(token);

        if (silent)
            return;

        var msgType = Hl7Message.Parse(hl7).MessageType;
        Emit(LogDirection.Outbound, endpoint,
            $"发送 {msgType}（起始={MllpFramer.DescribeByte(startBlock)}）", hl7);
    }

    private void Emit(LogDirection direction, string source, string summary, string raw = "")
    {
        var entry = new LogEntry
        {
            Direction = direction,
            Source = source,
            Summary = summary,
            RawHl7 = raw
        };
        _fileLog.Write(entry);
        LogReceived?.Invoke(entry);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
    }
}
