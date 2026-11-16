using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ComenDemo.App.Models;

namespace ComenDemo.App.Services;

public static class SettingsStore
{
    private const string EncPrefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ComenBloodAnalyzerDemo.ZKLIS.Conn.v1");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>当前实例的配置文件路径（每个实例独立）。</summary>
    public static string SettingsPath => (InstanceManager.Current ?? InstanceManager.Default).SettingsPath;

    public static InterfaceSettings Load() => LoadFrom(SettingsPath);

    public static InterfaceSettings LoadFrom(string path)
    {
        try
        {
            if (!File.Exists(path))
                return new InterfaceSettings();

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<InterfaceSettings>(json, JsonOptions)
                          ?? new InterfaceSettings();

            var stored = settings.ConnectionString ?? string.Empty;
            var wasPlain = !string.IsNullOrEmpty(stored)
                           && !stored.StartsWith(EncPrefix, StringComparison.Ordinal);
            settings.ConnectionString = UnprotectConnectionString(stored);

            // 旧版明文连接串：首次加载后自动改写为加密存储
            if (wasPlain)
            {
                try { SaveTo(path, settings); } catch { /* ignore */ }
            }

            return settings;
        }
        catch
        {
            return new InterfaceSettings();
        }
    }

    public static void Save(InterfaceSettings settings) => SaveTo(SettingsPath, settings);

    public static void SaveTo(string path, InterfaceSettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // 落盘前加密连接串，内存中的 settings 仍保持明文供运行使用
        var toSave = settings.Clone();
        toSave.ConnectionString = ProtectConnectionString(settings.ConnectionString);
        var json = JsonSerializer.Serialize(toSave, JsonOptions);
        File.WriteAllText(path, json);
    }

    /// <summary>读取某个配置文件里的监听端口（不解析连接串），用于新实例端口分配。</summary>
    public static int? TryReadListenPort(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!prop.Name.Equals(nameof(InterfaceSettings.ListenPort), StringComparison.OrdinalIgnoreCase))
                    continue;
                return prop.Value.TryGetInt32(out var port) && port >= 1 && port <= 65535 ? port : null;
            }
        }
        catch
        {
            // ignore malformed file
        }
        return null;
    }

    /// <summary>DPAPI 加密连接串（CurrentUser），旧版明文兼容加载。</summary>
    public static string ProtectConnectionString(string? plain)
    {
        if (string.IsNullOrEmpty(plain))
            return string.Empty;
        if (plain.StartsWith(EncPrefix, StringComparison.Ordinal))
            return plain;

        var bytes = Encoding.UTF8.GetBytes(plain);
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return EncPrefix + Convert.ToBase64String(protectedBytes);
    }

    public static string UnprotectConnectionString(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
            return string.Empty;
        if (!stored.StartsWith(EncPrefix, StringComparison.Ordinal))
            return stored; // 兼容旧版明文

        try
        {
            var protectedBytes = Convert.FromBase64String(stored[EncPrefix.Length..]);
            var bytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty;
        }
    }
}
