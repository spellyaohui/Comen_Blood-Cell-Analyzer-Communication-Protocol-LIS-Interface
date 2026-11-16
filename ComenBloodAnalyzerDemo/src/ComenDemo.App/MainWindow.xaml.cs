using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ComenDemo.App.Models;
using ComenDemo.App.Services;
using ComenDemo.Protocol;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using NotifyIcon = System.Windows.Forms.NotifyIcon;
using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using ToolStripSeparator = System.Windows.Forms.ToolStripSeparator;
using ToolTipIcon = System.Windows.Forms.ToolTipIcon;

namespace ComenDemo.App;

public partial class MainWindow : Window
{
    private readonly ChannelMappingCache _channelCache = new();
    private readonly FileLogSink _fileLog = new();
    private readonly ObservableCollection<ResultRowViewModel> _results = new();
    private readonly ObservableCollection<LogRowViewModel> _logs = new();
    private readonly ObservableCollection<MappedResultLine> _mappings = new();
    private readonly ObservableCollection<EquipChannelBinding> _channels = new();
    private readonly ObservableCollection<LisSection> _sections = new();
    private readonly ObservableCollection<LisEquipment> _equipments = new();

    private InterfaceSettings _settings;
    private LisTcpServer _server;
    private bool _loadingUi;
    private bool _forceClose;
    private NotifyIcon? _trayIcon;

    private static string InstanceName =>
        (InstanceManager.Current ?? InstanceManager.Default).Name;

    public MainWindow()
    {
        InitializeComponent();

        Title = $"科曼血液细胞分析仪 - LIS 接口 [{InstanceName}]";

        // 窗口图标从 EXE 内嵌资源加载，不依赖外部文件
        var bmp = App.LoadEmbeddedIconBitmap();
        if (bmp != null)
            Icon = bmp;

        _settings = SettingsStore.Load();
        if (string.IsNullOrWhiteSpace(_settings.SampleQueryKey))
            _settings.SampleQueryKey = "SampleNo";

        _server = new LisTcpServer(_settings, _channelCache, _fileLog);

        ResultsGrid.ItemsSource = _results;
        LogGrid.ItemsSource = _logs;
        MappingGrid.ItemsSource = _mappings;
        ChannelGrid.ItemsSource = _channels;
        SectionCombo.ItemsSource = _sections;
        EquipCombo.ItemsSource = _equipments;

        InitTrayIcon();
        BindServerEvents();
        LoadSettingsToUi();
        UpdateContextTexts();
        LogPathText.Text = $"文件日志目录：{_fileLog.DirectoryPath}";

        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_settings.ConnectionString) && _settings.SectionNo > 0)
            {
                try
                {
                    await RefreshSectionsAsync(selectSectionNo: _settings.SectionNo);
                    await RefreshEquipmentsAsync(selectEquipNo: _settings.EquipNo);
                    if (_settings.EquipNo > 0)
                        await RefreshChannelsAsync();
                }
                catch (Exception ex)
                {
                    SettingsStatusText.Text = $"启动加载 LIS 失败: {ex.Message}";
                }
            }

            if (_settings.AutoStartListener && _settings.SectionNo > 0 && _settings.EquipNo > 0)
            {
                try
                {
                    await TryStartServerAsync(showErrors: false);
                }
                catch (Exception ex)
                {
                    ServerStatusText.Text = $"自动启动失败: {ex.Message}";
                    _trayIcon?.ShowBalloonTip(4000, $"科曼 LIS 接口 [{InstanceName}]",
                        $"自动启动失败：{ex.Message}", ToolTipIcon.Warning);
                }
            }
        }
        catch (Exception ex)
        {
            App.WriteCrashLog("MainWindow_Loaded", ex);
        }
    }

    private void InitTrayIcon()
    {
        var trayIcon = App.LoadEmbeddedIcon() ?? System.Drawing.SystemIcons.Application;

        _trayIcon = new NotifyIcon
        {
            Text = $"科曼 LIS 接口 [{InstanceName}]",
            Visible = true,
            Icon = trayIcon
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示主窗口", null, (_, _) =>
        {
            try { ShowFromTray(); } catch (Exception ex) { App.WriteCrashLog("TrayShow", ex); }
        });
        menu.Items.Add("停止服务", null, (_, _) =>
        {
            _ = SafeStopServerFromTrayAsync();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) =>
        {
            _ = SafeExitFromTrayAsync();
        });
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) =>
        {
            try { ShowFromTray(); } catch (Exception ex) { App.WriteCrashLog("TrayDoubleClick", ex); }
        };
    }

    private async Task SafeStopServerFromTrayAsync()
    {
        try { await _server.StopAsync(); }
        catch (Exception ex) { App.WriteCrashLog("TrayStopServer", ex); }
    }

    private async Task SafeExitFromTrayAsync()
    {
        try { await ExitApplicationAsync(); }
        catch (Exception ex)
        {
            App.WriteCrashLog("TrayExit", ex);
            try { Application.Current.Shutdown(); } catch { /* ignore */ }
        }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async Task ExitApplicationAsync()
    {
        _forceClose = true;
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        await _server.DisposeAsync();
        Application.Current.Shutdown();
    }

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_forceClose)
            return;

        e.Cancel = true;
        Hide();
        _trayIcon?.ShowBalloonTip(2000, "科曼 LIS 接口", "已最小化到托盘，服务继续运行。", ToolTipIcon.Info);
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
            Hide();
    }

    private void BindServerEvents()
    {
        _server.LogReceived += OnLog;
        _server.ResultReceived += OnResult;
        _server.MappingPreviewReceived += OnMappingPreview;
        _server.RunningChanged += running =>
            App.SafeUi(Dispatcher, () =>
            {
                StartServerBtn.IsEnabled = !running;
                StopServerBtn.IsEnabled = running;
                ServerStatusText.Text = running ? $"运行中 (端口 {_server.Port})" : "未启动";
                if (_trayIcon != null)
                    _trayIcon.Text = running
                        ? $"科曼 LIS 接口 [{InstanceName}] - 运行中 :{_server.Port}"
                        : $"科曼 LIS 接口 [{InstanceName}] - 未启动";
            });
    }

    private void LoadSettingsToUi()
    {
        _loadingUi = true;
        try
        {
            ConnectionStringBox.Password = _settings.ConnectionString;
            SettingsPortBox.Text = _settings.ListenPort.ToString();
            ServerPortBox.Text = _settings.ListenPort.ToString();
            BidirectionalCheck.IsChecked = _settings.Bidirectional;
            EnableWriteCheck.IsChecked = _settings.EnableResultWrite;
            AutoStartCheck.IsChecked = _settings.AutoStartListener;

            var matched = false;
            foreach (ComboBoxItem item in SampleKeyCombo.Items)
            {
                if (string.Equals(item.Tag?.ToString(), _settings.SampleQueryKey, StringComparison.OrdinalIgnoreCase))
                {
                    SampleKeyCombo.SelectedItem = item;
                    matched = true;
                    break;
                }
            }
            if (!matched)
                SampleKeyCombo.SelectedIndex = 0;
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private InterfaceSettings ReadSettingsFromUi()
    {
        if (!int.TryParse(SettingsPortBox.Text, out var port) || port < 1 || port > 65535)
            throw new InvalidOperationException("监听端口无效");

        var section = SectionCombo.SelectedItem as LisSection;
        var equip = EquipCombo.SelectedItem as LisEquipment;
        var sampleKey = (SampleKeyCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "SampleNo";

        return new InterfaceSettings
        {
            ConnectionString = ConnectionStringBox.Password.Trim(),
            ListenPort = port,
            Bidirectional = BidirectionalCheck.IsChecked == true,
            EnableResultWrite = EnableWriteCheck.IsChecked == true,
            AutoStartListener = AutoStartCheck.IsChecked == true,
            SampleQueryKey = sampleKey,
            SectionNo = section?.SectionNo ?? _settings.SectionNo,
            SectionDisplayName = section?.CName ?? _settings.SectionDisplayName,
            EquipNo = equip?.EquipNo ?? _settings.EquipNo,
            EquipDisplayName = equip?.CName ?? _settings.EquipDisplayName
        };
    }

    private void UpdateContextTexts()
    {
        var queryKeyText = _settings.SampleQueryKey switch
        {
            "TubeBarCode" => "试管条码",
            "SerialNo" => "流水号",
            _ => "样本号"
        };
        var text =
            $"实例={InstanceName}  小组={_settings.SectionNo}({_settings.SectionDisplayName})  " +
            $"仪器={_settings.EquipNo}({_settings.EquipDisplayName})  " +
            $"查询键={queryKeyText}  通道={_channelCache.Count}  " +
            $"双向={(_settings.Bidirectional ? "开" : "关")}  写库={(_settings.EnableResultWrite ? "开" : "关")}  " +
            $"自动监听={(_settings.AutoStartListener ? "开" : "关")}";
        HeaderContextText.Text = "协议：HL7 v2.3.1 + MLLP（起始 0x0B/0x1B 兼容，结束 0x1C）。" + text;
        ServerContextText.Text = text;
    }

    private void CollectPartialSettings()
    {
        var section = SectionCombo.SelectedItem as LisSection;
        var equip = EquipCombo.SelectedItem as LisEquipment;
        if (section != null)
        {
            _settings.SectionNo = section.SectionNo;
            _settings.SectionDisplayName = section.CName;
        }
        if (equip != null)
        {
            _settings.EquipNo = equip.EquipNo;
            _settings.EquipDisplayName = equip.CName;
            if (equip.SectionNo.HasValue && section == null)
                _settings.SectionNo = equip.SectionNo.Value;
        }
        _settings.ConnectionString = ConnectionStringBox.Password.Trim();
    }

    private async void TestConnectionBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var reader = new LisDbReader(ConnectionStringBox.Password.Trim());
            await reader.TestConnectionAsync();
            SettingsStatusText.Text = "连接成功";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"连接失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RefreshSectionsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshSectionsAsync();
            SettingsStatusText.Text = $"已加载 {_sections.Count} 个小组";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"刷新小组失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RefreshEquipBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await RefreshEquipmentsAsync();
            SettingsStatusText.Text = $"已加载 {_equipments.Count} 台仪器";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"刷新仪器失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RefreshChannelsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CollectPartialSettings();
            await RefreshChannelsAsync();
            SettingsStatusText.Text = $"已刷新通道绑定 {_channelCache.Count} 条";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"刷新通道失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void SaveSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ReadSettingsFromUi();
            if (settings.SectionNo <= 0 || settings.EquipNo <= 0)
            {
                MessageBox.Show("请选择检验小组和仪器", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // 端口属于其他程序/实例时拒绝保存，避免启动服务时才失败
            var portOwnedBySelf = _server.IsRunning && _server.Port == settings.ListenPort;
            if (!portOwnedBySelf && !InstanceManager.IsPortFree(settings.ListenPort))
            {
                MessageBox.Show(
                    $"端口 {settings.ListenPort} 已被占用（可能被其他实例或其他程序使用），请更换端口后再保存。",
                    "端口冲突", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings = settings;
            SettingsStore.Save(_settings);
            _server.ApplySettings(_settings);

            ServerPortBox.Text = _settings.ListenPort.ToString();
            await RefreshChannelsAsync();
            UpdateContextTexts();
            SettingsStatusText.Text = $"已保存 → {SettingsStore.SettingsPath}";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"保存失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void SectionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
            return;

        try
        {
            await RefreshEquipmentsAsync();
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"按小组刷新仪器失败: {ex.Message}";
        }
    }

    private async void EquipCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi)
            return;

        try
        {
            CollectPartialSettings();
            if (_settings.EquipNo > 0)
                await RefreshChannelsAsync();
        }
        catch (Exception ex)
        {
            SettingsStatusText.Text = $"刷新通道失败: {ex.Message}";
        }
    }

    private async Task RefreshSectionsAsync(int? selectSectionNo = null)
    {
        var reader = new LisDbReader(ConnectionStringBox.Password.Trim());
        var list = await reader.GetSectionsAsync();

        _loadingUi = true;
        try
        {
            _sections.Clear();
            foreach (var s in list)
                _sections.Add(s);

            var target = selectSectionNo ?? _settings.SectionNo;
            SectionCombo.SelectedItem = _sections.FirstOrDefault(s => s.SectionNo == target) ?? _sections.FirstOrDefault();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private async Task RefreshEquipmentsAsync(int? selectEquipNo = null)
    {
        var reader = new LisDbReader(ConnectionStringBox.Password.Trim());
        var section = SectionCombo.SelectedItem as LisSection;
        var list = await reader.GetEquipmentsAsync(section?.SectionNo);

        // 若按小组过滤为空，回退全部仪器，便于建档前联调
        if (list.Count == 0 && section != null)
            list = await reader.GetEquipmentsAsync();

        _loadingUi = true;
        try
        {
            _equipments.Clear();
            foreach (var eq in list)
                _equipments.Add(eq);

            var target = selectEquipNo ?? _settings.EquipNo;
            EquipCombo.SelectedItem = _equipments.FirstOrDefault(eq => eq.EquipNo == target) ?? _equipments.FirstOrDefault();
        }
        finally
        {
            _loadingUi = false;
        }
    }

    private async Task RefreshChannelsAsync()
    {
        CollectPartialSettings();
        if (_settings.EquipNo <= 0)
        {
            _channels.Clear();
            _channelCache.Clear();
            return;
        }

        var reader = new LisDbReader(ConnectionStringBox.Password.Trim());
        var bindings = await reader.GetChannelBindingsAsync(_settings.EquipNo);
        _channelCache.Replace(_settings.EquipNo, bindings);

        _channels.Clear();
        foreach (var b in bindings)
            _channels.Add(b);

        UpdateContextTexts();
    }

    private async void StartServerBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await TryStartServerAsync(showErrors: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"启动失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task TryStartServerAsync(bool showErrors)
    {
        var settings = ReadSettingsFromUi();
        if (settings.SectionNo <= 0 || settings.EquipNo <= 0)
        {
            if (showErrors)
                MessageBox.Show("请先在「接口设置」中选择检验小组和仪器并保存", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(ServerPortBox.Text, out var port) || port < 1 || port > 65535)
        {
            if (showErrors)
                MessageBox.Show("请输入有效端口号 (1-65535)", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        settings.ListenPort = port;
        _settings = settings;
        _server.ApplySettings(_settings);

        if (_channelCache.Count == 0 || _channelCache.EquipNo != _settings.EquipNo)
            await RefreshChannelsAsync();

        await _server.StartAsync(port);
        UpdateContextTexts();
    }

    private async void StopServerBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _server.StopAsync();
        }
        catch (Exception ex)
        {
            App.WriteCrashLog("StopServerBtn", ex);
            MessageBox.Show($"停止失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearLogBtn_Click(object sender, RoutedEventArgs e)
    {
        _logs.Clear();
        LogDetailBox.Clear();
        UpdateLogCount();
    }

    private void OpenLogDirBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_fileLog.DirectoryPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = _fileLog.DirectoryPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"打开失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LogGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogGrid.SelectedItem is LogRowViewModel row)
            LogDetailBox.Text = row.RawHl7.Replace('\r', '\n');
        else
            LogDetailBox.Clear();
    }

    private void OnLog(LogEntry entry)
    {
        App.SafeUi(Dispatcher, () =>
        {
            try
            {
                _logs.Insert(0, LogRowViewModel.From(entry));
                while (_logs.Count > 500)
                    _logs.RemoveAt(_logs.Count - 1);
                UpdateLogCount();
            }
            catch (Exception ex)
            {
                App.WriteCrashLog("OnLog", ex);
            }
        });
    }

    private void OnResult(ParsedResultItem result)
    {
        App.SafeUi(Dispatcher, () =>
        {
            try
            {
                _results.Insert(0, new ResultRowViewModel
                {
                    Time = DateTime.Now,
                    SampleId = result.SampleId,
                    PatientName = result.PatientName,
                    Sex = result.Sex,
                    TestMode = result.TestMode,
                    ItemCount = result.Items.Count,
                    MessageControlId = result.MessageControlId
                });
            }
            catch (Exception ex)
            {
                App.WriteCrashLog("OnResult", ex);
            }
        });
    }

    private void OnMappingPreview(IReadOnlyList<MappedResultLine> lines)
    {
        App.SafeUi(Dispatcher, () =>
        {
            try
            {
                _mappings.Clear();
                foreach (var line in lines)
                    _mappings.Add(line);
            }
            catch (Exception ex)
            {
                App.WriteCrashLog("OnMappingPreview", ex);
            }
        });
    }

    private void UpdateLogCount()
    {
        LogCountText.Text = $"共 {_logs.Count} 条记录";
    }

    private sealed class ResultRowViewModel
    {
        public DateTime Time { get; init; }
        public string SampleId { get; init; } = string.Empty;
        public string PatientName { get; init; } = string.Empty;
        public string Sex { get; init; } = string.Empty;
        public string TestMode { get; init; } = string.Empty;
        public int ItemCount { get; init; }
        public string MessageControlId { get; init; } = string.Empty;
    }

    private sealed class LogRowViewModel
    {
        public DateTime Time { get; init; }
        public string DirectionText { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
        public string Summary { get; init; } = string.Empty;
        public string RawHl7 { get; init; } = string.Empty;

        public static LogRowViewModel From(LogEntry entry) => new()
        {
            Time = entry.Time,
            DirectionText = entry.Direction switch
            {
                LogDirection.Inbound => "← 入站",
                LogDirection.Outbound => "→ 出站",
                LogDirection.Info => "ℹ 信息",
                LogDirection.Error => "✕ 错误",
                _ => entry.Direction.ToString()
            },
            Source = entry.Source,
            Summary = entry.Summary,
            RawHl7 = entry.RawHl7
        };
    }
}
