using System.Data;
using System.Globalization;
using System.Text;
using ComenDemo.App.Models;
using ComenDemo.Protocol;
using Microsoft.Data.SqlClient;

namespace ComenDemo.App.Services;

/// <summary>
/// ZKLIS 结果回写。执行参数化 UPDATE，带事务和影响行数校验。
/// 回写隔离靠 WHERE SectionNo + SampleNo + ItemNo + ReceiveDate + TestTypeNo。
/// 适配科曼 ORU^R01：样本号取自 OBR-3/PID-3，质控按 TestMode 判断。
/// </summary>
public sealed class LisDbWriter
{
    private readonly string _connectionString;

    public LisDbWriter(string connectionString)
    {
        _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
    }

    public async Task<WriteBackResult> ExecuteWriteBackAsync(
        ParsedResultItem parsed,
        IReadOnlyList<MappedResultLine> mapped,
        InterfaceSettings settings,
        int equipNo,
        FileLogSink fileLog,
        CancellationToken cancellationToken = default)
    {
        var result = new WriteBackResult();

        if (IsQcSample(parsed))
        {
            fileLog.WriteResultWritePreview(
                $"回写跳过：质控样本 sampleId={parsed.SampleId}（QCData 暂未实现）",
                "质控样本回写走 QCData 表，当前未实现。");
            return result;
        }

        var sampleKey = parsed.SampleId;
        WorkOrderInfo? order = null;
        try
        {
            var reader = new LisDbReader(_connectionString);
            order = await reader.FindWorkOrderAsync(settings.SectionNo, sampleKey, settings.SampleQueryKey, cancellationToken);
        }
        catch (Exception ex)
        {
            fileLog.WriteResultWritePreview(
                $"回写前查工单失败 SectionNo={settings.SectionNo} {settings.SampleQueryKey}={sampleKey}",
                $"查工单异常: {ex.Message}");
            result.Error = ex.Message;
            return result;
        }

        if (order == null)
        {
            fileLog.WriteResultWritePreview(
                $"回写未找到工单 SectionNo={settings.SectionNo} {settings.SampleQueryKey}={sampleKey}",
                $"未找到 SectionNo={settings.SectionNo} {settings.SampleQueryKey}={sampleKey} 的工单，无法回写。");
            return result;
        }

        var parMap = order.Items.ToDictionary(i => i.ItemNo, i => i.ParItemNo ?? i.ItemNo);

        var sb = new StringBuilder();
        sb.AppendLine($"-- 样本={sampleKey}  病人={order.PatientName}");
        sb.AppendLine($"-- SampleNo={order.SampleNo}  ReceiveDate={order.ReceiveDate:yyyy-MM-dd}  SectionNo={settings.SectionNo}  EquipNo={equipNo}");
        sb.AppendLine($"-- 项目数={mapped.Count}  已映射={mapped.Count(m => m.Mapped)}");
        sb.AppendLine();

        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            foreach (var line in mapped)
            {
                if (!line.Mapped || !line.ItemNo.HasValue)
                {
                    sb.AppendLine($"-- SKIP 通道={line.ChannelCode} 值={line.Value}（未映射到 ItemNo，跳过）");
                    result.Skipped++;
                    continue;
                }

                var itemNo = line.ItemNo.Value;
                var parItemNo = parMap.TryGetValue(itemNo, out var p) ? p : itemNo;
                var reportDesc = string.Empty; // 检验描述留空，不回写异常标识
                var refRange = line.ReferenceRange ?? string.Empty;
                var reportValue = line.Value ?? string.Empty;
                var originalValue = double.TryParse(reportValue, NumberStyles.Any, CultureInfo.InvariantCulture, out var dv)
                    ? (double?)dv : null;

                sb.AppendLine($"-- 项目 ItemNo={itemNo} ParItemNo={parItemNo} {line.ItemName}  通道={line.ChannelCode}");
                sb.AppendLine($"--   OBX: 值={reportValue} 单位={line.Unit} 参考范围={refRange} 异常={line.AbnormalFlag}（ReportDesc留空）");
                sb.AppendLine("UPDATE RequestItem SET");
                sb.AppendLine($"    ReportValue   = @ReportValue,    -- '{EscapeSql(reportValue)}'");
                sb.AppendLine($"    ReportDesc    = @ReportDesc,      -- '{EscapeSql(reportDesc)}'");
                sb.AppendLine($"    RefRange      = @RefRange,        -- '{EscapeSql(refRange)}'");
                sb.AppendLine($"    HisValue      = @HisValue,        -- '{EscapeSql(reportValue)}'");
                sb.AppendLine($"    EquipNo       = {equipNo},");
                sb.AppendLine($"    OriginalValue = @OriginalValue    -- {(originalValue.HasValue ? originalValue.Value.ToString(CultureInfo.InvariantCulture) : "NULL")}");
                sb.AppendLine($"WHERE SectionNo   = {settings.SectionNo}      -- ★ 锁定本小组");
                sb.AppendLine($"  AND SampleNo    = @SampleNo         -- '{EscapeSql(order.SampleNo)}'");
                sb.AppendLine($"  AND ItemNo      = {itemNo}");
                sb.AppendLine($"  AND ReceiveDate = @ReceiveDate       -- '{order.ReceiveDate:yyyy-MM-dd}'");
                sb.AppendLine($"  AND TestTypeNo  = 1;");

                var rows = await ExecuteUpdateAsync(conn, transaction, settings.SectionNo, order.SampleNo,
                    itemNo, order.ReceiveDate, reportValue, reportDesc, refRange, equipNo, originalValue, cancellationToken);
                result.Generated++;
                result.Affected += rows;
                if (rows == 0) result.ZeroAffected++;
                else if (rows > 1) result.MultiAffected++;

                sb.Append($"-- 执行结果: 影响 {rows} 行 ");
                sb.AppendLine(rows == 1 ? "✓" : rows == 0 ? "⚠未命中" : "⚠多行命中");
                sb.AppendLine();
            }

            await transaction.CommitAsync(cancellationToken);
            sb.AppendLine($"-- 事务已提交。生成 {result.Generated} 条 UPDATE，共影响 {result.Affected} 行，跳过 {result.Skipped} 条，0行命中={result.ZeroAffected}，多行命中={result.MultiAffected}");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            sb.AppendLine($"-- 事务已回滚: {ex.Message}");
            result.Error = ex.Message;
        }

        fileLog.WriteResultWritePreview(
            $"回写执行 样本={sampleKey} SampleNo={order.SampleNo} 病人={order.PatientName} 生成{result.Generated}条UPDATE 影响{result.Affected}行 跳过{result.Skipped}条" +
            (result.ZeroAffected > 0 ? $" 0行命中={result.ZeroAffected}" : "") +
            (result.MultiAffected > 0 ? $" 多行命中={result.MultiAffected}" : "") +
            (result.Error != null ? $" 错误={result.Error}" : ""),
            sb.ToString());

        return result;
    }

    /// <summary>科曼质控判断：TestMode 含 QC / 质控 即视为质控样本。</summary>
    private static bool IsQcSample(ParsedResultItem parsed)
    {
        var mode = parsed.TestMode;
        if (string.IsNullOrEmpty(mode))
            return false;
        return mode.Contains("QC", StringComparison.OrdinalIgnoreCase)
            || mode.Contains("质控", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> ExecuteUpdateAsync(
        SqlConnection conn, SqlTransaction transaction,
        int sectionNo, string sampleNo, int itemNo, DateTime receiveDate,
        string reportValue, string reportDesc, string refRange,
        int equipNo, double? originalValue,
        CancellationToken cancellationToken)
    {
        // RequestItem 表带有 UpDate_RequestItem 触发器，SQL Server 不允许在不带 INTO 的
        // OUTPUT 子句上操作有触发器的目标表，故用表变量接收 OUTPUT 再 COUNT 取准确行数。
        const string sql = """
            DECLARE @Inserted TABLE(ItemNo INT);
            UPDATE RequestItem SET
                ReportValue   = @ReportValue,
                ReportDesc    = @ReportDesc,
                RefRange      = @RefRange,
                HisValue      = @HisValue,
                EquipNo       = @EquipNo,
                OriginalValue = @OriginalValue
            OUTPUT inserted.ItemNo INTO @Inserted(ItemNo)
            WHERE SectionNo   = @SectionNo
              AND SampleNo    = @SampleNo
              AND ItemNo      = @ItemNo
              AND ReceiveDate = @ReceiveDate
              AND TestTypeNo  = 1;
            SELECT COUNT(*) FROM @Inserted;
            """;
        await using var cmd = new SqlCommand(sql, conn, transaction);
        cmd.Parameters.Add("@ReportValue", SqlDbType.VarChar, 40).Value = reportValue;
        cmd.Parameters.Add("@ReportDesc", SqlDbType.VarChar, 100).Value = reportDesc;
        cmd.Parameters.Add("@RefRange", SqlDbType.VarChar, 180).Value = refRange;
        cmd.Parameters.Add("@HisValue", SqlDbType.VarChar, 20).Value = reportValue;
        cmd.Parameters.Add("@EquipNo", SqlDbType.Int).Value = equipNo;
        cmd.Parameters.Add("@OriginalValue", SqlDbType.Float).Value = (object?)originalValue ?? DBNull.Value;
        cmd.Parameters.Add("@SectionNo", SqlDbType.Int).Value = sectionNo;
        cmd.Parameters.Add("@SampleNo", SqlDbType.VarChar, 20).Value = sampleNo;
        cmd.Parameters.Add("@ItemNo", SqlDbType.Int).Value = itemNo;
        cmd.Parameters.Add("@ReceiveDate", SqlDbType.DateTime).Value = receiveDate;

        var countObj = await cmd.ExecuteScalarAsync(cancellationToken);
        return countObj is int c ? c : 0;
    }

    /// <summary>异常标识映射：OBX-8（H/HH/L/LL/N）→ ZKLIS ReportDesc（带方括号）。当前回写留空，备用。</summary>
    private static string MapAbnormalFlag(string flag)
    {
        return flag?.Trim().ToUpperInvariant() switch
        {
            "H" => "[H]",
            "HH" => "[HH]",
            "L" => "[L]",
            "LL" => "[LL]",
            "N" => "",
            "" => "",
            _ => flag ?? ""
        };
    }

    private static string EscapeSql(string? s) => (s ?? "").Replace("'", "''");
}

public sealed class WriteBackResult
{
    public int Generated { get; set; }
    public int Affected { get; set; }
    public int Skipped { get; set; }
    public int ZeroAffected { get; set; }
    public int MultiAffected { get; set; }
    public string? Error { get; set; }
}
