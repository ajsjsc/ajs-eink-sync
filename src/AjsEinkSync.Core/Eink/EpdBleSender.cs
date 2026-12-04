using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace AjsEinkSync.Eink;

/// <summary>
/// Gửi ảnh lên màn e-ink nRF52 qua Bluetooth LE theo giao thức của firmware EPD-nRF5 (định dạng gói ảnh cũ, không RLE).
/// Hỗ trợ màn 2.13" 250×128 đen/trắng/đỏ (model 2, panel 0x21).
/// Trình tự: SET_TIME (mode 0) → INIT → WRITE_IMAGE lớp đen → WRITE_IMAGE lớp đỏ → REFRESH.
/// Rớt kết nối giữa chừng thì kết nối lại và gửi lại từ đầu, tối đa <see cref="MaxAttempts"/> lần.
/// </summary>
public sealed class EpdBleSender(Action<string> log)
{
    public static readonly Guid ServiceUuid = Guid.Parse("62750001-d828-918d-fb46-b6c11c675aec");
    public static readonly Guid CharUuid = Guid.Parse("62750002-d828-918d-fb46-b6c11c675aec");
    private const byte CmdInit = 0x01, CmdRefresh = 0x05, CmdSetTime = 0x20, CmdWriteImage = 0x30;
    private const int MaxAttempts = 3;
    /// <summary>Quét chủ động tối đa bấy nhiêu giây chờ màn phát quảng bá trước khi kết nối (màn có thể phát thưa để tiết kiệm pin).</summary>
    public static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(60);
    private const int MaxChunk = 128;

    /// <summary>Quét màn theo tiền tố tên hoặc service EPD; trả về màn có tín hiệu mạnh nhất.</summary>
    public static async Task<(ulong Address, string Name)?> ScanAsync(string namePrefix, TimeSpan duration, CancellationToken ct)
    {
        var found = new Dictionary<ulong, (string Name, short Rssi)>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            string name = e.Advertisement.LocalName ?? string.Empty;
            bool isEpd = name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase) || e.Advertisement.ServiceUuids.Contains(ServiceUuid);
            if (!isEpd) return;
            lock (found)
            {
                if (string.IsNullOrEmpty(name) && found.TryGetValue(e.BluetoothAddress, out var old)) name = old.Name;
                found[e.BluetoothAddress] = (name, e.RawSignalStrengthInDBm);
            }
        };
        watcher.Start();
        try
        {
            await Task.Delay(duration, ct);
        }
        finally
        {
            watcher.Stop();
        }
        lock (found)
        {
            if (found.Count == 0) return null;
            var best = found.OrderByDescending(k => k.Value.Rssi).First();
            return (best.Key, best.Value.Name);
        }
    }

    /// <summary>
    /// Quét chủ động, chờ đúng màn <paramref name="address"/> phát quảng bá (như hộp chọn thiết bị của Chrome/Web Bluetooth).
    /// Trả về RSSI khi thấy, null nếu hết <paramref name="timeout"/> mà không thấy.
    /// </summary>
    public static async Task<short?> WaitForAdvertisementAsync(ulong address, TimeSpan timeout, CancellationToken ct)
    {
        var seen = new TaskCompletionSource<short>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) => { if (e.BluetoothAddress == address) seen.TrySetResult(e.RawSignalStrengthInDBm); };
        watcher.Stopped += (_, e) =>
        {
            if (e.Error != BluetoothError.Success)
                seen.TrySetException(new InvalidOperationException($"Bộ quét Bluetooth dừng: {e.Error}"));
        };
        watcher.Start();
        try
        {
            var done = await Task.WhenAny(seen.Task, Task.Delay(timeout, ct));
            ct.ThrowIfCancellationRequested();
            return done == seen.Task ? await seen.Task : null;
        }
        finally
        {
            if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) watcher.Stop();
        }
    }

    public static string FormatAddress(ulong address) => address.ToString("X12");

    public static bool TryParseAddress(string? text, out ulong address)
    {
        address = 0;
        string hex = (text ?? string.Empty).Replace(":", string.Empty).Replace("-", string.Empty).Trim();
        return hex.Length == 12 && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out address);
    }

    /// <summary>Gửi một khung ảnh; ném lỗi nếu sau <see cref="MaxAttempts"/> lần vẫn không được.</summary>
    public async Task SendAsync(ulong address, EinkFrame frame, CancellationToken ct)
    {
        if (frame.Width != EinkRenderer.Width || frame.Height != EinkRenderer.Height)
            throw new InvalidOperationException($"Ảnh phải {EinkRenderer.Width}x{EinkRenderer.Height}");

        // Lớp đen: 1 = không phải đen. Lớp đỏ (đảo bit): 0 = đỏ, 1 = còn lại.
        byte[] black = Pack(frame, c => c != EinkColor.Black);
        byte[] red = Pack(frame, c => c != EinkColor.Red);

        // Màn có thể phát quảng bá thưa: quét chủ động tới khi thấy màn rồi mới kết nối, thay vì gọi thẳng theo địa chỉ.
        short? rssi = await WaitForAdvertisementAsync(address, ScanTimeout, ct);
        if (rssi is { } r) log($"Thấy màn phát sóng (RSSI {r} dBm).");
        else log($"Quét {ScanTimeout.TotalSeconds:0} giây không thấy màn phát sóng (hết pin, đang nối với thiết bị khác hoặc ngoài tầm) — vẫn thử kết nối trực tiếp.");

        Exception? last = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await SendOnceAsync(address, black, red, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                last = ex;
                log($"Lần {attempt}/{MaxAttempts} lỗi: {ex.GetBaseException().Message}");
                if (ex is NotSupportedException) break;
                // Màn không phát sóng ngay từ đầu và vẫn không tìm thấy: thử thêm chỉ phí thời gian.
                if (rssi is null && ex.Message.StartsWith("Không tìm thấy màn", StringComparison.Ordinal)) break;
                if (attempt < MaxAttempts)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
                    await WaitForAdvertisementAsync(address, TimeSpan.FromSeconds(20), ct);
                }
            }
        }
        throw new InvalidOperationException($"Không gửi được ảnh lên màn: {last?.GetBaseException().Message}", last);
    }

    private async Task SendOnceAsync(ulong address, byte[] black, byte[] red, CancellationToken ct)
    {
        using var dev = await BluetoothLEDevice.FromBluetoothAddressAsync(address)
                        ?? throw new InvalidOperationException("Không tìm thấy màn (màn đang ngủ hoặc ngoài tầm Bluetooth).");
        using var session = await GattSession.FromDeviceIdAsync(dev.BluetoothDeviceId);
        session.MaintainConnection = true;

        var sr = await dev.GetGattServicesForUuidAsync(ServiceUuid, BluetoothCacheMode.Uncached);
        if (sr.Status != GattCommunicationStatus.Success || sr.Services.Count == 0)
            throw new InvalidOperationException($"Không mở được service EPD ({sr.Status}).");
        using var svc = sr.Services[0];
        var cr = await svc.GetCharacteristicsForUuidAsync(CharUuid, BluetoothCacheMode.Uncached);
        if (cr.Status != GattCommunicationStatus.Success || cr.Characteristics.Count == 0)
            throw new InvalidOperationException($"Không mở được characteristic EPD ({cr.Status}).");
        var chr = cr.Characteristics[0];

        // Bật notify: firmware gửi gói cấu hình (model ở byte 7, panel ở byte 13)
        var config = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnValue(GattCharacteristic _, GattValueChangedEventArgs e)
        {
            var b = new byte[e.CharacteristicValue.Length];
            DataReader.FromBuffer(e.CharacteristicValue).ReadBytes(b);
            if (b.Length is >= 8 and <= 64 && b[0] != (byte)'m' && b[0] != (byte)'t') config.TrySetResult(b);
            else log("<- " + Encoding.ASCII.GetString(b.Select(x => x is >= 32 and < 127 ? x : (byte)'.').ToArray()));
        }
        chr.ValueChanged += OnValue;
        try
        {
            var cccd = await chr.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
            if (cccd != GattCommunicationStatus.Success) throw new InvalidOperationException($"Không bật được notify ({cccd}).");

            var cfg = await Task.WhenAny(config.Task, Task.Delay(3000, ct)) == config.Task ? config.Task.Result : null;
            if (cfg != null)
            {
                byte model = cfg[7];
                byte panel = cfg.Length > 13 ? cfg[13] : (byte)0;
                log($"Màn: model {model}, panel 0x{panel:X2}");
                if (model != 2 || (panel != 0 && panel != 0x21))
                    throw new NotSupportedException($"Chưa hỗ trợ màn model {model} / panel 0x{panel:X2} (chỉ hỗ trợ 2.13\" 250x128 ba màu).");
            }
            else
            {
                log("Không nhận được gói cấu hình của màn — vẫn gửi theo 250x128.");
            }

            // Mỗi gói ≤ 128 byte (gồm 2 byte đầu lệnh) và vừa MTU hiện tại
            int chunk = Math.Clamp(session.MaxPduSize - 3 - 2, 18, MaxChunk - 2);

            uint ts = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            sbyte tz = (sbyte)Math.Round(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalHours);
            await WriteAsync(chr, [CmdSetTime, (byte)(ts >> 24), (byte)(ts >> 16), (byte)(ts >> 8), (byte)ts, (byte)tz, 0x00]);
            await Task.Delay(150, ct);
            await WriteAsync(chr, [CmdInit]);
            await Task.Delay(100, ct);
            await WritePlaneAsync(chr, black, isBlack: true, chunk, ct);
            await WritePlaneAsync(chr, red, isBlack: false, chunk, ct);
            await WriteAsync(chr, [CmdRefresh]);
            log($"Đã gửi ảnh ({black.Length + red.Length} byte, gói {chunk + 2} byte); màn đang refresh (~30 giây).");
        }
        finally
        {
            chr.ValueChanged -= OnValue;
        }
    }

    /// <summary>Gói ảnh: 0x30, cờ (bit cao: F0 = gói tiếp theo, 00 = gói đầu; bit thấp: 0F = lớp đen, 00 = lớp đỏ), dữ liệu.</summary>
    private static async Task WritePlaneAsync(GattCharacteristic chr, byte[] data, bool isBlack, int chunk, CancellationToken ct)
    {
        for (int off = 0; off < data.Length; off += chunk)
        {
            ct.ThrowIfCancellationRequested();
            int len = Math.Min(chunk, data.Length - off);
            var pkt = new byte[2 + len];
            pkt[0] = CmdWriteImage;
            pkt[1] = (byte)((off == 0 ? 0x00 : 0xF0) | (isBlack ? 0x0F : 0x00));
            Array.Copy(data, off, pkt, 2, len);
            await WriteAsync(chr, pkt);
            await Task.Delay(8, ct);
        }
    }

    private static async Task WriteAsync(GattCharacteristic chr, byte[] packet)
    {
        var w = new DataWriter();
        w.WriteBytes(packet);
        var r = await chr.WriteValueWithResultAsync(w.DetachBuffer(), GattWriteOption.WriteWithResponse);
        if (r.Status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"Ghi Bluetooth lỗi: {r.Status}{(r.ProtocolError is { } pe ? $" (0x{pe:X2})" : string.Empty)}");
    }

    /// <summary>Quét theo cột: x từ phải sang trái, y từ trên xuống, bit cao trước.</summary>
    public static byte[] Pack(EinkFrame frame, Func<EinkColor, bool> bitOne)
    {
        var output = new byte[frame.Width * frame.Height / 8];
        int idx = 0, acc = 0, n = 0;
        for (int x = frame.Width - 1; x >= 0; x--)
        {
            for (int y = 0; y < frame.Height; y++)
            {
                acc = (acc << 1) | (bitOne(frame.Pixels[x, y]) ? 1 : 0);
                if (++n == 8)
                {
                    output[idx++] = (byte)acc;
                    acc = 0;
                    n = 0;
                }
            }
        }
        return output;
    }
}
