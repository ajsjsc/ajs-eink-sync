using Microsoft.Win32;

namespace AjsEinkSync.Tray;

/// <summary>Tự chạy cùng Windows: giá trị "AjsEinkSync" trong HKCU\...\Run, chạy ẩn xuống khay (--hidden).</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AjsEinkSync";

    private static string Command => $"\"{Environment.ProcessPath}\" --hidden";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string s && s.Length > 0;
        }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, Command);
        else k.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Đã bật nhưng exe đổi chỗ (vd cài bản mới vào thư mục khác) thì ghi lại đường dẫn.</summary>
    public static void RefreshPath()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(ValueName) is string s && s.Length > 0 && s != Command) k.SetValue(ValueName, Command);
        }
        catch
        {
        }
    }
}
