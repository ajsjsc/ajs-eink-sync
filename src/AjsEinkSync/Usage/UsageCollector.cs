namespace AjsEinkSync.Usage;

/// <summary>Lấy số liệu song song từ các nguồn đang bật, theo thứ tự cột trên màn.</summary>
public static class UsageCollector
{
    public static readonly string[] Order = ["claude", "antigravity", "grok"];

    public static async Task<IReadOnlyList<UsageSnapshot>> CollectAsync(SyncOptions options, CancellationToken ct)
    {
        var providers = new List<IUsageProvider>();
        if (options.EnableClaude) providers.Add(new ClaudeUsageProvider(options));
        if (options.EnableAntigravity) providers.Add(new AntigravityUsageProvider());
        if (options.EnableGrok) providers.Add(new GrokUsageProvider());

        var results = await Task.WhenAll(providers.Select(async p =>
        {
            try
            {
                return await p.FetchAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return UsageSnapshot.Fail(p.Key, ex.GetBaseException().Message);
            }
        }));
        return results.OrderBy(s => Array.IndexOf(Order, s.Key)).ToList();
    }

    /// <summary>Một dòng tóm tắt cho console: "claude: 5h 20% (R 23:39), 7d 39% …".</summary>
    public static string Describe(UsageSnapshot s) =>
        s.Error != null && s.Windows.Count == 0
            ? $"{s.Key}: lỗi — {s.Error}"
            : $"{s.Key}{(s.Plan != null ? $" [{s.Plan}]" : "")}: " + string.Join(", ", s.Windows.Select(w =>
                $"{(w.Group != null ? w.Group + " " : "")}{w.Label} {UsageUtil.Pct(w.UsedPercent)}%" +
                (w.ResetsAtUtc is { } r ? $" (R {r.ToLocalTime():dd/MM HH:mm})" : "")));
}
