using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

// Khung cửa sổ WPF dùng chung của AJS (tách từ LdtShellWindow của LDT3D, gốc cửa sổ B2ESET/VFCC).
// Không phụ thuộc AutoCAD hay lhBasic: dùng được trong plugin (net472/net48, liên kết mã nguồn) và app độc lập
// (net10.0-windows, vd B2E Standalone). C# 7.3. Hướng dẫn: README.md cùng thư mục.

namespace AJS.Wpf.Shell
{
    /// <summary>Chữ tiếng Anh của một điều khiển (Text của TextBlock, Content chuỗi của nút / ô chọn); tiếng Việt là chữ gốc trong XAML.</summary>
    public static class Loc
    {
        public static readonly DependencyProperty EnProperty =
            DependencyProperty.RegisterAttached("En", typeof(string), typeof(Loc), new PropertyMetadata(null));

        public static string GetEn(DependencyObject o) => (string)o.GetValue(EnProperty);
        public static void SetEn(DependencyObject o, string v) => o.SetValue(EnProperty, v);
    }

    /// <summary>
    /// Nơi lưu cài đặt giao diện (Sáng / Tối, ngôn ngữ, trang đang mở). Mặc định: HKCU\Software\AJS\Shell.
    /// Host đổi bằng <see cref="Use"/> (vd plugin dùng Regs của lhBasic, app lưu JSON).
    /// </summary>
    public static class ShellSettings
    {
        public const string DefaultRegistryPath = @"Software\AJS\Shell";

        private static Func<string, string, string> _get = RegistryGet;
        private static Action<string, string> _set = RegistrySet;

        /// <summary>Đặt hàm đọc (khoá, mặc định → giá trị) và ghi (khoá, giá trị).</summary>
        public static void Use(Func<string, string, string> get, Action<string, string> set)
        {
            _get = get ?? RegistryGet;
            _set = set ?? RegistrySet;
        }

        /// <summary>
        /// Ngôn ngữ mặc định khi chưa có khoá "Language" (QA Autodesk 27/11/2026: máy thử tiếng Anh hiện cửa sổ AJS Updater tiếng Việt):
        /// Windows dùng ngôn ngữ hoặc định dạng vùng tiếng Việt → VIE, còn lại → ENG.
        /// </summary>
        public static string DefaultLanguage()
        {
            try
            {
                bool vi = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                       || System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "vi"
                       || System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "vi";
                return vi ? "VIE" : "ENG";
            }
            catch
            {
                return "ENG";
            }
        }

        public static string Get(string key, string fallback)
        {
            try { return _get(key, fallback) ?? fallback; }
            catch { return fallback; }
        }

        public static void Set(string key, string value)
        {
            try { _set(key, value); }
            catch { }
        }

        private static string RegistryGet(string key, string fallback)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(DefaultRegistryPath))
                return k?.GetValue(key) as string ?? fallback;
        }

        private static void RegistrySet(string key, string value)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(DefaultRegistryPath))
                k?.SetValue(key, value ?? "");
        }
    }

    /// <summary>
    /// Màu giao diện Sáng / Tối (như VFCC / B2E): gán các khoá Sh.* vào Resources của cửa sổ, điều khiển trong ShellControls.xaml
    /// dùng DynamicResource nên đổi ngay. Lựa chọn lưu qua <see cref="ShellSettings"/> (khoá "Theme").
    /// </summary>
    public static class ShellTheme
    {
        public const string KeyTheme = "Theme";

        public static bool IsDark => !string.Equals(ShellSettings.Get(KeyTheme, "Dark"), "Light", StringComparison.OrdinalIgnoreCase);

        public static void Save(bool dark) => ShellSettings.Set(KeyTheme, dark ? "Dark" : "Light");

        public static void Apply(ResourceDictionary res, bool dark)
        {
            void B(string key, uint argb)
            {
                var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
                b.Freeze();
                res[key] = b;
            }
            if (dark)
            {
                B("Sh.AppBg", 0xFF202020); B("Sh.RailBg", 0xFF1C1C1C); B("Sh.CardBg", 0xFF2B2B2B); B("Sh.ControlBg", 0xFF343434);
                B("Sh.InputBg", 0xFF1F1F1F); B("Sh.HeaderBg", 0xFF262626); B("Sh.RowAlt", 0x08FFFFFF); B("Sh.Stroke", 0xFF3A3A3A);
                B("Sh.StrokeStrong", 0xFF6A6A6A); B("Sh.Scroll", 0xFF5A5A5A); B("Sh.Text", 0xFFFFFFFF); B("Sh.TextSecondary", 0xFFC8C8C8);
                B("Sh.TextTertiary", 0xFF9A9A9A); B("Sh.Accent", 0xFF4CC2FF); B("Sh.AccentSoft", 0x334CC2FF); B("Sh.TextOnAccent", 0xFF000000);
                B("Sh.NavHover", 0xFF2D2D2D); B("Sh.NavSelected", 0xFF333333);
            }
            else
            {
                B("Sh.AppBg", 0xFFF3F3F3); B("Sh.RailBg", 0xFFEBEBEB); B("Sh.CardBg", 0xFFFFFFFF); B("Sh.ControlBg", 0xFFFBFBFB);
                B("Sh.InputBg", 0xFFFFFFFF); B("Sh.HeaderBg", 0xFFF7F7F7); B("Sh.RowAlt", 0x06000000); B("Sh.Stroke", 0xFFE0E0E0);
                B("Sh.StrokeStrong", 0xFF8A8A8A); B("Sh.Scroll", 0xFFC2C2C2); B("Sh.Text", 0xFF1B1B1B); B("Sh.TextSecondary", 0xFF5D5D5D);
                B("Sh.TextTertiary", 0xFF8A8A8A); B("Sh.Accent", 0xFF0067C0); B("Sh.AccentSoft", 0x1F0067C0); B("Sh.TextOnAccent", 0xFFFFFFFF);
                B("Sh.NavHover", 0xFFE6E6E6); B("Sh.NavSelected", 0xFFDDDDDD);
            }
        }
    }

    /// <summary>Một trang của ShellWindow: mục trên thanh bên (biểu tượng Segoe Fluent + nhãn) và nội dung.</summary>
    [ContentProperty("Content")]
    public class ShellPage : ContentControl
    {
        /// <summary>Nhãn trên thanh bên và tiêu đề trang (tiếng Việt).</summary>
        public string Title { get; set; } = "";
        public string TitleEn { get; set; }
        /// <summary>Nhãn ngắn trên thanh bên (bỏ trống: dùng Title).</summary>
        public string NavLabel { get; set; }
        public string NavLabelEn { get; set; }
        /// <summary>Mô tả dưới tiêu đề trang.</summary>
        public string Subtitle { get; set; } = "";
        public string SubtitleEn { get; set; }
        /// <summary>Ký tự biểu tượng Segoe Fluent Icons, vd "&#xE713;" (Cài đặt).</summary>
        public string Glyph { get; set; } = "";
        /// <summary>Màu nhấn của mục trên thanh bên.</summary>
        public Brush Accent { get; set; } = new SolidColorBrush(Color.FromRgb(0x3B, 0x9E, 0xDB));
        /// <summary>true (mặc định): nội dung đặt trong ScrollViewer dọc.</summary>
        public bool Scroll { get; set; } = true;

        internal RadioButton Nav;
        internal FrameworkElement View;
    }

    /// <summary>
    /// Khung cửa sổ WPF dùng chung của AJS – bố cục theo cửa sổ B2ESET (gốc VFCC): thanh tiêu đề riêng, thanh bên chọn trang,
    /// đầu trang, thanh lệnh có dòng trạng thái; giao diện Sáng / Tối, Tiếng Việt / English (chữ tiếng Anh đặt bằng Loc.En).
    /// <para>Dùng: XAML gốc &lt;shell:ShellWindow x:Class="…" AppTitle="…" Badge="B2E"&gt;, các trang đặt trong
    /// &lt;shell:ShellWindow.Pages&gt;&lt;shell:ShellPage Title="…" Glyph="…"&gt;…&lt;/shell:ShellPage&gt;, nút lệnh trong
    /// &lt;shell:ShellWindow.CommandBar&gt;. Không đặt &lt;Window.Resources&gt; ở cửa sổ con (sẽ thay mất từ điển dùng chung) –
    /// đặt tài nguyên riêng vào Resources của trang.</para>
    /// <para>Host đổi nơi lưu cài đặt / ngôn ngữ / phiên bản bằng cách ghi đè các hàm Load…/Save…/VersionText (vd LdtShellWindow).</para>
    /// </summary>
    public class ShellWindow : Window
    {
        private bool _dark, _vie;
        private int _page = -1;
        private string _statusVi = "", _statusEn = "";
        private readonly Dictionary<DependencyObject, string> _viText = new Dictionary<DependencyObject, string>();

        private Border _root;
        private StackPanel _rail;
        private ContentPresenter _pageHost;
        private TextBlock _appTitle, _version, _badge, _badgeLabel, _pageTitle, _pageSubtitle, _status, _langLabel, _themeLabel, _themeGlyph;
        private Ellipse _statusDot;
        private Button _max;

        public ShellWindow()
        {
            Resources.MergedDictionaries.Add(new ShellControls());
            Style = (Style)FindResource("ShellWindowStyle");
            _dark = LoadDark();
            _vie = LoadVietnamese();
            ShellTheme.Apply(Resources, _dark);

            Width = 940; Height = 680; MinWidth = 640; MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Pages = new ObservableCollection<ShellPage>();
            Loaded += OnShellLoaded;
            // cửa sổ con đặt Width/Height lớn (vd 1120×880): không vượt vùng làm việc của màn hình
            SourceInitialized += (s, e) =>
            {
                var wa = SystemParameters.WorkArea;
                if (Width > wa.Width - 20) Width = wa.Width - 20;
                if (Height > wa.Height - 20) Height = wa.Height - 20;
            };
            StateChanged += (s, e) => UpdateMaxState();
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && CloseOnEscape) { e.Handled = true; Close(); } };
        }

        #region Điểm mở rộng cho host

        /// <summary>Đọc lựa chọn Sáng / Tối (mặc định: <see cref="ShellTheme.IsDark"/>).</summary>
        protected virtual bool LoadDark() => ShellTheme.IsDark;

        /// <summary>Lưu lựa chọn Sáng / Tối.</summary>
        protected virtual void SaveDark(bool dark) => ShellTheme.Save(dark);

        /// <summary>
        /// Đọc ngôn ngữ (mặc định: khoá "Language" = VIE / ENG trong <see cref="ShellSettings"/>; máy chưa có khoá lấy theo
        /// <see cref="ShellSettings.DefaultLanguage"/>, tức tiếng Anh trên Windows không dùng tiếng Việt).
        /// </summary>
        protected virtual bool LoadVietnamese() =>
            !string.Equals(ShellSettings.Get("Language", ShellSettings.DefaultLanguage()), "ENG", StringComparison.OrdinalIgnoreCase);

        /// <summary>Lưu ngôn ngữ.</summary>
        protected virtual void SaveVietnamese(bool vie) => ShellSettings.Set("Language", vie ? "VIE" : "ENG");

        /// <summary>Đọc trang đang mở theo <see cref="RegistryKey"/>.</summary>
        protected virtual string LoadPage(string key, string name) => ShellSettings.Get(key + "." + name, "0");

        /// <summary>Lưu trang đang mở theo <see cref="RegistryKey"/>.</summary>
        protected virtual void SavePage(string key, string name, string value) => ShellSettings.Set(key + "." + name, value);

        /// <summary>Chữ phiên bản trên thanh tiêu đề (vd "v2026.11.18"); null/trống: ẩn.</summary>
        protected virtual string VersionText => null;

        #endregion

        #region Thuộc tính

        public ObservableCollection<ShellPage> Pages { get; }

        public static readonly DependencyProperty CommandBarProperty =
            DependencyProperty.Register(nameof(CommandBar), typeof(object), typeof(ShellWindow), new PropertyMetadata(null));

        /// <summary>Nội dung bên phải thanh lệnh (thường là StackPanel các nút Huỷ / Áp dụng / Lưu).</summary>
        public object CommandBar { get => GetValue(CommandBarProperty); set => SetValue(CommandBarProperty, value); }

        /// <summary>Tên trên thanh tiêu đề, vd "AJS B2E — Block Table to Excel".</summary>
        public string AppTitle { get; set; } = "AJS";
        public string AppTitleEn { get; set; }
        /// <summary>Chữ trong ô huy hiệu trên thanh bên (2–4 ký tự, vd mã lệnh).</summary>
        public string Badge { get; set; } = "AJS";
        public string BadgeLabel { get; set; } = "";
        public string BadgeLabelEn { get; set; }
        /// <summary>Khoá để nhớ trang đang mở; trống: không nhớ.</summary>
        public string RegistryKey { get; set; } = "";
        /// <summary>Esc đóng cửa sổ (mặc định có).</summary>
        public bool CloseOnEscape { get; set; } = true;

        public bool IsVietnamese => _vie;
        public bool IsDark => _dark;
        public int PageIndex => _page;

        /// <summary>Sau khi đổi ngôn ngữ (cửa sổ con cập nhật chữ tự đặt bằng code).</summary>
        public event EventHandler LanguageChanged;

        #endregion

        #region Khung

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _root = T<Border>("PART_Root");
            _rail = T<StackPanel>("PART_Rail");
            _pageHost = T<ContentPresenter>("PART_Page");
            _appTitle = T<TextBlock>("PART_AppTitle");
            _version = T<TextBlock>("PART_Version");
            _badge = T<TextBlock>("PART_Badge");
            _badgeLabel = T<TextBlock>("PART_BadgeLabel");
            _pageTitle = T<TextBlock>("PART_PageTitle");
            _pageSubtitle = T<TextBlock>("PART_PageSubtitle");
            _status = T<TextBlock>("PART_Status");
            _statusDot = T<Ellipse>("PART_StatusDot");
            _langLabel = T<TextBlock>("PART_LanguageLabel");
            _themeLabel = T<TextBlock>("PART_ThemeLabel");
            _themeGlyph = T<TextBlock>("PART_ThemeGlyph");
            _max = T<Button>("PART_Max");
            if (T<Button>("PART_Min") is Button min) min.Click += (s, e) => WindowState = WindowState.Minimized;
            if (_max != null) _max.Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            if (T<Button>("PART_Close") is Button close) close.Click += (s, e) => Close();
            if (T<Button>("PART_Language") is Button lang) lang.Click += (s, e) => SetLanguage(!_vie);
            if (T<Button>("PART_Theme") is Button theme) theme.Click += (s, e) => SetTheme(!_dark);
            if (_version != null)
            {
                var v = VersionText;
                _version.Text = v ?? "";
                if (string.IsNullOrEmpty(v)) _version.Visibility = Visibility.Collapsed;
            }
        }

        private T1 T<T1>(string n) where T1 : class => GetTemplateChild(n) as T1;

        private void OnShellLoaded(object sender, RoutedEventArgs e)
        {
            BuildRail();
            CollectAll();
            int page = 0;
            if (!string.IsNullOrEmpty(RegistryKey)) int.TryParse(LoadPage(RegistryKey, GetType().Name + "Page"), out page);
            if (page < 0 || page >= Pages.Count) page = 0;
            ApplyLanguage();
            if (Pages.Count > 0) Pages[page].Nav.IsChecked = true;
            if (_statusVi.Length == 0) SetStatus("Sẵn sàng.", "Ready.", false);
            UpdateMaxState();
        }

        private void BuildRail()
        {
            if (_rail == null) return;
            _rail.Children.Clear();
            var navStyle = (Style)FindResource("RailNav");
            var glyphStyle = (Style)FindResource("NavGlyph");
            var labelStyle = (Style)FindResource("RailLabel");
            for (int i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                var label = new TextBlock { Style = labelStyle };
                var nav = new RadioButton
                {
                    Style = navStyle,
                    Tag = i,
                    BorderBrush = p.Accent,
                    Content = new StackPanel { Children = { new TextBlock { Style = glyphStyle, Text = p.Glyph }, label } },
                };
                nav.Checked += (s, e) => ShowPage((int)((FrameworkElement)s).Tag);
                p.Nav = nav;
                p.View = p.Scroll
                    ? new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = p }
                    : (FrameworkElement)p;
                _rail.Children.Add(nav);
            }
        }

        /// <summary>Mở trang thứ idx (0-based).</summary>
        public void ShowPage(int idx)
        {
            if (idx < 0 || idx >= Pages.Count) return;
            _page = idx;
            if (Pages[idx].Nav != null && Pages[idx].Nav.IsChecked != true) Pages[idx].Nav.IsChecked = true;
            if (_pageHost != null) _pageHost.Content = Pages[idx].View ?? Pages[idx];
            UpdateHeader();
            if (!string.IsNullOrEmpty(RegistryKey)) SavePage(RegistryKey, GetType().Name + "Page", idx.ToString());
        }

        private void UpdateHeader()
        {
            if (_page < 0 || _page >= Pages.Count || _pageTitle == null) return;
            var p = Pages[_page];
            _pageTitle.Text = T(p.Title, p.TitleEn);
            _pageSubtitle.Text = T(p.Subtitle, p.SubtitleEn);
            _pageSubtitle.Visibility = string.IsNullOrEmpty(_pageSubtitle.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateMaxState()
        {
            // WindowStyle=None + WindowChrome: khi phóng to, khung tràn ra ngoài màn hình ~7px
            bool max = WindowState == WindowState.Maximized;
            if (_root != null) _root.Margin = max ? new Thickness(7) : new Thickness(0);
            if (_max != null) _max.Content = max ? "" : "";
        }

        /// <summary>Dòng trạng thái hai ngôn ngữ (đổi ngôn ngữ thì hiện lại đúng tiếng); warn: chấm cam thay vì xanh.</summary>
        public void SetStatus(string vi, string en, bool warn = false)
        {
            _statusVi = vi ?? ""; _statusEn = en ?? _statusVi;
            if (_status != null) _status.Text = T(_statusVi, _statusEn);
            if (_statusDot != null) _statusDot.Fill = new SolidColorBrush(warn ? Color.FromRgb(0xD1, 0x86, 0x16) : Color.FromRgb(0x2E, 0xA0, 0x43));
        }

        #endregion

        #region Ngôn ngữ

        /// <summary>Chữ theo ngôn ngữ đang chọn (en trống: dùng vi).</summary>
        public string T(string vi, string en) => _vie || string.IsNullOrEmpty(en) ? vi ?? "" : en;

        /// <summary>Ghi nhớ lại chữ tiếng Việt gốc (gọi sau khi thêm điều khiển có Loc.En bằng code).</summary>
        public void CollectAll()
        {
            Collect(this);
            foreach (var p in Pages) Collect(p);
            if (CommandBar is DependencyObject cb) Collect(cb);
        }

        private void Collect(DependencyObject root)
        {
            Remember(root);
            foreach (var child in LogicalTreeHelper.GetChildren(root))
                if (child is DependencyObject d) Collect(d);
        }

        private void Remember(DependencyObject d)
        {
            if (Loc.GetEn(d) == null || _viText.ContainsKey(d)) return;
            if (d is TextBlock tb) _viText[d] = tb.Text;
            else if (d is HeaderedContentControl hc && hc.Header is string h) _viText[d] = h;
            else if (d is ContentControl cc && cc.Content is string s) _viText[d] = s;
        }

        private void ApplyLanguage()
        {
            foreach (var kv in _viText)
            {
                var text = _vie ? kv.Value : Loc.GetEn(kv.Key);
                if (kv.Key is TextBlock tb) tb.Text = text;
                else if (kv.Key is HeaderedContentControl hc) hc.Header = text;
                else if (kv.Key is ContentControl cc) cc.Content = text;
            }
            Title = T(AppTitle, AppTitleEn);
            if (_appTitle != null) _appTitle.Text = Title;
            if (_badge != null) _badge.Text = Badge;
            if (_badgeLabel != null) _badgeLabel.Text = T(BadgeLabel, BadgeLabelEn);
            if (_langLabel != null) _langLabel.Text = _vie ? "Tiếng Việt" : "English";
            for (int i = 0; i < Pages.Count; i++)
            {
                var p = Pages[i];
                if (p.Nav?.Content is StackPanel sp && sp.Children.Count > 1 && sp.Children[1] is TextBlock lb)
                    lb.Text = T(string.IsNullOrEmpty(p.NavLabel) ? p.Title : p.NavLabel, string.IsNullOrEmpty(p.NavLabel) ? p.TitleEn : p.NavLabelEn);
            }
            ApplyThemeLabels();
            UpdateHeader();
            if (_status != null && _statusVi.Length > 0) _status.Text = T(_statusVi, _statusEn);
        }

        /// <summary>Đổi ngôn ngữ (lưu bằng <see cref="SaveVietnamese"/>).</summary>
        public void SetLanguage(bool vie)
        {
            if (vie == _vie) return;
            _vie = vie;
            SaveVietnamese(vie);
            ApplyLanguage();
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region Giao diện Sáng / Tối

        public void SetTheme(bool dark)
        {
            if (dark == _dark) return;
            _dark = dark;
            SaveDark(dark);
            ShellTheme.Apply(Resources, dark);
            ApplyThemeLabels();
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Sau khi đổi Sáng / Tối (cửa sổ con vẽ lại hình dùng màu Sh.* lấy bằng code).</summary>
        public event EventHandler ThemeChanged;

        private void ApplyThemeLabels()
        {
            if (_themeLabel != null) _themeLabel.Text = _dark ? T("Tối", "Dark") : T("Sáng", "Light");
            if (_themeGlyph != null) _themeGlyph.Text = _dark ? "" : "";
        }

        #endregion
    }
}
