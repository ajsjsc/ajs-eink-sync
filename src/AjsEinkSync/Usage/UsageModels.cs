using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AjsEinkSync.Usage;

/// <summary>Loại cửa sổ hạn mức.</summary>
public enum WindowKind
{
    FiveHour,
    Week,
    Other
}

/// <summary>Một cửa sổ hạn mức (5 giờ, 7 ngày / tuần, kỳ thanh toán…).</summary>
public sealed record UsageWindow(WindowKind Kind, string Label, double UsedPercent, DateTime? ResetsAtUtc, string? Group = null);

/// <summary>Số liệu của một dịch vụ AI tại một thời điểm.</summary>
public sealed class UsageSnapshot
{
    public required string Key { get; init; }
    public string? Plan { get; init; }
    public List<UsageWindow> Windows { get; init; } = new();
    public DateTime? DataAtUtc { get; init; }
    public string? Error { get; init; }

    public static UsageSnapshot Fail(string key, string error) => new() { Key = key, Error = error };
}

public interface IUsageProvider
{
    string Key { get; }
    Task<UsageSnapshot> FetchAsync(CancellationToken ct);
}

internal static class UsageUtil
{
    public static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 100);

    public static int Pct(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>Chuỗi ISO hoặc epoch (giây nếu &lt; 1e12, ngược lại mili giây). Năm ≤ 1971 coi như không có.</summary>
    public static DateTime? ParseTime(JsonElement e)
    {
        DateTime? t = null;
        if (e.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(e.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
        {
            t = d;
        }
        else if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out double n) && n > 0)
        {
            t = n < 1e12 ? DateTime.UnixEpoch.AddSeconds(n) : DateTime.UnixEpoch.AddMilliseconds(n);
        }
        return t is { Year: > 1971 } ? t : null;
    }

    public static bool TryNumber(JsonElement obj, string name, out double value)
    {
        value = 0;
        return obj.ValueKind == JsonValueKind.Object &&
               obj.TryGetProperty(name, out var p) &&
               p.ValueKind == JsonValueKind.Number &&
               p.TryGetDouble(out value);
    }

    public static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;

    /// <summary>Tìm thuộc tính theo tên ở mọi độ sâu (dữ liệu billing của Grok không cố định cấu trúc).</summary>
    public static bool TryFind(JsonElement e, string name, out JsonElement found)
    {
        if (e.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in e.EnumerateObject())
            {
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    found = p.Value;
                    return true;
                }
            }
            foreach (var p in e.EnumerateObject())
            {
                if (TryFind(p.Value, name, out found)) return true;
            }
        }
        else if (e.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in e.EnumerateArray())
            {
                if (TryFind(item, name, out found)) return true;
            }
        }
        found = default;
        return false;
    }

    /// <summary>Tìm file chạy: biến môi trường → PATH → thư mục dự phòng.</summary>
    public static string? FindExecutable(string envVar, string[] exeNames, params string[] fallbackDirs)
    {
        string? fromEnv = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv)) return fromEnv;

        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(fallbackDirs);
        foreach (string exe in exeNames)
        {
            foreach (string dir in dirs)
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(candidate)) return candidate;
                }
                catch
                {
                }
            }
        }
        return null;
    }

    /// <summary>Chạy tiến trình ẩn (không qua shell), đọc hết stdout; quá giờ thì giết cả cây tiến trình.</summary>
    public static async Task<string> RunAsync(string fileName, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        Directory.CreateDirectory(SyncOptions.ConfigDirectory);
        var psi = new ProcessStartInfo(fileName)
        {
            // Chạy trong thư mục cấu hình để CLI không đọc dự án đang mở
            WorkingDirectory = SyncOptions.ConfigDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Không chạy được {Path.GetFileName(fileName)}");
        proc.StandardInput.Close();
        var stdout = proc.StandardOutput.ReadToEndAsync(ct);
        _ = proc.StandardError.ReadToEndAsync(ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(fileName)} không phản hồi sau {timeout.TotalSeconds:0} giây");
        }
        return await stdout;
    }
}
