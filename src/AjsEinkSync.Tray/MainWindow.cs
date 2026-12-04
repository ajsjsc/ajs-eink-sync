using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AJS.Wpf.Shell;
using AjsEinkSync.Eink;
using AjsEinkSync.Usage;

namespace AjsEinkSync.Tray;

/// <summary>
/// Cửa sổ chính dựng trên AJS.Wpf.Shell, 4 trang: Tổng quan (ảnh trên màn + số liệu), Màn e-ink (địa chỉ, quét),
/// Cài đặt (đồng bộ, nguồn số liệu), Nhật ký. Đóng cửa sổ thì ứng dụng vẫn chạy ở khay.
/// </summary>
public sealed class MainWindow : ShellWindow
{
    private readonly TrayController _tray;
    private readonly SyncEngine _engine;
    private readonly SyncOptions _options;
    private readonly ShellPage _overview, _device, _settings, _log;
    private readonly Button _refresh, _send;
    private TextBox? _logBox;

    public MainWindow(TrayController tray)
    {
        _tray = tray;
        _engine = tray.Engine;
        _options = _engine.Options;

        AppTitle = "AJS E-ink Sync — AI Usage | autolisp.vn";
        Badge = "AJS";
        BadgeLabel = "AI Usage";
        RegistryKey = "Main";
        Width = 900;
        Height = 660;
        Icon = AjsLogo();

        _overview = new ShellPage
        {
            Title = "Tổng quan", TitleEn = "Overview", Glyph = "",
            Subtitle = "Ảnh đang hiển thị trên màn e-ink và hạn mức của từng dịch vụ AI.",
            SubtitleEn = "What the e-ink display shows and the limits of each AI service.",
        };
        _device = new ShellPage
        {
            Title = "Màn e-ink", TitleEn = "Display", Glyph = "",
            Subtitle = "Kết nối màn e-ink nRF52 qua Bluetooth LE.",
            SubtitleEn = "Connect the nRF52 e-ink display over Bluetooth LE.",
        };
        _settings = new ShellPage
        {
            Title = "Cài đặt", TitleEn = "Settings", Glyph = "",
            Subtitle = "Chu kỳ đồng bộ, ngưỡng cảnh báo và nguồn số liệu.",
            SubtitleEn = "Sync interval, warning threshold and data sources.",
        };
        _log = new ShellPage
        {
            Title = "Nhật ký", TitleEn = "Log", Glyph = "", Scroll = false,
            Subtitle = "Các lần lấy số liệu và gửi lên màn trong phiên này.",
            SubtitleEn = "Usage refreshes and display updates in this session.",
        };
        Pages.Add(_overview);
        Pages.Add(_device);
        Pages.Add(_settings);
        Pages.Add(_log);

        _refresh = CmdButton("Lấy số liệu", "Refresh", false);
        _refresh.Click += async (_, _) =>
        {
            _refresh.IsEnabled = false;
            try { await _tray.RefreshAsync(); }
            finally { _refresh.IsEnabled = true; }
        };
        _send = CmdButton("Gửi lên màn", "Send to display", true);
        _send.Click += async (_, _) =>
        {
            _send.IsEnabled = false;
            try { await _tray.SendNowAsync(); }
            finally { _send.IsEnabled = true; }
        };
        var hide = CmdButton("Ẩn xuống khay", "Hide to tray", false);
        hide.Click += (_, _) => Close();
        CommandBar = new StackPanel { Orientation = Orientation.Horizontal, Children = { _refresh, _send, hide } };

        RefreshAll();
        LanguageChanged += (_, _) => RefreshAll();
        Loaded += (_, _) => ShowEngineStatus();
        Log.Written += OnLogWritten;
        Closed += (_, _) => Log.Written -= OnLogWritten;
    }

    protected override string VersionText =>
        "v" + (typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "");

    private LogoAnimator? _logo;

    /// <summary>Logo AJS (Assets/logo-ajs.svg) làm biểu tượng thanh tiêu đề; lỗi thì dùng app.ico.</summary>
    private static ImageSource? AjsLogo()
    {
        try
        {
            var reader = new SharpVectors.Converters.FileSvgReader(new SharpVectors.Renderers.Wpf.WpfDrawingSettings());
            using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/logo-ajs.svg")).Stream;
            var drawing = reader.Read(stream);
            if (drawing != null)
            {
                var img = new DrawingImage(drawing);
                img.Freeze();
                return img;
            }
        }
        catch
        {
        }
        try { return BitmapFrame.Create(new Uri("pack://application:,,,/app.ico")); } catch { return null; }
    }

    /// <summary>Ô huy hiệu đầu thanh bên: thay chữ bằng logo AJS chuyển động (không sửa bản chép AJS.Wpf.Shell).</summary>
    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Badge") is not TextBlock badge || badge.Parent is not Border box) return;

        SharpVectors.Converters.SvgViewbox Layer(string file, Transform transform, double originY = 0.5) => new()
        {
            Source = new Uri($"pack://application:,,,/Assets/{file}"),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, originY),
            RenderTransform = transform,
        };
        var ring = Layer("logo-ring.svg", new RotateTransform());
        var disk = Layer("logo-disk.svg", new ScaleTransform());
        // Tâm phóng to của chữ A: giữa thân chữ (≈ 0,45 chiều cao)
        var a = Layer("logo-a.svg", new ScaleTransform(), 0.45);

        var host = new Grid { Width = 56, Height = 56, Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "autolisp.vn — AutoLISP Just Simple" };
        host.Children.Add(ring);
        host.Children.Add(disk);
        host.Children.Add(a);
        host.MouseLeftButtonUp += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("https://autolisp.vn") { UseShellExecute = true }); } catch { }
        };
        box.Width = box.Height = 56;
        box.Background = Brushes.Transparent;
        box.Child = host;

        _logo = new LogoAnimator(ring, disk, a);
        _logo.Intro();
    }

    /// <summary>Dựng lại mọi trang (đổi ngôn ngữ, đổi cài đặt từ menu khay).</summary>
    public void RefreshAll()
    {
        _overview.Content = BuildOverview();
        _device.Content = BuildDevice();
        _settings.Content = BuildSettings();
        _log.Content = BuildLog();
        CollectAll();
    }

    /// <summary>Số liệu / trạng thái đổi (gọi trên luồng giao diện).</summary>
    public void OnEngineChanged()
    {
        _overview.Content = BuildOverview();
        _send.IsEnabled = !_engine.IsSending;
        _logo?.SetBusy(_engine.IsSending);
        ShowEngineStatus();
    }

    private void ShowEngineStatus() => SetStatus(_engine.Status, _engine.Status, _engine.StatusWarn);

    #region Tổng quan

    private UIElement BuildOverview()
    {
        var root = new StackPanel();

        var card = Card("", T("Ảnh trên màn e-ink", "E-ink display image"));
        var body = (StackPanel)card.Child;
        if (_engine.PreviewPng is { } png)
        {
            var img = new Image
            {
                Source = LoadPng(png),
                Width = EinkRenderer.Width * 2,
                Height = EinkRenderer.Height * 2,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            body.Children.Add(new Border
            {
                Child = img,
                BorderBrush = (Brush)FindResource("Sh.Stroke"),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 4),
            });
        }
        else
        {
            body.Children.Add(Body(T("Đang lấy số liệu lần đầu…", "Fetching usage for the first time…")));
        }
        string fetched = _engine.LastFetchLocal is { } f ? f.ToString("HH:mm dd/MM", CultureInfo.InvariantCulture) : "—";
        string sent = _engine.LastSentLocal is { } s ? s.ToString("HH:mm dd/MM", CultureInfo.InvariantCulture) : T("chưa gửi trong phiên này", "not sent this session");
        body.Children.Add(Caption(T($"Số liệu lúc {fetched} · gửi lên màn: {sent} · tự đồng bộ: {(_options.AutoSync ? "bật" : "tắt")}",
            $"Usage at {fetched} · sent: {sent} · auto-sync: {(_options.AutoSync ? "on" : "off")}")));
        root.Children.Add(card);

        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 12) };
        foreach (string key in UsageCollector.Order)
        {
            var snap = _engine.Snapshots.FirstOrDefault(x => x.Key == key);
            grid.Children.Add(StatTile(key, snap));
        }
        root.Children.Add(grid);

        var note = Card("", T("Lưu ý", "Note"));
        ((StackPanel)note.Child).Children.Add(Body(T(
            "Mỗi lần làm mới màn 3 màu mất khoảng 30 giây và tốn pin, nên ứng dụng chỉ gửi khi số liệu đổi và cách lần trước ít nhất "
            + _options.EffectiveMinSendMinutes + " phút. Đừng để hai ứng dụng cùng gửi lên một màn (vd tắt tùy chọn e-ink của AJS SmartClip).",
            "A 3-colour refresh takes about 30 seconds and drains the battery, so the app only sends when usage changes and at least "
            + _options.EffectiveMinSendMinutes + " minutes after the last update. Don't let two apps drive the same display.")));
        root.Children.Add(note);
        return root;
    }

    private Border StatTile(string key, UsageSnapshot? snap)
    {
        var sp = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(new TextBlock { Style = Res("TileTitle"), Text = TrayController.ShortName(key), Foreground = (Brush)FindResource("Sh.Text") });
        if (snap?.Plan is { } plan)
        {
            var badge = new TextBlock { Style = Res("Caption"), Text = plan, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(badge, Dock.Right);
            head.Children.Insert(0, badge);
        }
        sp.Children.Add(head);

        if (snap == null || snap.Windows.Count == 0)
        {
            sp.Children.Add(new TextBlock { Style = Res("StatValue"), Text = "—", Margin = new Thickness(0, 4, 0, 2) });
            sp.Children.Add(Caption(snap == null ? T("Đang tắt", "Disabled") : snap.Error ?? T("Không có số liệu", "No data")));
        }
        else
        {
            double main = TrayController.MainPercent(snap);
            var value = new TextBlock { Style = Res("StatValue"), Text = UsageUtil.Pct(main) + "%", Margin = new Thickness(0, 4, 0, 2) };
            if (main >= _options.WarnPercent) value.Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x30, 0x30));
            sp.Children.Add(value);
            // Nhiều nhóm model (Antigravity): hiện nhóm chính, nhóm khác chỉ hiện khi đã dùng
            string? mainGroup = snap.Windows.Any(w => w.Group != null)
                ? snap.Windows.GroupBy(w => w.Group).OrderByDescending(g => g.Max(w => w.UsedPercent)).First().Key
                : null;
            foreach (var w in snap.Windows.Where(w => w.Group == mainGroup || w.UsedPercent > 0))
            {
                string reset = w.ResetsAtUtc is { } r ? " · " + T("làm mới ", "resets ") + r.ToLocalTime().ToString("HH:mm dd/MM", CultureInfo.InvariantCulture) : "";
                sp.Children.Add(Caption($"{(w.Group != null ? Short(w.Group) + " " : "")}{w.Label} {UsageUtil.Pct(w.UsedPercent)}%{reset}"));
            }
        }
        return new Border { Style = Res("StatTile"), Child = sp, Margin = new Thickness(0, 0, 8, 0) };
    }

    private static string Short(string group) =>
        group.Contains("Gemini", StringComparison.OrdinalIgnoreCase) ? "Gemini"
        : group.Contains("Claude", StringComparison.OrdinalIgnoreCase) ? "Claude/GPT"
        : group;

    private static BitmapImage LoadPng(byte[] png)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    #endregion

    #region Màn e-ink

    private UIElement BuildDevice()
    {
        var root = new StackPanel();

        var card = Card("", T("Màn đang dùng", "Current display"));
        var body = (StackPanel)card.Child;
        body.Children.Add(Body(T("Để trống địa chỉ thì lần gửi đầu tiên ứng dụng tự quét màn có tên bắt đầu bằng tiền tố dưới đây và lưu lại.",
            "Leave the address empty and the app scans for a display whose name starts with the prefix below on the first send.")));

        body.Children.Add(FieldLabel(T("Địa chỉ Bluetooth (12 ký tự hex)", "Bluetooth address (12 hex digits)")));
        var address = new TextBox { Text = _options.DeviceAddress ?? "", Width = 220, HorizontalAlignment = HorizontalAlignment.Left, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        body.Children.Add(address);

        body.Children.Add(FieldLabel(T("Tiền tố tên khi quét", "Name prefix to scan for")));
        var prefix = new TextBox { Text = _options.DeviceNamePrefix, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(prefix);

        var actions = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var save = MakeButton(T("Lưu", "Save"), true);
        save.Click += (_, _) =>
        {
            string a = address.Text.Trim();
            if (a.Length > 0 && !EpdBleSender.TryParseAddress(a, out _))
            {
                SetStatus("Địa chỉ không hợp lệ (cần 12 ký tự hex, vd AABBCCDDEEFF).", "Invalid address (12 hex digits, e.g. AABBCCDDEEFF).", true);
                return;
            }
            _options.DeviceAddress = a.Length == 0 ? null : a.Replace(":", "").Replace("-", "").ToUpperInvariant();
            _options.DeviceNamePrefix = string.IsNullOrWhiteSpace(prefix.Text) ? new SyncOptions().DeviceNamePrefix : prefix.Text.Trim();
            _options.Save();
            SetStatus("Đã lưu thông tin màn.", "Display settings saved.");
        };
        var scan = MakeButton(T("Quét tìm màn", "Scan for display"), false);
        scan.Click += async (_, _) =>
        {
            scan.IsEnabled = false;
            try
            {
                var found = await _tray.ScanAsync();
                if (found != null) address.Text = EpdBleSender.FormatAddress(found.Value.Address);
            }
            finally
            {
                scan.IsEnabled = true;
            }
        };
        var clear = MakeButton(T("Xoá địa chỉ (tự quét)", "Clear (auto-scan)"), false);
        clear.Click += (_, _) =>
        {
            address.Text = "";
            _options.DeviceAddress = null;
            _options.Save();
            SetStatus("Đã xoá địa chỉ — lần gửi tới sẽ tự quét.", "Address cleared — the next send will scan.");
        };
        actions.Children.Add(save);
        actions.Children.Add(scan);
        actions.Children.Add(clear);
        body.Children.Add(actions);
        body.Children.Add(Caption(T("Không quét thấy màn: kiểm tra pin, ngắt kết nối với điện thoại/trang web khác rồi quét lại (màn không có nút thì tháo lắp pin để khởi động lại).",
            "Display not found: check its battery, disconnect it from phones/web pages, then scan again (no button? re-insert the battery to restart it).")));
        root.Children.Add(card);

        var hw = Card("", T("Phần cứng hỗ trợ", "Supported hardware"));
        var hwBody = (StackPanel)hw.Child;
        hwBody.Children.Add(Row(T("Màn 2.13\" 250×128 đen / trắng / đỏ", "2.13\" 250×128 black / white / red"),
            T("Chip nRF52, firmware EPD-nRF5 (tên quảng bá NRF_EPD_xxxx), model 2, panel 0x21, gói ảnh kiểu cũ không RLE.",
              "nRF52 chip, EPD-nRF5 firmware (advertises as NRF_EPD_xxxx), model 2, panel 0x21, legacy non-RLE image packets."), false));
        hwBody.Children.Add(Row(T("Máy tính", "Computer"),
            T("Windows 10 2004 (19041) trở lên, có Bluetooth LE.", "Windows 10 2004 (19041) or later with Bluetooth LE."), true));
        root.Children.Add(hw);
        return root;
    }

    #endregion

    #region Cài đặt

    private UIElement BuildSettings()
    {
        var root = new StackPanel();

        var sync = Card("", T("Đồng bộ", "Sync"));
        var syncBody = (StackPanel)sync.Child;
        syncBody.Children.Add(Toggle(T("Tự gửi lên màn khi số liệu đổi", "Send to the display when usage changes"),
            T("Tắt thì chỉ cập nhật số liệu; gửi bằng nút \"Gửi lên màn\".", "When off, usage is only refreshed; use \"Send to display\"."),
            _options.AutoSync, v => _tray.SetAutoSync(v), false));
        syncBody.Children.Add(Toggle(T("Chạy cùng Windows", "Start with Windows"),
            T("Tự chạy ẩn xuống khay khi đăng nhập Windows.", "Start hidden in the tray when you sign in to Windows."),
            StartupRegistration.IsEnabled, v =>
            {
                StartupRegistration.Set(v);
                SetStatus(v ? "Đã bật chạy cùng Windows." : "Đã tắt chạy cùng Windows.", v ? "Start with Windows enabled." : "Start with Windows disabled.");
            }, false));
        syncBody.Children.Add(Number(T("Chu kỳ lấy số liệu (phút)", "Refresh interval (minutes)"),
            T("Gọi các CLI để lấy hạn mức mới.", "How often the CLIs are queried."), _options.PollMinutes, 1, 120,
            v => { _options.PollMinutes = v; _tray.Kick(); }, false));
        syncBody.Children.Add(Number(T("Khoảng cách tối thiểu giữa 2 lần gửi (phút)", "Minimum minutes between updates"),
            T("Không dưới 10 phút để giữ pin và tuổi thọ màn.", "At least 10 minutes to save battery and the panel."), _options.MinSendMinutes, 10, 240,
            v => _options.MinSendMinutes = v, false));
        syncBody.Children.Add(Number(T("Ngưỡng cảnh báo (%)", "Warning threshold (%)"),
            T("Từ mức này cột trên màn và biểu tượng khay chuyển đỏ.", "From this level the column and tray icon turn red."), _options.WarnPercent, 1, 100,
            v => _options.WarnPercent = v, false));

        var footerRow = new StackPanel();
        footerRow.Children.Add(new TextBlock { Style = Res("RowTitle"), Text = T("Chân trang", "Footer") });
        footerRow.Children.Add(new TextBlock { Style = Res("RowDesc"), Text = T("Dòng cuối trên màn (tự bỏ dấu tiếng Việt).", "Bottom line on the display (diacritics removed).") });
        var footer = new TextBox { Text = _options.Footer, Margin = new Thickness(0, 6, 0, 0), MaxLength = 48 };
        footer.LostFocus += (_, _) =>
        {
            string v = string.IsNullOrWhiteSpace(footer.Text) ? new SyncOptions().Footer : footer.Text.Trim();
            if (v == _options.Footer) return;
            _options.Footer = v;
            footer.Text = v;
            _options.Save();
            SetStatus("Đã lưu chân trang — áp dụng ở lần vẽ tới.", "Footer saved — applies to the next render.");
        };
        footerRow.Children.Add(footer);
        syncBody.Children.Add(new Border { Style = Res("RowBoxLast"), Child = footerRow });
        root.Children.Add(sync);

        var src = Card("", T("Nguồn số liệu", "Data sources"));
        var srcBody = (StackPanel)src.Child;
        srcBody.Children.Add(Toggle("Claude", T("Claude Code CLI (claude -p /usage) và file rate_limits của statusLine.", "Claude Code CLI (claude -p /usage) and the statusLine rate_limits file."),
            _options.EnableClaude, v => _options.EnableClaude = v, false));
        srcBody.Children.Add(Toggle(T("Gọi claude -p /usage", "Run claude -p /usage"),
            T("Lệnh cục bộ, không tốn token. Tắt thì chỉ đọc file statusLine.", "Local command, no tokens used. When off, only the statusLine file is read."),
            _options.UseClaudeCli, v => _options.UseClaudeCli = v, false));
        srcBody.Children.Add(Toggle("Antigravity", "agy -p /usage --output-format json", _options.EnableAntigravity, v => _options.EnableAntigravity = v, false));
        srcBody.Children.Add(Toggle("Grok", "grok agent stdio → _x.ai/billing", _options.EnableGrok, v => _options.EnableGrok = v, true));
        root.Children.Add(src);

        var file = Card("", T("Tệp cấu hình", "Configuration file"));
        var fileBody = (StackPanel)file.Child;
        fileBody.Children.Add(Body(SyncOptions.ConfigPath));
        var open = MakeButton(T("Mở thư mục", "Open folder"), false);
        open.Margin = new Thickness(0, 10, 0, 0);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{SyncOptions.ConfigDirectory}\"") { UseShellExecute = true }); }
            catch (Exception ex) { SetStatus(ex.Message, ex.Message, true); }
        };
        fileBody.Children.Add(open);
        root.Children.Add(file);
        return root;
    }

    private UIElement Toggle(string title, string desc, bool value, Action<bool> apply, bool last)
    {
        var cb = new CheckBox { Style = Res("SettingRow"), IsChecked = value, Content = RowContent(title, desc) };
        void Changed(bool v)
        {
            apply(v);
            _options.Save();
            SetStatus("Đã lưu: " + title + (v ? " — bật." : " — tắt."), "Saved: " + title + (v ? " — on." : " — off."));
        }
        cb.Checked += (_, _) => Changed(true);
        cb.Unchecked += (_, _) => Changed(false);
        return new Border { Style = Res(last ? "RowBoxLast" : "RowBox"), Child = cb };
    }

    private UIElement Number(string title, string desc, int value, int min, int max, Action<int> apply, bool last)
    {
        var dock = new DockPanel();
        var box = new TextBox { Style = Res("NumBox"), Text = value.ToString(CultureInfo.InvariantCulture), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(box, Dock.Right);
        dock.Children.Add(box);
        dock.Children.Add(RowContent(title, desc));
        void Commit()
        {
            if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < min || v > max)
            {
                SetStatus($"{title}: nhập số từ {min} đến {max}.", $"{title}: enter a number from {min} to {max}.", true);
                return;
            }
            if (v == value) return;
            value = v;
            apply(v);
            _options.Save();
            SetStatus($"Đã lưu: {title} = {v}.", $"Saved: {title} = {v}.");
        }
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        return new Border { Style = Res(last ? "RowBoxLast" : "RowBox"), Child = dock };
    }

    #endregion

    #region Nhật ký

    private UIElement BuildLog()
    {
        _logBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(8),
            Text = string.Join(Environment.NewLine, Log.RecentLines()),
            AcceptsReturn = true,
        };
        _logBox.Loaded += (_, _) => _logBox.ScrollToEnd();
        return _logBox;
    }

    private void OnLogWritten(string line) => Dispatcher.BeginInvoke(() =>
    {
        if (_logBox == null) return;
        _logBox.AppendText((_logBox.Text.Length > 0 ? Environment.NewLine : "") + line);
        _logBox.ScrollToEnd();
    });

    #endregion

    #region Điều khiển theo style của AJS.Wpf.Shell

    private Style Res(string key) => (Style)FindResource(key);

    private Border Card(string glyph, string title)
    {
        var header = new DockPanel { LastChildFill = true };
        header.Children.Add(new TextBlock { Style = Res("CardIcon"), Text = glyph });
        header.Children.Add(new TextBlock { Style = Res("CardTitle"), Text = title, TextTrimming = TextTrimming.CharacterEllipsis });
        var body = new StackPanel();
        body.Children.Add(header);
        return new Border { Style = Res("Card"), Child = body };
    }

    private TextBlock Body(string text) => new() { Style = Res("BodyText"), Text = text, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

    private TextBlock Caption(string text) =>
        new() { Style = Res("Caption"), Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None, Margin = new Thickness(0, 4, 0, 0) };

    private TextBlock FieldLabel(string text) => new() { Style = Res("FieldLabel"), Text = text, Margin = new Thickness(0, 12, 0, 4) };

    private UIElement Row(string title, string desc, bool last)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Style = Res("RowTitle"), Text = title });
        sp.Children.Add(new TextBlock { Style = Res("RowDesc"), Text = desc });
        return new Border { Style = Res(last ? "RowBoxLast" : "RowBox"), Child = sp };
    }

    private UIElement RowContent(string title, string desc)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        sp.Children.Add(new TextBlock { Style = Res("RowTitle"), Text = title });
        sp.Children.Add(new TextBlock { Style = Res("RowDesc"), Text = desc });
        return sp;
    }

    private Button MakeButton(string text, bool primary) =>
        new() { Content = text, Style = Res(primary ? "ShPrimaryButton" : "ShButton"), Margin = new Thickness(0, 0, 8, 4) };

    /// <summary>Nút trên thanh lệnh: chữ tiếng Anh qua Loc.En để ShellWindow tự đổi khi đổi ngôn ngữ.</summary>
    private Button CmdButton(string vi, string en, bool primary)
    {
        // Không đặt IsDefault: Enter trong ô số của trang Cài đặt sẽ bấm nhầm "Gửi lên màn"
        var b = new Button { Content = vi, Style = Res(primary ? "ShPrimaryButton" : "ShButton") };
        Loc.SetEn(b, en);
        return b;
    }

    #endregion
}
