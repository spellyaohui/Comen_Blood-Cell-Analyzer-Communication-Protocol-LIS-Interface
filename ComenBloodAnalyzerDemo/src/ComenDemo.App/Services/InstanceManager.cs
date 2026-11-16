using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ComenDemo.App.Models;

namespace ComenDemo.App.Services;

/// <summary>
/// 多实例管理：实例命名、目录布局、已有实例枚举、空闲端口建议。
/// 实例名只影响数据目录与互斥体，窗口配置互相隔离。
/// </summary>
public static class InstanceManager
{
    private const string RootFolderName = "ComenBloodAnalyzerDemo";
    private const string InstancesFolderName = "instances";
    private const string DefaultDisplayName = "默认";
    private const string DefaultMutexName = @"Local\ComenBloodAnalyzerDemo_SingleInstance";

    public static AppInstance? Current { get; private set; }

    public static string RootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        RootFolderName);

    public static AppInstance Default { get; } = new()
    {
        Name = DefaultDisplayName,
        IsDefault = true,
        DataDirectory = RootDirectory,
        MutexName = DefaultMutexName
    };

    public static void SetCurrent(AppInstance instance) => Current = instance;

    /// <summary>把用户输入的名称解析为实例；「默认 / default」回落默认实例。</summary>
    public static AppInstance Resolve(string? rawName)
    {
        var name = SanitizeName(rawName);
        if (name.Length == 0 || IsDefaultAlias(name))
            return Default;

        return new AppInstance
        {
            Name = name,
            IsDefault = false,
            DataDirectory = Path.Combine(RootDirectory, InstancesFolderName, name),
            MutexName = DefaultMutexName + "_" + ShortHash(name)
        };
    }

    public static string SanitizeName(string? raw)
    {
        var name = (raw ?? string.Empty).Trim();
        if (name.Length == 0)
            return string.Empty;

        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        if (name.Length > 32)
            name = name[..32];
        return name.TrimEnd('.', ' ');
    }

    public static bool IsDefaultAlias(string name) =>
        name.Equals(DefaultDisplayName, StringComparison.OrdinalIgnoreCase)
        || name.Equals("default", StringComparison.OrdinalIgnoreCase);

    /// <summary>已有配置的实例名（含默认实例），用于选择弹窗下拉。</summary>
    public static IReadOnlyList<string> GetExistingInstanceNames()
    {
        var names = new List<string>();
        if (File.Exists(Default.SettingsPath))
            names.Add(Default.Name);

        var dir = Path.Combine(RootDirectory, InstancesFolderName);
        if (Directory.Exists(dir))
        {
            foreach (var sub in Directory.GetDirectories(dir))
            {
                if (File.Exists(Path.Combine(sub, "settings.json")))
                    names.Add(Path.GetFileName(sub));
            }
        }

        return names
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>建议下一个实例名：实例2、实例3……</summary>
    public static string SuggestInstanceName()
    {
        var existing = new HashSet<string>(GetExistingInstanceNames(), StringComparer.OrdinalIgnoreCase);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"实例{i}";
            if (!existing.Contains(candidate))
                return candidate;
        }
        return "实例" + DateTime.Now.ToString("HHmmss");
    }

    /// <summary>
    /// 具名实例首次创建时，继承默认实例的配置（连接串/小组/仪器等），
    /// 并分配一个空闲监听端口，避免与其他实例冲突。
    /// </summary>
    public static void EnsureInstanceConfig(AppInstance instance)
    {
        // 默认实例也落盘一份默认配置，便于其他实例枚举/避让端口
        if (!File.Exists(Default.SettingsPath))
            SettingsStore.SaveTo(Default.SettingsPath, SettingsStore.LoadFrom(Default.SettingsPath));

        if (instance.IsDefault || File.Exists(instance.SettingsPath))
            return;

        InterfaceSettings settings;
        try
        {
            settings = SettingsStore.LoadFrom(Default.SettingsPath);
        }
        catch
        {
            settings = new InterfaceSettings();
        }

        settings.ListenPort = SuggestFreePort();
        SettingsStore.SaveTo(instance.SettingsPath, settings);
    }

    /// <summary>探测本机端口是否可绑定（服务端监听用同一 IPAddress.Any）。</summary>
    public static bool IsPortFree(int port)
    {
        if (port < 1 || port > 65535)
            return false;

        TcpListener? probe = null;
        try
        {
            probe = new TcpListener(IPAddress.Any, port);
            probe.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        finally
        {
            try { probe?.Stop(); } catch { /* ignore */ }
        }
    }

    /// <summary>
    /// 从 start 起找一个既未被其他实例配置占用、当前也真正空闲的端口。
    /// </summary>
    public static int SuggestFreePort(int start = 5000)
    {
        var configured = new HashSet<int>();
        foreach (var settingsPath in EnumerateSettingsPaths())
        {
            var port = SettingsStore.TryReadListenPort(settingsPath);
            if (port.HasValue)
                configured.Add(port.Value);
        }

        for (var port = start; port <= 65535; port++)
        {
            if (configured.Contains(port))
                continue;
            if (IsPortFree(port))
                return port;
        }
        return start;
    }

    private static IEnumerable<string> EnumerateSettingsPaths()
    {
        if (File.Exists(Default.SettingsPath))
            yield return Default.SettingsPath;

        var dir = Path.Combine(RootDirectory, InstancesFolderName);
        if (!Directory.Exists(dir))
            yield break;

        foreach (var sub in Directory.GetDirectories(dir))
        {
            var path = Path.Combine(sub, "settings.json");
            if (File.Exists(path))
                yield return path;
        }
    }

    private static string ShortHash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value.ToLowerInvariant()));
        return Convert.ToHexString(bytes, 0, 8).ToLowerInvariant();
    }
}
