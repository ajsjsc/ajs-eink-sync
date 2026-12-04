using System.Drawing.Imaging;
using AjsEinkSync.Eink;
using AjsEinkSync.Usage;

namespace AjsEinkSync;

/// <summary>
/// Vòng đồng bộ dùng chung cho lệnh <c>run</c> và bản khay: lấy số liệu → vẽ ảnh → gửi lên màn khi số liệu đổi và đã qua
/// <see cref="SyncOptions.EffectiveMinSendMinutes"/> phút. Khoá liên tiến trình để bản dòng lệnh và bản khay không gửi chồng.
/// </summary>
public sealed class SyncEngine : IDisposable
{
    private const string BleLockName = @"Local\AjsEinkSync.Ble";

    private readonly SyncOptions _options;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _gate = new();
    private EinkFrame? _frame;
    private string? _lastSentSignature;

    public SyncEngine(SyncOptions options) => _options = options;

    public SyncOptions Options => _options;

    /// <summary>Số liệu lần lấy gần nhất (theo thứ tự cột).</summary>
    public IReadOnlyList<UsageSnapshot> Snapshots { get; private set; } = [];
    public DateTime? LastFetchLocal { get; private set; }
    public DateTime? LastSentLocal { get; private set; }
    /// <summary>Lần thử gửi gần nhất (kể cả lỗi), để không thử dồn dập.</summary>
    public DateTime LastAttemptUtc { get; private set; } = DateTime.MinValue;
    /// <summary>Ảnh vừa vẽ dạng PNG (để xem trước).</summary>
    public byte[]? PreviewPng { get; private set; }
    public bool IsSending { get; private set; }
    /// <summary>Trạng thái gần nhất (tiếng Việt) và có phải lỗi / cảnh báo không.</summary>
    public string Status { get; private set; } = "Chưa lấy số liệu.";
    public bool StatusWarn { get; private set; }

    /// <summary>Có thay đổi số liệu / ảnh / trạng thái (gọi từ luồng nền).</summary>
    public event Action? Changed;

    public static string DefaultPreviewPath => Path.Combine(SyncOptions.ConfigDirectory, "preview.png");

    /// <summary>Lấy số liệu và vẽ lại ảnh. Đang lấy dở thì chờ lượt đang chạy xong rồi thôi.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        if (!await _refreshLock.WaitAsync(0, ct))
        {
            await _refreshLock.WaitAsync(ct);
            _refreshLock.Release();
            return;
        }
        try
        {
            SetStatus("Đang lấy số liệu…", false);
            var snapshots = await UsageCollector.CollectAsync(_options, ct);
            foreach (var s in snapshots) Log.Write(UsageCollector.Describe(s));
            var frame = EinkRenderer.Render(snapshots, _options.WarnPercent, _options.Footer, DateTime.Now);

            using var ms = new MemoryStream();
            frame.Bitmap.Save(ms, ImageFormat.Png);
            byte[] png = ms.ToArray();
            try
            {
                Directory.CreateDirectory(SyncOptions.ConfigDirectory);
                File.WriteAllBytes(DefaultPreviewPath, png);
            }
            catch
            {
            }

            lock (_gate)
            {
                _frame?.Dispose();
                _frame = frame;
                Snapshots = snapshots;
                PreviewPng = png;
                LastFetchLocal = DateTime.Now;
            }
            int errors = snapshots.Count(s => s.Windows.Count == 0);
            SetStatus(errors == 0
                ? $"Đã cập nhật số liệu lúc {DateTime.Now:HH:mm}."
                : $"Đã cập nhật số liệu lúc {DateTime.Now:HH:mm} ({errors} nguồn không lấy được).", errors > 0);
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <summary>True nếu ảnh hiện tại khác ảnh đã gửi và đã qua khoảng cách tối thiểu.</summary>
    public bool ShouldSend()
    {
        lock (_gate)
        {
            if (_frame == null || _frame.Signature == _lastSentSignature) return false;
        }
        return DateTime.UtcNow - LastAttemptUtc >= TimeSpan.FromMinutes(_options.EffectiveMinSendMinutes);
    }

    /// <summary>
    /// Gửi ảnh hiện tại lên màn. force = bỏ qua kiểm tra "số liệu không đổi" và khoảng cách tối thiểu (nút Gửi ngay).
    /// Trả về true nếu đã gửi.
    /// </summary>
    public async Task<bool> PushAsync(bool force, CancellationToken ct)
    {
        if (_frame == null) await RefreshAsync(ct);
        if (!force && !ShouldSend()) return false;

        using var bleLock = new Semaphore(1, 1, BleLockName);
        if (!bleLock.WaitOne(0))
        {
            SetStatus("Đang có tiến trình khác gửi lên màn — bỏ lượt này.", true);
            return false;
        }
        IsSending = true;
        try
        {
            EinkFrame frame;
            lock (_gate) frame = _frame!;
            LastAttemptUtc = DateTime.UtcNow;

            ulong? address = await ResolveAddressAsync(ct);
            if (address == null) return false;

            SetStatus("Đang gửi lên màn…", false);
            await new EpdBleSender(Log.Write).SendAsync(address.Value, frame, ct);
            _lastSentSignature = frame.Signature;
            LastSentLocal = DateTime.Now;
            SetStatus($"Đã gửi lên màn lúc {DateTime.Now:HH:mm}.", false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetStatus("Lỗi gửi màn: " + ex.GetBaseException().Message, true);
            return false;
        }
        finally
        {
            IsSending = false;
            bleLock.Release();
            Changed?.Invoke();
        }
    }

    /// <summary>Một lượt của vòng lặp: lấy số liệu, rồi gửi nếu bật tự đồng bộ và số liệu đổi.</summary>
    public async Task TickAsync(bool autoSend, CancellationToken ct)
    {
        try
        {
            await RefreshAsync(ct);
            if (!autoSend) return;
            if (ShouldSend()) await PushAsync(force: false, ct);
            else if (_frame?.Signature == _lastSentSignature) Log.Write("Số liệu không đổi — không gửi.");
            else Log.Write($"Số liệu đổi nhưng chưa đủ {_options.EffectiveMinSendMinutes} phút từ lần gửi trước — chờ lượt sau.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SetStatus("Lỗi: " + ex.GetBaseException().Message, true);
        }
    }

    /// <summary>Quét tìm màn theo tiền tố tên; save = lưu địa chỉ vào cấu hình.</summary>
    public async Task<(ulong Address, string Name)?> ScanAsync(bool save, CancellationToken ct)
    {
        SetStatus($"Đang quét tìm màn e-ink ({_options.DeviceNamePrefix}…) trong {Math.Max(3, _options.ScanSeconds)} giây…", false);
        var found = await EpdBleSender.ScanAsync(_options.DeviceNamePrefix, TimeSpan.FromSeconds(Math.Max(3, _options.ScanSeconds)), ct);
        if (found == null)
        {
            SetStatus("Không thấy màn nào. Kiểm tra pin, ngắt kết nối màn với điện thoại hoặc trang web khác rồi thử lại.", true);
            return null;
        }
        if (save)
        {
            _options.DeviceAddress = EpdBleSender.FormatAddress(found.Value.Address);
            _options.Save();
        }
        SetStatus($"Đã tìm thấy {found.Value.Name} ({EpdBleSender.FormatAddress(found.Value.Address)}).", false);
        return found;
    }

    private async Task<ulong?> ResolveAddressAsync(CancellationToken ct)
    {
        if (EpdBleSender.TryParseAddress(_options.DeviceAddress, out ulong address)) return address;
        var found = await ScanAsync(save: true, ct);
        return found?.Address;
    }

    private void SetStatus(string status, bool warn)
    {
        Status = status;
        StatusWarn = warn;
        Log.Write(status);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate) _frame?.Dispose();
        _refreshLock.Dispose();
    }
}
