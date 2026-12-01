using System.Drawing.Imaging;
using System.Text;
using AjsEinkSync;
using AjsEinkSync.Eink;
using AjsEinkSync.Usage;

Console.OutputEncoding = Encoding.UTF8;

string command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
string? Arg(string name)
{
    int i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
bool Flag(string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

var options = SyncOptions.Load();
if (!File.Exists(SyncOptions.ConfigPath)) options.Save(); // tạo file cấu hình mặc định để người dùng sửa

try
{
    return command switch
    {
        "preview" => await PreviewAsync(cts.Token),
        "send" => await SendAsync(cts.Token),
        "run" => await RunAsync(cts.Token),
        "scan" => await ScanAsync(cts.Token),
        "config" => ShowConfig(),
        _ => Help()
    };
}
catch (OperationCanceledException)
{
    Log.Write("Đã dừng.");
    return 130;
}
catch (Exception ex)
{
    Log.Write("Lỗi: " + ex.GetBaseException().Message);
    return 1;
}

async Task<EinkFrame> RenderCurrentAsync(CancellationToken ct)
{
    var snapshots = await UsageCollector.CollectAsync(options, ct);
    foreach (var s in snapshots) Log.Write(UsageCollector.Describe(s));
    return EinkRenderer.Render(snapshots, options.WarnPercent, options.Footer, DateTime.Now);
}

string SavePreview(EinkFrame frame, string? path)
{
    path = Path.GetFullPath(path ?? Path.Combine(SyncOptions.ConfigDirectory, "preview.png"));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    frame.Bitmap.Save(path, ImageFormat.Png);
    return path;
}

async Task<int> PreviewAsync(CancellationToken ct)
{
    using var frame = await RenderCurrentAsync(ct);
    Log.Write("Đã vẽ ảnh xem trước: " + SavePreview(frame, Arg("--out")));
    return 0;
}

async Task<ulong?> ResolveAddressAsync(CancellationToken ct)
{
    string? fromArg = Arg("--address");
    if (EpdBleSender.TryParseAddress(fromArg ?? options.DeviceAddress, out ulong address)) return address;

    Log.Write($"Đang quét tìm màn e-ink ({options.DeviceNamePrefix}…) trong {options.ScanSeconds} giây...");
    var found = await EpdBleSender.ScanAsync(options.DeviceNamePrefix, TimeSpan.FromSeconds(Math.Max(3, options.ScanSeconds)), ct);
    if (found == null)
    {
        Log.Write("Không thấy màn nào. Bấm nút trên màn để đánh thức rồi thử lại.");
        return null;
    }
    options.DeviceAddress = EpdBleSender.FormatAddress(found.Value.Address);
    options.Save();
    Log.Write($"Đã tìm thấy {found.Value.Name} — lưu địa chỉ vào {SyncOptions.ConfigPath}.");
    return found.Value.Address;
}

async Task<bool> PushAsync(EinkFrame frame, CancellationToken ct)
{
    ulong? address = await ResolveAddressAsync(ct);
    if (address == null) return false;
    await new EpdBleSender(Log.Write).SendAsync(address.Value, frame, ct);
    return true;
}

async Task<int> SendAsync(CancellationToken ct)
{
    using var frame = await RenderCurrentAsync(ct);
    Log.Write("Ảnh gửi đi: " + SavePreview(frame, Arg("--out")));
    return await PushAsync(frame, ct) ? 0 : 2;
}

async Task<int> RunAsync(CancellationToken ct)
{
    var poll = TimeSpan.FromMinutes(Math.Max(1, options.PollMinutes));
    var minSend = TimeSpan.FromMinutes(options.EffectiveMinSendMinutes);
    Log.Write($"Chạy lặp: lấy số liệu mỗi {poll.TotalMinutes:0} phút, gửi khi số liệu đổi, tối thiểu {minSend.TotalMinutes:0} phút một lần. Ctrl+C để dừng.");

    string? lastSignature = null;
    DateTime lastSentUtc = DateTime.MinValue;
    while (true)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            using var frame = await RenderCurrentAsync(ct);
            SavePreview(frame, null);
            if (frame.Signature == lastSignature)
                Log.Write("Số liệu không đổi — không gửi.");
            else if (DateTime.UtcNow - lastSentUtc < minSend)
                Log.Write($"Số liệu đổi nhưng chưa đủ {minSend.TotalMinutes:0} phút từ lần gửi trước — chờ lượt sau.");
            else
            {
                lastSentUtc = DateTime.UtcNow; // kể cả khi lỗi, để không gửi dồn dập
                if (await PushAsync(frame, ct)) lastSignature = frame.Signature;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Write("Lỗi: " + ex.GetBaseException().Message);
        }
        await Task.Delay(poll, ct);
    }
}

async Task<int> ScanAsync(CancellationToken ct)
{
    var found = await EpdBleSender.ScanAsync(options.DeviceNamePrefix, TimeSpan.FromSeconds(Math.Max(3, options.ScanSeconds)), ct);
    if (found == null)
    {
        Log.Write("Không thấy màn nào.");
        return 2;
    }
    Log.Write($"{found.Value.Name} — {EpdBleSender.FormatAddress(found.Value.Address)}");
    if (Flag("--save"))
    {
        options.DeviceAddress = EpdBleSender.FormatAddress(found.Value.Address);
        options.Save();
        Log.Write("Đã lưu địa chỉ vào " + SyncOptions.ConfigPath);
    }
    return 0;
}

int ShowConfig()
{
    Console.WriteLine(SyncOptions.ConfigPath);
    Console.WriteLine(File.ReadAllText(SyncOptions.ConfigPath));
    return 0;
}

int Help()
{
    Console.WriteLine("""
        ajs-eink-sync — đồng bộ AI Usage (Claude, Antigravity, Grok) lên màn e-ink nRF52 qua Bluetooth LE

        Lệnh:
          preview [--out file.png]                  Lấy số liệu, vẽ ảnh 250x128 ra PNG (không gửi)
          send [--address AABBCCDDEEFF] [--out f]   Lấy số liệu, vẽ và gửi lên màn một lần
          run                                       Chạy lặp: chỉ gửi khi số liệu đổi, tối thiểu 10 phút một lần
          scan [--save]                             Quét tìm màn (tên NRF_EPD…), --save để lưu địa chỉ
          config                                    In đường dẫn và nội dung file cấu hình

        Cấu hình: %APPDATA%\ajs-eink-sync\settings.json
        """);
    return command == "help" ? 0 : 1;
}
