using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AjsEinkSync;

/// <summary>
/// Cấu hình của ứng dụng, lưu ở <c>%APPDATA%\ajs-eink-sync\settings.json</c>. Mọi giá trị mặc định nằm ở đây:
/// file cấu hình thiếu trường nào thì dùng mặc định của trường đó.
/// </summary>
public sealed class SyncOptions
{
    /// <summary>Địa chỉ Bluetooth của màn (12 ký tự hex). Để trống thì tự quét theo <see cref="DeviceNamePrefix"/> và lưu lại.</summary>
    public string? DeviceAddress { get; set; }

    /// <summary>Tiền tố tên quảng bá BLE của màn.</summary>
    public string DeviceNamePrefix { get; set; } = "NRF_EPD";

    /// <summary>Thời gian quét tìm màn (giây).</summary>
    public int ScanSeconds { get; set; } = 10;

    /// <summary>Ngưỡng % tô đỏ.</summary>
    public int WarnPercent { get; set; } = 80;

    /// <summary>Chân trang (bỏ dấu khi vẽ).</summary>
    public string Footer { get; set; } = "AutoLISP JUST SIMPLE - autolisp.vn";

    /// <summary>Chu kỳ lấy số liệu của lệnh <c>run</c> (phút).</summary>
    public int PollMinutes { get; set; } = 5;

    /// <summary>Khoảng cách tối thiểu giữa 2 lần gửi lên màn (phút, không dưới 10: mỗi lần refresh mất ~30 giây và hao pin).</summary>
    public int MinSendMinutes { get; set; } = 10;

    public bool EnableClaude { get; set; } = true;
    public bool EnableAntigravity { get; set; } = true;
    public bool EnableGrok { get; set; } = true;

    /// <summary>
    /// Các file <c>rate_limits</c> do statusLine của Claude Code ghi ra (đọc file mới nhất). Để trống = mặc định:
    /// <c>%APPDATA%\ajs-eink-sync\claude_usage.json</c> và <c>%APPDATA%\AJSClipboard\claude_usage.json</c>.
    /// </summary>
    public List<string> ClaudeUsageFiles { get; set; } = new();

    /// <summary>Gọi <c>claude -p /usage</c> để lấy hạn mức (lệnh cục bộ, không tốn token).</summary>
    public bool UseClaudeCli { get; set; } = true;

    /// <summary>Bản khay: tự gửi lên màn khi số liệu đổi (tắt thì chỉ cập nhật số liệu, gửi bằng tay).</summary>
    public bool AutoSync { get; set; } = true;

    /// <summary>Cài đặt giao diện của bản khay (Sáng / Tối, ngôn ngữ, trang đang mở) do AJS.Wpf.Shell ghi.</summary>
    public Dictionary<string, string> Ui { get; set; } = new();

    [JsonIgnore]
    public int EffectiveMinSendMinutes => Math.Max(10, MinSendMinutes);

    public static string ConfigDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ajs-eink-sync");

    public static string ConfigPath => Path.Combine(ConfigDirectory, "settings.json");

    public IEnumerable<string> ResolveClaudeUsageFiles()
    {
        if (ClaudeUsageFiles.Count > 0) return ClaudeUsageFiles.Select(Environment.ExpandEnvironmentVariables);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new[]
        {
            Path.Combine(ConfigDirectory, "claude_usage.json"),
            Path.Combine(appData, "AJSClipboard", "claude_usage.json")
        };
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true
    };

    public static SyncOptions Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                return JsonSerializer.Deserialize<SyncOptions>(File.ReadAllText(ConfigPath), JsonOptions) ?? new SyncOptions();
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Không đọc được {ConfigPath}: {ex.Message} — dùng cấu hình mặc định.");
        }
        return new SyncOptions();
    }

    private static readonly object SaveGate = new();

    public void Save()
    {
        lock (SaveGate)
        {
            Directory.CreateDirectory(ConfigDirectory);
            string tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, ConfigPath, overwrite: true);
        }
    }
}

/// <summary>Ghi ra console và <c>%APPDATA%\ajs-eink-sync\eink-sync.log</c> (xóa khi quá 256 KB).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly Queue<string> Recent = new();

    /// <summary>Một dòng nhật ký mới (đã kèm giờ); bản khay dùng để hiện trang Nhật ký.</summary>
    public static event Action<string>? Written;

    /// <summary>Tối đa 300 dòng gần nhất trong phiên.</summary>
    public static IReadOnlyList<string> RecentLines()
    {
        lock (Gate) return Recent.ToList();
    }

    public static void Write(string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}";
        lock (Gate)
        {
            Recent.Enqueue(line);
            while (Recent.Count > 300) Recent.Dequeue();
            Console.WriteLine(line);
            try
            {
                Directory.CreateDirectory(SyncOptions.ConfigDirectory);
                string path = Path.Combine(SyncOptions.ConfigDirectory, "eink-sync.log");
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
            }
        }
        try { Written?.Invoke(line); } catch { }
    }
}
