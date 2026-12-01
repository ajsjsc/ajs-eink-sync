using System.IO;
using System.Windows;
using AJS.Wpf.Shell;

namespace AjsEinkSync.Tray;

/// <summary>
/// Bản khay: một phiên duy nhất. Mở lần hai thì báo phiên đang chạy hiện cửa sổ rồi thoát.
/// <c>--hidden</c>: chỉ hiện biểu tượng khay (dùng khi tự chạy cùng Windows).
/// </summary>
public static class Program
{
    private const string MutexName = @"Local\AjsEinkSync.Tray";
    private const string ShowEventName = @"Local\AjsEinkSync.Tray.Show";

    [STAThread]
    public static int Main(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
            }
            catch
            {
            }
            return 0;
        }

        var options = SyncOptions.Load();
        if (!File.Exists(SyncOptions.ConfigPath)) options.Save();
        // Sáng / Tối, ngôn ngữ, trang đang mở của AJS.Wpf.Shell lưu vào settings.json của ứng dụng
        ShellSettings.Use(
            (key, fallback) => options.Ui.TryGetValue(key, out var v) ? v : fallback,
            (key, value) =>
            {
                options.Ui[key] = value;
                options.Save();
            });

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        using var tray = new TrayController(options, app);
        ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => app.Dispatcher.BeginInvoke(tray.ShowWindow), null, Timeout.Infinite, false);

        int snap = Array.FindIndex(args, a => a.Equals("--snapshot", StringComparison.OrdinalIgnoreCase));
        if (snap >= 0)
        {
            // Chụp từng trang cửa sổ ra PNG ngoài màn hình (để duyệt giao diện / README); không hiện khay, không gửi màn
            string dir = Path.GetFullPath(snap + 1 < args.Length ? args[snap + 1] : ".");
            app.Startup += async (_, _) =>
            {
                try { await Snapshot.RunAsync(tray, dir); }
                catch (Exception ex) { Log.Write("Lỗi chụp: " + ex); }
                app.Shutdown();
            };
            return app.Run();
        }

        app.Startup += (_, _) =>
        {
            tray.Start();
            if (!args.Any(a => a.Equals("--hidden", StringComparison.OrdinalIgnoreCase))) tray.ShowWindow();
        };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Write("Lỗi giao diện: " + e.Exception.GetBaseException().Message);
            e.Handled = true;
        };
        return app.Run();
    }
}
