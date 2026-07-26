using System.IO;
using System.Text;
using ComenDemo.App.Models;

namespace ComenDemo.App.Services;

/// <summary>
/// 按日滚动文件日志：HL7 原文、通道映射与回写结果。
/// 目录：%LocalAppData%\ComenBloodAnalyzerDemo\logs\
/// </summary>
public sealed class FileLogSink
{
    private readonly object _sync = new();
    private readonly string _directory;

    public FileLogSink(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ComenBloodAnalyzerDemo",
            "logs");
        Directory.CreateDirectory(_directory);
    }

    public string DirectoryPath => _directory;

    public void Write(LogEntry entry)
    {
        try
        {
            var path = Path.Combine(_directory, $"comen-{DateTime.Now:yyyyMMdd}.log");
            var sb = new StringBuilder();
            sb.Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append('\t');
            sb.Append(entry.Direction);
            sb.Append('\t');
            sb.Append(entry.Source);
            sb.Append('\t');
            sb.Append(entry.Summary.Replace('\r', ' ').Replace('\n', ' '));
            if (!string.IsNullOrEmpty(entry.RawHl7))
            {
                sb.AppendLine();
                sb.AppendLine("--- HL7 ---");
                sb.AppendLine(entry.RawHl7.Replace('\r', '\n'));
                sb.AppendLine("--- END ---");
            }
            else
            {
                sb.AppendLine();
            }

            lock (_sync)
            {
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 文件日志失败不影响主流程
        }
    }

    public void WriteMappingPreview(string sampleId, string role, IReadOnlyList<MappedResultLine> lines)
    {
        var mapped = lines.Count(l => l.Mapped);
        var summary =
            $"通道映射 sample={sampleId} role={role} 成功={mapped}/{lines.Count}: " +
            string.Join("; ", lines.Select(l =>
                $"{l.ChannelCode}={(l.Mapped ? l.ItemName : "未映射")}={l.Value}{l.Unit}"));

        Write(new LogEntry
        {
            Direction = LogDirection.Info,
            Source = "LIS",
            Summary = summary
        });
    }

    /// <summary>
    /// 把回写 SQL 与执行结果写入日志文件（不进 UI）。
    /// </summary>
    public void WriteResultWritePreview(string summary, string sqlPreview)
    {
        try
        {
            var path = Path.Combine(_directory, $"comen-{DateTime.Now:yyyyMMdd}.log");
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            sb.Append('\t');
            sb.Append(LogDirection.Info);
            sb.Append('\t');
            sb.Append("LIS");
            sb.Append('\t');
            sb.Append(summary.Replace('\r', ' ').Replace('\n', ' '));
            sb.AppendLine();
            sb.AppendLine("--- 回写SQL与执行结果 ---");
            sb.AppendLine(sqlPreview.Replace('\r', '\n'));
            sb.AppendLine("--- END ---");

            lock (_sync)
            {
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 文件日志失败不影响主流程
        }
    }
}
