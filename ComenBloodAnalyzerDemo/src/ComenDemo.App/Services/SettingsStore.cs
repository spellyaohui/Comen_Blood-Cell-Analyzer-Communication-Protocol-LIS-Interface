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

    public static string SettingsPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ComenBloodAnalyzerDemo",
            "settings.json");

    public static InterfaceSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new InterfaceSettings();

            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<InterfaceSettings>(json, JsonOptions)
                          ?? new InterfaceSettings();

            var stored = settings.ConnectionString ?? string.Empty;
            var wasPlain = !string.IsNullOrEmpty(stored)
                           && !stored.StartsWith(EncPrefix, StringComparison.Ordinal);
            settings.ConnectionString = UnprotectConnectionString(stored);

            // 旧版明文连接串：首次加载后自动改写为加密存储
            if (wasPlain)
            {
                try { Save(settings); } catch { /* ignore */ }
            }

            return settings;
        }
        catch
        {
            return new InterfaceSettings();
        }
    }

    public static void Save(InterfaceSettings settings)
    {
        var dir = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // 落盘前加密连接串，内存中的 settings 仍保持明文供运行使用
        var toSave = settings.Clone();
        toSave.ConnectionString = ProtectConnectionString(settings.ConnectionString);
        var json = JsonSerializer.Serialize(toSave, JsonOptions);
        File.WriteAllText(SettingsPath, json);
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
