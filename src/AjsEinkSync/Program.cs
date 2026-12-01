using System.Text;
using AjsEinkSync;
using AjsEinkSync.Eink;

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
if (Arg("--address") is { } addr)
{
    if (!EpdBleSender.TryParseAddress(addr, out _))
    {
        Console.WriteLine("Địa chỉ không hợp lệ (cần 12 ký tự hex, vd AABBCCDDEEFF).");
        return 1;
    }
    options.DeviceAddress = addr; // chỉ dùng cho lần chạy này, không lưu
}
using var engine = new SyncEngine(options);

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

void CopyPreview()
{
    if (Arg("--out") is not { } output || engine.PreviewPng == null) return;
    output = Path.GetFullPath(output);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    File.WriteAllBytes(output, engine.PreviewPng);
    Log.Write("Đã lưu ảnh: " + output);
}

async Task<int> PreviewAsync(CancellationToken ct)
{
    await engine.RefreshAsync(ct);
    Log.Write("Ảnh xem trước: " + SyncEngine.DefaultPreviewPath);
    CopyPreview();
    return 0;
}

async Task<int> SendAsync(CancellationToken ct)
{
    await engine.RefreshAsync(ct);
    CopyPreview();
    return await engine.PushAsync(force: true, ct) ? 0 : 2;
}

async Task<int> RunAsync(CancellationToken ct)
{
    Log.Write($"Chạy lặp: lấy số liệu mỗi {Math.Max(1, options.PollMinutes)} phút, gửi khi số liệu đổi, " +
              $"tối thiểu {options.EffectiveMinSendMinutes} phút một lần. Ctrl+C để dừng.");
    while (true)
    {
        await engine.TickAsync(autoSend: true, ct);
        await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, options.PollMinutes)), ct);
    }
}

async Task<int> ScanAsync(CancellationToken ct) => await engine.ScanAsync(Flag("--save"), ct) == null ? 2 : 0;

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
          preview [--out file.png]                  Lấy số liệu, vẽ ảnh 250x128 (không gửi)
          send [--address AABBCCDDEEFF] [--out f]   Lấy số liệu, vẽ và gửi lên màn một lần
          run                                       Chạy lặp: chỉ gửi khi số liệu đổi, tối thiểu 10 phút một lần
          scan [--save]                             Quét tìm màn (tên NRF_EPD…), --save để lưu địa chỉ
          config                                    In đường dẫn và nội dung file cấu hình

        Bản có giao diện (khay hệ thống): ajs-eink-sync-tray.exe
        Cấu hình: %APPDATA%\ajs-eink-sync\settings.json
        """);
    return command == "help" ? 0 : 1;
}
