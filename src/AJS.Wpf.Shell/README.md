# AJS.Wpf.Shell (bản chép)

Khung cửa sổ WPF dùng chung của AJS: thanh tiêu đề riêng, thanh bên chọn trang, đầu trang, thanh lệnh có dòng trạng thái,
giao diện Sáng / Tối, Tiếng Việt / English.

Thư mục này là **bản chép** từ `03.AutoDesk Store/_Shared/AJS.Wpf.Shell` của repo AJS (commit `14132c2c`), gồm
`ShellWindow.cs`, `ShellControls.xaml`, `ShellControls.xaml.cs`, giữ nguyên nội dung. Không chép phần `Desktop/` (mở ajsCAD).
Bản chép chỉ build cho .NET 10 (`net10.0-windows`).

Đừng sửa trực tiếp ở đây. Cần thay đổi thì sửa ở bản gốc rồi chép lại, ghi commit mới vào dòng trên.

Cách dùng trong ajs-eink-sync: `src/AjsEinkSync.Tray/MainWindow.cs` (dựng trang bằng code, lưu cài đặt giao diện vào
`settings.json` qua `ShellSettings.Use`).
