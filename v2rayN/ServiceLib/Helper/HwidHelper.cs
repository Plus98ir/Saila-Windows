using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace ServiceLib.Helper;

/// <summary>
/// Saila: builds standard subscription HWID headers (x-hwid, x-device-os, x-ver-os, x-device-model).
/// </summary>
public static class HwidHelper
{
    private static readonly Lazy<string> _cachedHwid = new(ResolveHwid);

    public static Dictionary<string, string> BuildHeaders()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var hwid = SanitizeHeaderValue(_cachedHwid.Value);
        if (!string.IsNullOrEmpty(hwid))
        {
            headers["x-hwid"] = hwid;
        }

        headers["x-device-os"] = GetOsName();

        var osVer = SanitizeHeaderValue(Environment.OSVersion.Version.ToString());
        if (!string.IsNullOrEmpty(osVer))
        {
            headers["x-ver-os"] = osVer;
        }

        var model = SanitizeHeaderValue(Environment.MachineName);
        if (!string.IsNullOrEmpty(model))
        {
            headers["x-device-model"] = model;
        }

        return headers;
    }

    public static void ApplyDefaults(IDictionary<string, string> target)
    {
        foreach (var (key, value) in BuildHeaders())
        {
            if (!target.ContainsKey(key))
            {
                target[key] = value;
            }
        }
    }

    private static string GetOsName()
    {
        if (OperatingSystem.IsWindows()) return "Windows";
        if (OperatingSystem.IsMacOS()) return "macOS";
        if (OperatingSystem.IsLinux()) return "Linux";
        return "Unknown";
    }

    private static string ResolveHwid()
    {
        if (OperatingSystem.IsWindows())
        {
            var guid = ReadWindowsMachineGuid();
            if (!string.IsNullOrWhiteSpace(guid))
            {
                return guid.Trim();
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            foreach (var path in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var id = File.ReadAllText(path).Trim();
                        if (!string.IsNullOrEmpty(id)) return id;
                    }
                }
                catch
                {
                }
            }
        }

        var seed = $"{Environment.MachineName}|{Environment.UserName}|{Environment.OSVersion.Platform}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash)[..32].ToLowerInvariant();
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadWindowsMachineGuid()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Default })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", false);
                var val = key?.GetValue("MachineGuid") as string;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
            catch
            {
            }
        }
        return null;
    }

    /// <summary>Strips control and non-ASCII characters so HTTP header validation never fails.</summary>
    public static string SanitizeHeaderValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (ch >= 0x20 && ch <= 0x7E)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Trim();
    }
}
