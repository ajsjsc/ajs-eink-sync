using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AjsEinkSync.Tray;

/// <summary>
/// <c>ajs-eink-sync-tray --snapshot DIR</c>: lấy số liệu, mở cửa sổ ngoài vùng màn hình, chụp từng trang ra
/// DIR\page-N.png và biểu tượng khay ra DIR\tray-icon.png. Không gửi lên màn, không cần thao tác chuột / phím.
/// </summary>
internal static class Snapshot
{
    public static async Task RunAsync(TrayController tray, string dir)
    {
        Directory.CreateDirectory(dir);
        await tray.RefreshAsync();

        var w = new MainWindow(tray)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -20000,
            Top = 0,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        w.Show();
        await Task.Delay(1500); // chờ logo AJS chạy xong hiệu ứng mở
        await Idle(w);
        w.OnEngineChanged();

        for (int i = 0; i < w.Pages.Count; i++)
        {
            w.ShowPage(i);
            await Idle(w);
            Save(w, Path.Combine(dir, $"page-{i + 1}.png"));
        }
        w.ShowPage(0);

        using (var bmp = tray.RenderIconPreview(128))
            bmp.Save(Path.Combine(dir, "tray-icon.png"), System.Drawing.Imaging.ImageFormat.Png);
        w.Close();
        Log.Write("Đã chụp giao diện vào " + dir);
    }

    private static async Task Idle(Window w)
    {
        w.UpdateLayout();
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(150);
        await w.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Save(Window w, string path)
    {
        var root = (FrameworkElement)VisualTreeHelper.GetChild(w, 0);
        var dpi = VisualTreeHelper.GetDpi(w);
        var rtb = new RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
