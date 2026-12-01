using System.Windows;

namespace AJS.Wpf.Shell
{
    /// <summary>
    /// Từ điển giao diện dùng chung (ShellControls.xaml). Tạo bằng <c>new ShellControls()</c> rồi gộp vào Resources:
    /// không phụ thuộc URI pack nên dùng được dù tệp được liên kết vào assembly nào (plugin net48 hay app net10).
    /// </summary>
    public partial class ShellControls : ResourceDictionary
    {
        public ShellControls()
        {
            InitializeComponent();
        }
    }
}
