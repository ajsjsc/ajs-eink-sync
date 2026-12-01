using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AjsEinkSync.Usage;

/// <summary>
/// Hạn mức Grok qua CLI cục bộ <c>grok agent stdio</c> (JSON-RPC 2.0, mỗi dòng một JSON): gửi <c>initialize</c> rồi
/// method <c>_x.ai/billing</c>. Không đọc file đăng nhập của Grok, không gọi API trực tiếp.
/// </summary>
public sealed class GrokUsageProvider : IUsageProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public string Key => "grok";

    public async Task<UsageSnapshot> FetchAsync(CancellationToken ct)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string? grok = UsageUtil.FindExecutable("AJS_GROK", ["grok.exe", "grok.cmd"],
            Path.Combine(home, ".grok", "bin"), Path.Combine(home, ".local", "bin"));
        if (grok == null) return UsageSnapshot.Fail(Key, "Chưa cài Grok CLI (lệnh grok).");

        try
        {
            return Parse(await CallBillingAsync(grok, ct), DateTime.UtcNow);
        }
        catch (RpcException ex) when (ex.Message.Contains("auth", StringComparison.OrdinalIgnoreCase))
        {
            return UsageSnapshot.Fail(Key, "Grok CLI chưa đăng nhập — chạy `grok` trong terminal và đăng nhập.");
        }
        catch (RpcException ex) when (ex.Code == -32601)
        {
            return UsageSnapshot.Fail(Key, "Grok CLI này chưa có lệnh xem hạn mức — cập nhật Grok CLI.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return UsageSnapshot.Fail(Key, ex.GetBaseException().Message);
        }
    }

    private static async Task<JsonElement> CallBillingAsync(string grok, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(grok)
        {
            WorkingDirectory = SyncOptions.ConfigDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("agent");
        psi.ArgumentList.Add("stdio");
        Directory.CreateDirectory(SyncOptions.ConfigDirectory);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được Grok CLI");
        _ = proc.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try
        {
            await proc.StandardInput.WriteLineAsync(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"1","clientCapabilities":{"fs":{"readTextFile":false,"writeTextFile":false},"terminal":false}}}""");
            await proc.StandardInput.FlushAsync(cts.Token);
            await ReadResponseAsync(proc.StandardOutput, 1, cts.Token);

            await proc.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"_x.ai/billing","params":{}}""");
            await proc.StandardInput.FlushAsync(cts.Token);
            return await ReadResponseAsync(proc.StandardOutput, 2, cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Grok CLI không phản hồi sau {Timeout.TotalSeconds:0} giây");
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
        }
    }

    /// <summary>Đọc từng dòng tới khi gặp phản hồi có đúng id (bỏ qua thông báo không có id).</summary>
    private static async Task<JsonElement> ReadResponseAsync(StreamReader reader, int id, CancellationToken ct)
    {
        while (true)
        {
            string? line = await reader.ReadLineAsync(ct) ?? throw new IOException("Grok CLI đã thoát");
            if (string.IsNullOrWhiteSpace(line) || line[0] != '{') continue;

            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var rid) || rid.ValueKind != JsonValueKind.Number || rid.GetInt32() != id) continue;

            if (root.TryGetProperty("error", out var err))
            {
                int code = err.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : 0;
                string msg = $"{UsageUtil.Str(err, "message")} {UsageUtil.Str(err, "data")}".Trim();
                throw new RpcException(code, msg);
            }
            return root.TryGetProperty("result", out var result) ? result.Clone() : default;
        }
    }

    /// <summary>
    /// Kết quả <c>_x.ai/billing</c> (không công bố cấu trúc — tìm theo tên trường): subscription_tier, creditUsagePercent
    /// hoặc onDemandUsed/onDemandCap, currentPeriod { end, type }, billingPeriodEnd.
    /// </summary>
    public static UsageSnapshot Parse(JsonElement result, DateTime nowUtc)
    {
        string? plan = UsageUtil.TryFind(result, "subscription_tier", out var tier) && tier.ValueKind == JsonValueKind.String
            ? tier.GetString()
            : null;
        if (plan is { Length: > 40 }) plan = plan[..40];

        double? percent = null;
        if (UsageUtil.TryFind(result, "creditUsagePercent", out var cup) && cup.ValueKind == JsonValueKind.Number)
            percent = cup.GetDouble();
        else if (TryMoney(result, "onDemandUsed", out double used) && TryMoney(result, "onDemandCap", out double cap) && cap > 0)
            percent = used / cap * 100;

        DateTime? resets = null;
        bool weekly = false;
        if (UsageUtil.TryFind(result, "currentPeriod", out var period) && period.ValueKind == JsonValueKind.Object)
        {
            if (period.TryGetProperty("end", out var end)) resets = UsageUtil.ParseTime(end);
            weekly = (UsageUtil.Str(period, "type") ?? string.Empty).Contains("WEEK", StringComparison.OrdinalIgnoreCase);
        }
        if (resets == null && UsageUtil.TryFind(result, "billingPeriodEnd", out var bpe)) resets = UsageUtil.ParseTime(bpe);

        if (percent == null) return UsageSnapshot.Fail("grok", "Không đọc được % đã dùng từ Grok CLI.");

        return new UsageSnapshot
        {
            Key = "grok",
            Plan = plan,
            Windows = [new UsageWindow(weekly ? WindowKind.Week : WindowKind.Other, weekly ? "tuan" : "ky", UsageUtil.Clamp(percent.Value), resets)],
            DataAtUtc = nowUtc
        };
    }

    /// <summary>Tiền dạng {"val": cents} hoặc số cents → USD.</summary>
    private static bool TryMoney(JsonElement root, string name, out double usd)
    {
        usd = 0;
        if (!UsageUtil.TryFind(root, name, out var e)) return false;
        double cents;
        if (e.ValueKind == JsonValueKind.Object && UsageUtil.TryNumber(e, "val", out cents) ||
            e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out cents))
        {
            usd = cents / 100;
            return true;
        }
        return false;
    }

    private sealed class RpcException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
