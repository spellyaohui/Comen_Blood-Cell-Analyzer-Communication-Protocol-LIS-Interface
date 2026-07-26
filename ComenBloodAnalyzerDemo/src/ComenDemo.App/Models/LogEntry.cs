namespace ComenDemo.App.Models;

public enum LogDirection
{
    Inbound,
    Outbound,
    Info,
    Error
}

public sealed class LogEntry
{
    public DateTime Time { get; init; } = DateTime.Now;
    public LogDirection Direction { get; init; }
    public string Source { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string RawHl7 { get; init; } = string.Empty;
}
