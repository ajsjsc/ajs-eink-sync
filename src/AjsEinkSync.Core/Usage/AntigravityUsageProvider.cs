using System.Text.Json;

namespace AjsEinkSync.Usage;

/// <summary>
/// Hạn mức Antigravity qua CLI cục bộ <c>agy -p /usage --output-format json</c> (lệnh nội bộ, không gọi model).
/// JSON: command.data.groups[] { name, buckets[] { window, remaining_fraction, reset_time } }.
/// </summary>
public sealed class AntigravityUsageProvider : IUsageProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public string Key => "antigravity";

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        string? agy = UsageUtil.FindExecutable("AJS_AGY", ["agy.exe", "agy.cmd"],
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin"));
        if (agy == null) return UsageSnapshot.Fail(Key, "Chưa cài CLI agy của Antigravity.");

        try
        {
            string stdout = await UsageUtil.RunAsync(agy, ["-p", "/usage", "--output-format", "json"], Timeout, ct);
            if (stdout.Contains("authentication required", StringComparison.OrdinalIgnoreCase))
                return UsageSnapshot.Fail(Key, "Antigravity chưa đăng nhập.");
            return Parse(stdout, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return UsageSnapshot.Fail(Key, ex.GetBaseException().Message);
        }
    }

    public static UsageSnapshot Parse(string json, DateTime nowUtc)
    {
        int start = json.IndexOf('{');
        using var doc = JsonDocument.Parse(start > 0 ? json[start..] : json);
        var windows = new List<UsageWindow>();

        if (doc.RootElement.TryGetProperty("command", out var cmd) &&
            cmd.TryGetProperty("data", out var data) &&
            data.TryGetProperty("groups", out var groups) &&
            groups.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in groups.EnumerateArray())
            {
                string group = UsageUtil.Str(g, "name") ?? string.Empty;
                if (!g.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array) continue;
                foreach (var b in buckets.EnumerateArray())
                {
                    if (!UsageUtil.TryNumber(b, "remaining_fraction", out double remaining)) continue;
                    string window = UsageUtil.Str(b, "window") ?? string.Empty;
                    var kind = window switch
                    {
                        "5h" => WindowKind.FiveHour,
                        "weekly" => WindowKind.Week,
                        _ => WindowKind.Other
                    };
                    windows.Add(new UsageWindow(kind, kind == WindowKind.Week ? "7d" : window,
                        UsageUtil.Clamp((1 - remaining) * 100),
                        b.TryGetProperty("reset_time", out var rt) ? UsageUtil.ParseTime(rt) : null,
                        group));
                }
            }
        }

        return windows.Count == 0
            ? UsageSnapshot.Fail("antigravity", "Không đọc được hạn mức từ agy (định dạng /usage có thể đã đổi).")
            : new UsageSnapshot { Key = "antigravity", Windows = windows, DataAtUtc = nowUtc };
    }
}
