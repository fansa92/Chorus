using Microsoft.Win32;

namespace Chorus.Core.Interop;

/// <summary>
/// clash:// / sing-box:// 深链导入：机场面板「一键导入」常用格式
/// clash://install-config?url=&lt;订阅链接&gt;&amp;name=&lt;名称&gt;。
/// </summary>
public static class DeepLink
{
    public sealed record ImportRequest(string Url, string? Name);

    public static ImportRequest? Parse(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        if (!Uri.TryCreate(arg.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("clash" or "sing-box" or "chorus")) return null;

        string? url = null;
        string? name = null;
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            var key = Uri.UnescapeDataString(pair[..eq]);
            var value = Uri.UnescapeDataString(pair[(eq + 1)..].Replace("+", " "));
            if (key.Equals("url", StringComparison.OrdinalIgnoreCase)) url = value;
            else if (key.Equals("name", StringComparison.OrdinalIgnoreCase)) name = value;
        }
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return null;
        return new ImportRequest(url, string.IsNullOrWhiteSpace(name) ? null : name);
    }

    public static ImportRequest? ParseArgs(IEnumerable<string> args) =>
        args.Select(Parse).FirstOrDefault(r => r is not null);
}

/// <summary>
/// 把 clash:// / sing-box:// 协议注册到本应用（HKCU，无需管理员）。
/// 已被其他应用占用时不抢：只在缺失或已指向本 exe 时写入。
/// </summary>
public static class ProtocolRegistration
{
    private static readonly string[] Schemes = ["clash", "sing-box"];

    public static void EnsureRegistered(string? exePath = null)
    {
        exePath ??= Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return;
        foreach (var scheme in Schemes)
        {
            try
            {
                var command = $"\"{exePath}\" \"%1\"";
                using var existing = Registry.CurrentUser.OpenSubKey(
                    $@"Software\Classes\{scheme}\shell\open\command");
                var current = existing?.GetValue(null) as string;
                if (current is not null
                    && !current.Contains(exePath, StringComparison.OrdinalIgnoreCase))
                    continue; // 别的客户端占着，不抢

                using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{scheme}");
                if (key is null) continue;
                key.SetValue(null, $"URL:{scheme} Protocol");
                key.SetValue("URL Protocol", "");
                using var cmd = key.CreateSubKey(@"shell\open\command");
                cmd?.SetValue(null, command);
            }
            catch
            {
                // 注册失败不影响主功能
            }
        }
    }
}
