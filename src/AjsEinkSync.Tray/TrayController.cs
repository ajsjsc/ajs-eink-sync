using System.Runtime.InteropServices;
using System.Windows;
using AJS.Wpf.Shell;
using AjsEinkSync.Usage;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace AjsEinkSync.Tray;

/// <summary>
/// Biểu tượng khay: hiện số % cao nhất (đỏ khi vượt ngưỡng), tooltip tóm tắt 3 dịch vụ, menu chuột phải, bấm đúp mở cửa sổ.
/// Chạy vòng đồng bộ nền theo <see cref="SyncOptions.PollMinutes"/>.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly SyncOptions _options;
    private readonly Application _app;
    private readonly SyncEngine _engine;
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<string> _hot = new();
    private Forms.NotifyIcon? _icon;
    private Forms.ToolStripMenuItem? _miOpen, _miRefresh, _miSend, _miAuto, _miExit;
    private IntPtr _hIcon;
    private MainWindow? _window;
    private CancellationTokenSource? _wait;

    public TrayController(SyncOptions options, Application app)
    {
        _options = options;
        _app = app;
        _engine = new SyncEngine(options);
        _engine.Changed += () => _app.Dispatcher.BeginInvoke(UpdateIcon);
    }

    public SyncEngine Engine => _engine;

    private static bool Vi => !string.Equals(ShellSettings.Get("Language", ShellSettings.DefaultLanguage()), "ENG", StringComparison.OrdinalIgnoreCase);
    private static string T(string vi, string en) => Vi ? vi : en;

    public void Start()
    {
        StartupRegistration.RefreshPath();
        var menu = new Forms.ContextMenuStrip();
        _miOpen = new Forms.ToolStripMenuItem("", null, (_, _) => ShowWindow()) { Font = new Drawing.Font(Forms.Control.DefaultFont, Drawing.FontStyle.Bold) };
        _miRefresh = new Forms.ToolStripMenuItem("", null, (_, _) => _ = RefreshAsync());
        _miSend = new Forms.ToolStripMenuItem("", null, (_, _) => _ = SendNowAsync());
        _miAuto = new Forms.ToolStripMenuItem("", null, (_, _) => SetAutoSync(!_options.AutoSync));
        _miExit = new Forms.ToolStripMenuItem("", null, (_, _) => Exit());
        menu.Items.AddRange(new Forms.ToolStripItem[] { _miOpen, _miRefresh, _miSend, _miAuto, new Forms.ToolStripSeparator(), _miExit });
        menu.Opening += (_, _) => UpdateMenu();
        UpdateMenu();

        _icon = new Forms.NotifyIcon { ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowWindow();
        };
        UpdateIcon();
        _ = LoopAsync(_cts.Token);
    }

    private void UpdateMenu()
    {
        if (_miOpen == null) return;
        _miOpen.Text = T("Mở AJS E-ink Sync", "Open AJS E-ink Sync");
        _miRefresh!.Text = T("Lấy số liệu", "Refresh usage");
        _miSend!.Text = T("Gửi lên màn ngay", "Send to display now");
        _miSend.Enabled = !_engine.IsSending;
        _miAuto!.Text = T("Tự đồng bộ khi số liệu đổi", "Auto-sync when usage changes");
        _miAuto.Checked = _options.AutoSync;
        _miExit!.Text = T("Thoát", "Exit");
    }

    /// <summary>Vòng nền: lấy số liệu ngay khi khởi động, sau đó mỗi PollMinutes phút (đổi cài đặt thì lượt chờ bắt đầu lại).</summary>
    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            while (!ct.IsCancellationRequested)
            {
                await Task.Run(() => _engine.TickAsync(_options.AutoSync, ct), ct);
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _wait = wait;
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, _options.PollMinutes)), wait.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                }
                _wait = null;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Bắt đầu lại lượt chờ (sau khi đổi chu kỳ / bật tự đồng bộ).</summary>
    public void Kick()
    {
        try { _wait?.Cancel(); } catch { }
    }

    public Task RefreshAsync() => Task.Run(() => _engine.RefreshAsync(_cts.Token));

    public Task SendNowAsync() => Task.Run(async () =>
    {
        await _engine.RefreshAsync(_cts.Token);
        await _engine.PushAsync(force: true, _cts.Token);
    });

    public Task<(ulong Address, string Name)?> ScanAsync() => Task.Run(() => _engine.ScanAsync(save: true, _cts.Token));

    public void SetAutoSync(bool on)
    {
        _options.AutoSync = on;
        _options.Save();
        Log.Write(on ? "Đã bật tự đồng bộ." : "Đã tắt tự đồng bộ.");
        if (on) Kick();
        _window?.RefreshAll();
    }

    public void ShowWindow()
    {
        if (_window == null)
        {
            _window = new MainWindow(this);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Exit()
    {
        _cts.Cancel();
        _window?.Close();
        if (_icon != null) _icon.Visible = false;
        _app.Shutdown();
    }

    private void UpdateIcon()
    {
        _window?.OnEngineChanged();
        if (_icon == null) return;

        var snaps = _engine.Snapshots;
        var (main, top, hot) = IconState();

        var old = _icon.Icon;
        IntPtr oldHandle = _hIcon;
        _icon.Icon = DrawIcon(top, hot, _engine.StatusWarn && main.Count == 0, out _hIcon);
        old?.Dispose();
        if (oldHandle != IntPtr.Zero) DestroyIcon(oldHandle);

        string text = "AI Usage" + (main.Count == 0
            ? " — " + T("chưa có số liệu", "no data")
            : " · " + string.Join(" · ", snaps.Select(s => $"{ShortName(s.Key)} {(s.Windows.Count > 0 ? UsageUtil.Pct(MainPercent(s)) + "%" : "—")}")));
        if (_engine.LastSentLocal is { } sent) text += "\n" + T("Gửi màn lúc ", "Sent at ") + sent.ToString("HH:mm");
        if (_engine.IsSending) text += "\n" + T("Đang gửi lên màn…", "Sending…");
        _icon.Text = text.Length > 127 ? text[..127] : text;

        // Báo một lần khi một dịch vụ vượt ngưỡng
        foreach (var (key, pct) in main)
        {
            if (pct >= _options.WarnPercent)
            {
                if (_hot.Add(key))
                    _icon.ShowBalloonTip(5000, "AI Usage",
                        T($"{ShortName(key)} đã dùng {UsageUtil.Pct(pct)}% hạn mức.", $"{ShortName(key)} has used {UsageUtil.Pct(pct)}% of its limit."),
                        Forms.ToolTipIcon.Warning);
            }
            else
            {
                _hot.Remove(key);
            }
        }
    }

    /// <summary>% chính của một dịch vụ: cửa sổ 5 giờ, không có thì cửa sổ dùng nhiều nhất.</summary>
    public static double MainPercent(UsageSnapshot s)
    {
        var windows = s.Windows;
        if (windows.Any(w => w.Group != null))
        {
            string? group = windows.GroupBy(w => w.Group).OrderByDescending(g => g.Max(w => w.UsedPercent)).First().Key;
            windows = windows.Where(w => w.Group == group).ToList();
        }
        return (windows.FirstOrDefault(w => w.Kind == WindowKind.FiveHour) ?? windows.OrderByDescending(w => w.UsedPercent).First()).UsedPercent;
    }

    public static string ShortName(string key) => key switch
    {
        "claude" => "Claude",
        "antigravity" => "Antigravity",
        "grok" => "Grok",
        _ => key
    };

    /// <summary>% chính từng dịch vụ có số liệu, % cao nhất và có vượt ngưỡng không.</summary>
    private (List<(string Key, double Pct)> Main, int? Top, bool Hot) IconState()
    {
        var main = _engine.Snapshots
            .Where(s => s.Windows.Count > 0)
            .Select(s => (s.Key, Pct: MainPercent(s)))
            .ToList();
        int? top = main.Count == 0 ? null : (int)Math.Round(main.Max(m => m.Pct));
        return (main, top, top >= _options.WarnPercent);
    }

    /// <summary>Ảnh biểu tượng khay ở kích thước tuỳ ý (để chụp xem trước).</summary>
    public Drawing.Bitmap RenderIconPreview(int size)
    {
        var (main, top, hot) = IconState();
        return RenderIcon(size, top, hot, _engine.StatusWarn && main.Count == 0);
    }

    private static Drawing.Icon DrawIcon(int? percent, bool hot, bool error, out IntPtr handle)
    {
        using var bmp = RenderIcon(32, percent, hot, error);
        handle = bmp.GetHicon();
        return Drawing.Icon.FromHandle(handle);
    }

    /// <summary>Biểu tượng: ô vuông đen (đỏ khi vượt ngưỡng) với số % hoặc chữ "AI", vạch đỏ ở đáy (vàng khi lỗi).</summary>
    private static Drawing.Bitmap RenderIcon(int size, int? percent, bool hot, bool error)
    {
        float k = size / 32f;
        var bmp = new Drawing.Bitmap(size, size);
        using var g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Drawing.Color.Transparent);
        var bg = hot ? Drawing.Color.FromArgb(220, 30, 30) : Drawing.Color.FromArgb(32, 32, 32);
        using (var path = RoundRect(new Drawing.RectangleF(0, 0, size, size), 6 * k))
        using (var brush = new Drawing.SolidBrush(bg))
            g.FillPath(brush, path);

        string text = percent is { } p ? (p >= 100 ? "!!" : p.ToString()) : "AI";
        float fontPx = (text.Length >= 2 ? 17 : 21) * k;
        using var font = new Drawing.Font("Segoe UI", fontPx, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var sf = new Drawing.StringFormat { Alignment = Drawing.StringAlignment.Center, LineAlignment = Drawing.StringAlignment.Center };
        g.DrawString(text, font, Drawing.Brushes.White, new Drawing.RectangleF(0, 0, size, 28 * k), sf);

        if (!hot)
        {
            using var bar = new Drawing.SolidBrush(error ? Drawing.Color.FromArgb(230, 160, 20) : Drawing.Color.FromArgb(220, 30, 30));
            g.FillRectangle(bar, 6 * k, 26 * k, 20 * k, 3 * k);
        }
        return bmp;
    }

    private static Drawing.Drawing2D.GraphicsPath RoundRect(Drawing.RectangleF r, float radius)
    {
        var p = new Drawing.Drawing2D.GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        _cts.Cancel();
        if (_icon != null)
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
        if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
        _engine.Dispose();
    }
}
