using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Text;
using AjsEinkSync.Usage;

namespace AjsEinkSync.Eink;

/// <summary>Màu một điểm ảnh trên màn e-ink 3 màu.</summary>
public enum EinkColor : byte
{
    White = 0,
    Black = 1,
    Red = 2
}

/// <summary>Ảnh đã vẽ: bitmap (xem trước) và màu từng điểm (gửi lên màn).</summary>
public sealed class EinkFrame : IDisposable
{
    public required Bitmap Bitmap { get; init; }
    public required EinkColor[,] Pixels { get; init; }
    /// <summary>Tóm tắt số liệu (không gồm giờ vẽ) để biết nội dung có đổi không.</summary>
    public required string Signature { get; init; }
    public int Width => Pixels.GetLength(0);
    public int Height => Pixels.GetLength(1);
    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Vẽ bảng "AI USAGE" 3 cột (Claude | Antigravity | Grok) cho màn 250×128 đen/trắng/đỏ: tên, số % lớn (cửa sổ 5 giờ,
/// không có thì cửa sổ đầu tiên), thanh 5h / 7d (Grok: tuần), dòng "R: giờ làm mới". Vượt ngưỡng thì tô đỏ.
/// Chỉ dùng 3 màu thuần, tắt khử răng cưa.
/// </summary>
public static class EinkRenderer
{
    public const int Width = 250;
    public const int Height = 128;

    private sealed record Bar(string Label, double Percent, DateTime? ResetsAtUtc);
    private sealed record Column(string Name, IReadOnlyList<Bar> Bars, IReadOnlyList<string> Lines, bool Missing);

    public static EinkFrame Render(IReadOnlyList<UsageSnapshot> snapshots, int warnPercent, string footer, DateTime nowLocal)
    {
        var columns = UsageCollector.Order.Select(k => BuildColumn(k, snapshots.FirstOrDefault(s => s.Key == k), nowLocal)).ToList();

        var bmp = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
            g.Clear(Color.White);
            Draw(g, columns, warnPercent, Ascii(string.IsNullOrWhiteSpace(footer) ? new SyncOptions().Footer : footer.Trim()), nowLocal);
        }

        var pixels = new EinkColor[Width, Height];
        for (int x = 0; x < Width; x++)
        {
            for (int y = 0; y < Height; y++)
            {
                var c = bmp.GetPixel(x, y);
                pixels[x, y] = c.R > 160 && c.G < 100 && c.B < 100 ? EinkColor.Red
                    : (c.R + c.G + c.B) / 3 >= 128 ? EinkColor.White
                    : EinkColor.Black;
            }
        }

        string signature = string.Join("|", columns.Select(c =>
            c.Name + ":" + string.Join(",", c.Bars.Select(b => $"{b.Label}{UsageUtil.Pct(b.Percent)}")) + ":" + string.Join(",", c.Lines)));
        return new EinkFrame { Bitmap = bmp, Pixels = pixels, Signature = signature };
    }

    private static Column BuildColumn(string key, UsageSnapshot? s, DateTime nowLocal)
    {
        string name = key switch
        {
            "claude" => "CLAUDE",
            "antigravity" => "ANTIGRAV",
            "grok" => "GROK",
            _ => key.ToUpperInvariant()
        };
        if (s == null || s.Windows.Count == 0)
            return new Column(name, [], [s == null ? "tat" : "chua co so"], Missing: true);

        IEnumerable<UsageWindow> windows = s.Windows;
        if (windows.Any(w => w.Group != null))
        {
            // Antigravity có nhiều nhóm model: lấy nhóm đang dùng nhiều nhất
            string? group = windows.GroupBy(w => w.Group).OrderByDescending(gr => gr.Max(w => w.UsedPercent)).First().Key;
            windows = windows.Where(w => w.Group == group).ToList();
        }

        var five = windows.FirstOrDefault(w => w.Kind == WindowKind.FiveHour);
        var week = windows.FirstOrDefault(w => w.Kind == WindowKind.Week);

        var bars = new List<Bar>();
        if (five != null) bars.Add(new Bar("5h", five.UsedPercent, five.ResetsAtUtc));
        if (week != null) bars.Add(new Bar(key == "grok" ? "tuan" : "7d", week.UsedPercent, week.ResetsAtUtc));
        if (bars.Count == 0)
        {
            var p = windows.OrderByDescending(w => w.UsedPercent).First();
            string label = Ascii(p.Label);
            bars.Add(new Bar(label.Length > 4 ? label[..4] : label, p.UsedPercent, p.ResetsAtUtc));
        }

        var lines = new List<string>
        {
            bars.Count >= 2
                ? $"R: {ResetText(bars[0].ResetsAtUtc, true, nowLocal)} | {ResetText(bars[1].ResetsAtUtc, false, nowLocal)}"
                : $"R: {ResetText(bars[0].ResetsAtUtc, false, nowLocal)}"
        };
        if (!string.IsNullOrWhiteSpace(s.Plan)) lines.Add(Ascii(s.Plan!));
        if (s.Error != null) lines.Add("loi lay so");
        return new Column(name, bars, lines, Missing: false);
    }

    private static void Draw(Graphics g, IReadOnlyList<Column> columns, int warn, string footer, DateTime nowLocal)
    {
        var black = Brushes.Black;
        var white = Brushes.White;
        using var red = new SolidBrush(Color.FromArgb(255, 0, 0));
        using var pen = new Pen(Color.Black, 1);
        using var fHead = new Font("Arial", 11, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fBig = new Font("Arial", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var fSm = new Font("Arial", 10, FontStyle.Bold, GraphicsUnit.Pixel);
        using var center = new StringFormat { Alignment = StringAlignment.Center };
        using var right = new StringFormat { Alignment = StringAlignment.Far };

        // Thanh tiêu đề
        g.FillRectangle(black, 0, 0, Width, 15);
        g.DrawString("AI USAGE", fHead, white, 3, 1);
        g.DrawString(nowLocal.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture), fHead, white, new RectangleF(0, 1, Width - 3, 14), right);

        int cw = Width / 3; // 83
        for (int i = 0; i < columns.Count; i++)
        {
            var c = columns[i];
            int x0 = i * cw;
            int colW = i == columns.Count - 1 ? Width - x0 : cw;
            RectangleF Rect(float y, float h) => new(x0, y, colW, h);

            if (c.Bars.Any(b => b.Percent >= warn))
            {
                g.FillRectangle(red, x0 + 1, 17, colW - 2, 14);
                g.DrawString(c.Name, fHead, white, Rect(17, 14), center);
            }
            else
            {
                g.DrawString(c.Name, fHead, black, Rect(17, 14), center);
            }

            if (c.Missing)
            {
                g.DrawString("--", fBig, black, Rect(32, 26), center);
            }
            else
            {
                double main = c.Bars[0].Percent;
                g.DrawString($"{UsageUtil.Pct(main)}%", fBig, main >= warn ? red : black, Rect(32, 26), center);
            }

            int y = 60;
            foreach (var b in c.Bars)
            {
                Brush bb = b.Percent >= warn ? red : black;
                g.DrawString(b.Label, fSm, black, x0 + 3, y - 1);
                int labelW = b.Label.Length > 2 ? 26 : 20;
                int bx = x0 + labelW, bw = colW - labelW - 29, bh = 8;
                g.DrawRectangle(pen, bx, y + 1, bw, bh);
                int fill = (int)Math.Round((bw - 1) * Math.Clamp(b.Percent, 0, 100) / 100);
                if (fill > 0) g.FillRectangle(bb, bx + 1, y + 2, fill, bh - 1);
                g.DrawString($"{UsageUtil.Pct(b.Percent)}%", fSm, bb, new RectangleF(x0 + colW - 28, y - 1, 27, 12), right);
                y += 13;
            }

            int ly = 87;
            foreach (string l in c.Lines.Take(2))
            {
                g.DrawString(l, fSm, black, Rect(ly, 12), center);
                ly += 11;
            }

            if (i < columns.Count - 1) g.DrawLine(pen, x0 + colW - 1, 16, x0 + colW - 1, 108);
        }

        g.DrawLine(pen, 0, 109, Width, 109);
        g.DrawString(footer, fSm, black, new RectangleF(0, 112, Width, 13), center);
    }

    /// <summary>Giờ làm mới: gần (&lt; 20 giờ) hoặc ưu tiên giờ -> "16:00"; xa hơn -> thứ "T5"/"CN"; không rõ -> "--".</summary>
    private static string ResetText(DateTime? resetsAtUtc, bool preferTime, DateTime nowLocal)
    {
        if (resetsAtUtc is not { } r) return "--";
        var local = r.ToLocalTime();
        if (preferTime || local - nowLocal < TimeSpan.FromHours(20)) return local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return local.DayOfWeek == DayOfWeek.Sunday ? "CN" : $"T{(int)local.DayOfWeek + 1}";
    }

    /// <summary>Bỏ dấu tiếng Việt: phông 10–11 px trên e-ink hiện chữ có dấu không rõ.</summary>
    public static string Ascii(string s)
    {
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (char ch in norm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch { 'đ' => 'd', 'Đ' => 'D', _ => ch });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
