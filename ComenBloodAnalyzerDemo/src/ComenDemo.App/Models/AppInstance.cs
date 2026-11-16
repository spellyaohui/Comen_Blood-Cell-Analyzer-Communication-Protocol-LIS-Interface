using System.IO;

namespace ComenDemo.App.Models;

/// <summary>
/// 一个运行实例的身份：独立配置、日志目录与单实例互斥体。
/// 默认实例沿用原有根目录，具名实例位于 instances\名称\。
/// </summary>
public sealed class AppInstance
{
    public string Name { get; init; } = "默认";
    public bool IsDefault { get; init; }
    public string DataDirectory { get; init; } = string.Empty;
    public string MutexName { get; init; } = string.Empty;

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public string LogDirectory => Path.Combine(DataDirectory, "logs");
}
