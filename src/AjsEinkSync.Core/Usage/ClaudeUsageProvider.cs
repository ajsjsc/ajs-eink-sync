using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AjsEinkSync.Usage;

/// <summary>
/// Hạn mức gói Claude (Pro/Max), 2 nguồn, lấy số liệu mới hơn:
/// 1. <c>claude -p /usage --output-format json --no-session-persistence</c>: lệnh cục bộ của Claude Code CLI, không gọi model.
/// 2. File <c>rate_limits</c> do statusLine của Claude Code ghi ra (xem <c>scripts/claude-statusline.ps1</c>).
/// </summary>
public sealed partial class ClaudeUsageProvider(SyncOptions options) : IUsageProvider
{
    private static readonly TimeSpan CliTimeout = TimeSpan.FromSeconds(45);

    public string Key => "claude";

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        string? cliError = null;
        UsageSnapshot? fromCli = null;
        string? plan = null;
        string? claude = options.UseClaudeCli ? FindCli() : null;
        if (claude != null)
        {
            try
            {
                string stdout = await UsageUtil.RunAsync(claude,
                    ["-p", "/usage", "--output-format", "json", "--no-session-persistence"], CliTimeout, ct);
                fromCli = ParseCliUsage(stdout, DateTime.UtcNow);
                if (fromCli.Error != null)
                {
                    cliError = fromCli.Error;
                    fromCli = null;
                }
                else
                {
                    plan = await ReadPlanAsync(claude, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                cliError = "Claude Code CLI: " + ex.GetBaseException().Message;
            }
        }

        UsageSnapshot? fromFile = null;
        foreach (string path in options.ResolveClaudeUsageFiles().Where(File.Exists))
        {
            try
            {
                var s = ParseStatusLine(File.ReadAllText(path), DateTime.UtcNow);
                if (s.Error == null && (fromFile == null || (s.DataAtUtc ?? DateTime.MinValue) > (fromFile.DataAtUtc ?? DateTime.MinValue)))
                    fromFile = s;
            }
            catch
            {
            }
        }

        var best = new[] { fromCli, fromFile }
            .Where(s => s != null)
            .OrderByDescending(s => s!.DataAtUtc ?? DateTime.MinValue)
            .FirstOrDefault();
        if (best != null) return plan == null ? best : new UsageSnapshot { Key = Key, Plan = plan, Windows = best.Windows, DataAtUtc = best.DataAtUtc };

        return UsageSnapshot.Fail(Key, cliError ?? (claude == null
            ? "Chưa cài Claude Code CLI và chưa có file rate_limits của statusLine."
            : "Chưa đọc được hạn mức Claude."));
    }

    private static string? FindCli()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");
        return UsageUtil.FindExecutable("AJS_CLAUDE", ["claude.exe", "claude.cmd"], Path.Combine(home, ".local", "bin"), npm);
    }

    /// <summary>Tên gói từ <c>claude auth status</c> (subscriptionType: max / pro…).</summary>
    private static async Task<string?> ReadPlanAsync(string claude, CancellationToken ct)
    {
        try
        {
            string stdout = await UsageUtil.RunAsync(claude, ["auth", "status"], TimeSpan.FromSeconds(20), ct);
            int start = stdout.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(stdout[start..]);
            string s = UsageUtil.Str(doc.RootElement, "subscriptionType") ?? string.Empty;
            return s.Length == 0 ? null : char.ToUpperInvariant(s[0]) + s[1..];
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\s*Current (session|week(?: \((?<model>[^)]+)\))?):\s*(?<pct>\d+(?:\.\d+)?)%\s*used(?:\s*·\s*resets\s*(?<reset>.+?)(?:\s*\((?<tz>[^)]+)\))?)?\s*$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex UsageLine();

    /// <summary>
    /// Kết quả <c>claude -p /usage</c>: trường "result" gồm các dòng
    /// "Current session: 20% used · resets Nov 30, 11:39pm (Asia/Bangkok)", "Current week (all models): 39% used · …".
    /// </summary>
    public static UsageSnapshot ParseCliUsage(string json, DateTime nowUtc)
    {
        string text;
        bool isError = false;
        try
        {
            int start = json.IndexOf('{');
            using var doc = JsonDocument.Parse(start >= 0 ? json[start..] : json);
            text = UsageUtil.Str(doc.RootElement, "result") ?? string.Empty;
            isError = doc.RootElement.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            text = json;
        }

        var windows = new List<UsageWindow>();
        foreach (Match m in UsageLine().Matches(text))
        {
            bool session = m.Groups[1].Value.StartsWith("session", StringComparison.OrdinalIgnoreCase);
            string model = m.Groups["model"].Success ? m.Groups["model"].Value : string.Empty;
            bool allModels = model.Length == 0 || model.Equals("all models", StringComparison.OrdinalIgnoreCase);
            windows.Add(new UsageWindow(
                session ? WindowKind.FiveHour : allModels ? WindowKind.Week : WindowKind.Other,
                session ? "5h" : allModels ? "7d" : "7d " + model,
                UsageUtil.Clamp(double.Parse(m.Groups["pct"].Value, CultureInfo.InvariantCulture)),
                m.Groups["reset"].Success ? ParseResetText(m.Groups["reset"].Value, m.Groups["tz"].Value, nowUtc) : null));
        }

        if (windows.Count == 0)
        {
            string lower = text.ToLowerInvariant();
            return UsageSnapshot.Fail("claude", isError || lower.Contains("login") || lower.Contains("log in") || lower.Contains("not logged")
                ? "Claude Code CLI chưa đăng nhập — chạy `claude` trong terminal và đăng nhập."
                : "Claude Code CLI không trả về hạn mức gói (chỉ có với gói Pro/Max).");
        }
        return new UsageSnapshot { Key = "claude", Windows = windows, DataAtUtc = nowUtc };
    }

    /// <summary>"Nov 30, 11:39pm" / "Dec 5, 11pm" / "11:39pm" theo múi giờ IANA → UTC.</summary>
    public static DateTime? ParseResetText(string text, string ianaTz, DateTime nowUtc)
    {
        TimeZoneInfo tz = TimeZoneInfo.Local;
        if (!string.IsNullOrWhiteSpace(ianaTz))
        {
            try { tz = TimeZoneInfo.FindSystemTimeZoneById(ianaTz.Trim()); } catch { }
        }

        string s = text.Trim().Replace("am", "AM").Replace("pm", "PM");
        var inv = CultureInfo.InvariantCulture;
        DateTime nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
        string[] withDate = ["MMM d, h:mmtt", "MMM d, htt", "MMM d h:mmtt", "MMM d htt", "MMM d, H:mm", "MMM d"];
        string[] timeOnly = ["h:mmtt", "htt", "H:mm"];

        DateTime local;
        if (DateTime.TryParseExact(s, withDate, inv, DateTimeStyles.None, out var d))
        {
            local = new DateTime(nowLocal.Year, d.Month, d.Day, d.Hour, d.Minute, 0);
            if (local < nowLocal.AddDays(-1)) local = local.AddYears(1); // qua năm mới
        }
        else if (DateTime.TryParseExact(s, timeOnly, inv, DateTimeStyles.None, out var t))
        {
            local = nowLocal.Date.Add(t.TimeOfDay);
            if (local < nowLocal) local = local.AddDays(1);
        }
        else
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>File statusLine: { updatedAtUtc, rate_limits: { five_hour: { used_percentage, resets_at }, seven_day: … } }.</summary>
    public static UsageSnapshot ParseStatusLine(string json, DateTime nowUtc)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        DateTime? dataAt = root.TryGetProperty("updatedAtUtc", out var u) ? UsageUtil.ParseTime(u) : null;
        var windows = new List<UsageWindow>();

        if (root.TryGetProperty("rate_limits", out var limits) && limits.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in limits.EnumerateObject())
            {
                if (!UsageUtil.TryNumber(p.Value, "used_percentage", out double used)) continue;
                DateTime? resets = p.Value.TryGetProperty("resets_at", out var r) ? UsageUtil.ParseTime(r) : null;
                if (resets is { } rs && rs <= nowUtc)
                {
                    // Đã qua giờ làm mới mà chưa có số mới -> hạn mức về 0
                    used = 0;
                    resets = null;
                }
                var (kind, label) = p.Name switch
                {
                    "five_hour" => (WindowKind.FiveHour, "5h"),
                    "seven_day" => (WindowKind.Week, "7d"),
                    _ => (WindowKind.Other, p.Name)
                };
                windows.Add(new UsageWindow(kind, label, UsageUtil.Clamp(used), resets));
            }
        }

        return windows.Count == 0
            ? UsageSnapshot.Fail("claude", "File statusLine chưa có rate_limits.")
            : new UsageSnapshot { Key = "claude", Windows = windows, DataAtUtc = dataAt };
    }
}
