# ajs-eink-sync

Ứng dụng Windows đồng bộ **số liệu sử dụng AI** (Claude, Antigravity, Grok) lên **màn e-ink Bluetooth LE** dùng chip
nRF52 (firmware EPD-nRF5). Chạy độc lập, không cần tài khoản hay máy chủ nào khác: số liệu lấy từ các CLI đã đăng nhập
sẵn trên máy, ảnh được vẽ và gửi thẳng qua Bluetooth.

> 📖 **Hướng dẫn sử dụng cho người dùng** (tải, cài, kết nối màn, có ảnh minh hoạ):
> [autolisp.vn/w/ajs-eink-sync-huong-dan-su-dung](https://autolisp.vn/w/ajs-eink-sync-huong-dan-su-dung)
>
> ⬇️ Tải bản cài: [Releases](https://github.com/ajsjsc/ajs-eink-sync/releases/latest) · 🛒 Mua màn e-ink: [s.shopee.vn/3g5fm4XkM4](https://s.shopee.vn/3g5fm4XkM4)

🎬 **Video giới thiệu (57 giây)** — bấm ảnh để xem trên YouTube:

[![AJS E-ink Sync — xem mức dùng Claude, Antigravity, Grok trên màn e-ink](https://img.youtube.com/vi/81ZNubkP4a8/hqdefault.jpg)](https://youtube.com/shorts/81ZNubkP4a8)

Có hai bản dùng chung một lõi:

| Bản | Tệp chạy | Dùng khi |
|---|---|---|
| Khay hệ thống (có giao diện) | `ajs-eink-sync-tray.exe` | Dùng hằng ngày: chạy nền, biểu tượng khay hiện số %, cửa sổ xem và cài đặt |
| Dòng lệnh | `ajs-eink-sync.exe` | Script, Task Scheduler, kiểm tra nhanh |

Bố cục màn 250×128:

- Tiêu đề `AI USAGE` kèm ngày giờ cập nhật.
- 3 cột CLAUDE | ANTIGRAV | GROK; số % lớn theo cửa sổ 5 giờ.
- Thanh 5h và 7d (Grok: theo tuần), dòng `R:` là giờ / thứ hạn mức làm mới.
- Từ ngưỡng cảnh báo (mặc định 80%) thì tên cột, số % và thanh chuyển màu đỏ.
- Chân trang cấu hình được (mặc định `AutoLISP JUST SIMPLE - autolisp.vn`).

## Phần cứng hỗ trợ

| Thành phần | Giá trị |
|---|---|
| Màn | 2.13" 250×128, đen / trắng / đỏ |
| Chip | nRF52 (firmware EPD-nRF5 hoặc bản fork, tên quảng bá `NRF_EPD_xxxx`) |
| Cấu hình màn | model 2, panel `0x21` (ứng dụng tự đọc và từ chối màn khác) |
| Định dạng gói ảnh | kiểu cũ, không nén RLE |
| Máy tính | Windows 10 2004 (19041) trở lên, có Bluetooth LE |

Mua màn: [s.shopee.vn/3g5fm4XkM4](https://s.shopee.vn/3g5fm4XkM4) (mẫu đã thử với ứng dụng).

### Màn e-ink tương tự trên Shopee (tham khảo)

| Sản phẩm | Link |
|---|---|
| Bộ màn hình mực điện tử E-Ink 2.9" 3 màu (DIY) | [s.shopee.vn/5LDtrigm0m](https://s.shopee.vn/5LDtrigm0m) |
| Màn hình mực E-ink 2.13" mạch đã nạp firmware đồng hồ | [s.shopee.vn/5VXK41g8fp](https://s.shopee.vn/5VXK41g8fp) |
| Màn hình mực E-Ink 2.13" (DIY) | [s.shopee.vn/5fqkGKfVKs](https://s.shopee.vn/5fqkGKfVKs) |
| Màn hình Eink 2.13" firmware đồng hồ lịch âm dương | [s.shopee.vn/5qAASderzv](https://s.shopee.vn/5qAASderzv) |
| Màn hình mực E-ink 4.2" dùng app Eink Clock | [s.shopee.vn/60TaeweEey](https://s.shopee.vn/60TaeweEey) |

Các mẫu này có thể dùng chip / firmware khác: ứng dụng chỉ chạy với màn đúng thông số ở bảng trên (nRF52, EPD-nRF5,
2.13" ba màu) — hỏi người bán trước khi mua. Link Shopee là link tiếp thị liên kết (giá không đổi, AJS nhận hoa hồng nhỏ).

## Yêu cầu

- [.NET SDK 10](https://dotnet.microsoft.com/download) (để build) hoặc .NET 10 Runtime (để chạy bản đã build).
- Nguồn số liệu (thiếu nguồn nào thì cột đó hiện `--`, các cột khác vẫn chạy):
  - **Claude**: [Claude Code CLI](https://docs.claude.com/en/docs/claude-code) đã đăng nhập gói Pro/Max — ứng dụng gọi
    `claude -p /usage` (lệnh cục bộ, không tốn token). Có thể thêm statusLine (xem dưới) để số liệu cập nhật ngay khi
    đang dùng Claude Code.
  - **Antigravity**: CLI `agy` đã đăng nhập — gọi `agy -p /usage --output-format json`.
  - **Grok**: Grok CLI (`grok`) đã đăng nhập — gọi `grok agent stdio` với method `_x.ai/billing`.

Đường dẫn CLI tự dò theo `PATH`; có thể chỉ định bằng biến môi trường `AJS_CLAUDE`, `AJS_AGY`, `AJS_GROK`.

## Build

```powershell
git clone https://github.com/ajsjsc/ajs-eink-sync.git
cd ajs-eink-sync
dotnet build -c Release
```

Bản chạy một file:

```powershell
dotnet publish src/AjsEinkSync.Tray -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
dotnet publish src/AjsEinkSync -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Cấu trúc:

| Thư mục | Nội dung |
|---|---|
| `src/AjsEinkSync.Core` | Lõi: lấy số liệu (`Usage/`), vẽ ảnh và gửi BLE (`Eink/`), vòng đồng bộ `SyncEngine`, cấu hình `SyncOptions` |
| `src/AjsEinkSync` | Bản dòng lệnh |
| `src/AjsEinkSync.Tray` | Bản khay: `TrayController` (biểu tượng, menu, vòng nền), `MainWindow` (cửa sổ), logo AJS chuyển động |
| `src/AJS.Wpf.Shell` | Bản chép khung cửa sổ WPF dùng chung của AJS (xem README trong thư mục) |

## Bản khay hệ thống

Chạy `ajs-eink-sync-tray.exe`. Ứng dụng chỉ chạy một phiên; mở lần nữa thì hiện lại cửa sổ.

- **Biểu tượng khay**: số % cao nhất (cửa sổ 5 giờ) của 3 dịch vụ; ô chuyển đỏ khi vượt ngưỡng cảnh báo và hiện thông báo
  một lần. Rê chuột để xem tóm tắt. Bấm chuột trái mở cửa sổ.
- **Menu chuột phải**: Mở cửa sổ · Lấy số liệu · Gửi lên màn ngay · Tự đồng bộ khi số liệu đổi · Thoát.
- **Cửa sổ** (khung AJS.Wpf.Shell, Sáng / Tối, Tiếng Việt / English):
  - *Tổng quan*: ảnh đang/sẽ hiện trên màn (phóng 2 lần) và hạn mức chi tiết từng dịch vụ;
  - *Màn e-ink*: địa chỉ Bluetooth, tiền tố tên, quét tìm màn;
  - *Cài đặt*: tự gửi khi số liệu đổi, chạy cùng Windows, chu kỳ, khoảng cách tối thiểu, ngưỡng cảnh báo, chân trang,
    bật / tắt từng nguồn số liệu;
  - *Nhật ký*: các lần lấy số liệu và gửi màn trong phiên.
- Đóng cửa sổ thì ứng dụng vẫn chạy ở khay; thoát bằng menu chuột phải.
- **Chạy cùng Windows**: bật trong trang Cài đặt (ghi `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, chạy ẩn với
  `--hidden`).
- `ajs-eink-sync-tray.exe --snapshot <thư mục>`: chụp từng trang cửa sổ và biểu tượng khay ra PNG (không hiện khay,
  không gửi màn) — dùng để xem trước giao diện.

Bản khay và lệnh `run` dùng chung khoá Bluetooth: nếu cả hai cùng chạy thì bên đến sau bỏ lượt, không gửi chồng.

## Bản dòng lệnh

```powershell
# Vẽ ảnh xem trước (không gửi) ra %APPDATA%\ajs-eink-sync\preview.png
ajs-eink-sync preview
ajs-eink-sync preview --out D:\tmp\eink.png

# Quét tìm màn (màn phải đang phát Bluetooth và không nối với thiết bị khác)
ajs-eink-sync scan --save

# Gửi lên màn một lần
ajs-eink-sync send

# Chạy lặp: lấy số liệu mỗi 5 phút, chỉ gửi khi số liệu đổi, tối thiểu 10 phút một lần
ajs-eink-sync run
```

Lần gửi đầu nếu chưa có địa chỉ màn, ứng dụng tự quét tên `NRF_EPD…` và lưu địa chỉ vào file cấu hình trên máy.
Không chạy đồng thời hai ứng dụng cùng gửi lên một màn (vd tắt tùy chọn e-ink của ứng dụng khác khi dùng `run`).

Muốn chạy nền khi đăng nhập Windows thì nên dùng bản khay (bật "Chạy cùng Windows"). Với bản dòng lệnh: tạo shortcut tới
`ajs-eink-sync.exe run` trong `shell:startup`, hoặc dùng Task Scheduler.

## Cấu hình

File `%APPDATA%\ajs-eink-sync\settings.json` (tự tạo lần chạy đầu; thiếu trường nào thì dùng mặc định):

| Trường | Mặc định | Ý nghĩa |
|---|---|---|
| `DeviceAddress` | `null` | Địa chỉ Bluetooth của màn (12 ký tự hex); trống thì tự quét |
| `DeviceNamePrefix` | `NRF_EPD` | Tiền tố tên quảng bá khi quét |
| `ScanSeconds` | `10` | Thời gian quét |
| `WarnPercent` | `80` | Ngưỡng tô đỏ |
| `Footer` | `AutoLISP JUST SIMPLE - autolisp.vn` | Chân trang |
| `PollMinutes` | `5` | Chu kỳ lấy số liệu của `run` |
| `MinSendMinutes` | `10` | Khoảng cách tối thiểu giữa 2 lần gửi (không dưới 10) |
| `EnableClaude` / `EnableAntigravity` / `EnableGrok` | `true` | Bật / tắt từng nguồn |
| `UseClaudeCli` | `true` | Gọi `claude -p /usage` |
| `ClaudeUsageFiles` | `[]` | File `rate_limits` của statusLine; trống = `%APPDATA%\ajs-eink-sync\claude_usage.json` và `%APPDATA%\AJSClipboard\claude_usage.json` |
| `AutoSync` | `true` | Bản khay: tự gửi lên màn khi số liệu đổi |
| `Ui` | `{}` | Bản khay: Sáng / Tối, ngôn ngữ, trang đang mở (do cửa sổ tự ghi) |

Nhật ký: `%APPDATA%\ajs-eink-sync\eink-sync.log`.

### statusLine của Claude Code (tùy chọn)

Chép `scripts/claude-statusline.ps1` vào một thư mục cố định rồi thêm vào `~/.claude/settings.json`:

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell -NoProfile -ExecutionPolicy Bypass -File \"C:/duong/dan/claude-statusline.ps1\""
  }
}
```

Mỗi khi một phiên Claude Code trả lời, script ghi `rate_limits` ra `%APPDATA%\ajs-eink-sync\claude_usage.json`;
ứng dụng lấy số mới hơn giữa file này và `claude -p /usage`.

## Giao thức BLE (tóm tắt)

- Service `62750001-d828-918d-fb46-b6c11c675aec`, characteristic `62750002-d828-918d-fb46-b6c11c675aec`
  (ghi có phản hồi + notify). Sau khi bật notify, màn gửi gói cấu hình: byte 7 = model, byte 13 = panel.
- Trình tự một lần cập nhật:
  1. `20 <unix time 4 byte big-endian> <múi giờ> 00` — SET_TIME, mode 0;
  2. `01` — INIT;
  3. `30 0F <dữ liệu>` cho gói đầu lớp đen, `30 FF <dữ liệu>` cho các gói tiếp theo (bit 1 = không phải đen);
  4. `30 00 <dữ liệu>` cho gói đầu lớp đỏ, `30 F0 <dữ liệu>` cho các gói tiếp theo (đảo bit: 0 = đỏ);
  5. `05` — REFRESH (màn 3 màu mất khoảng 30 giây).
- Ảnh quét theo cột: x từ phải sang trái, trong mỗi cột y từ trên xuống, bit cao trước; mỗi lớp 250×128/8 = 4000 byte.
- Mỗi gói ≤ 128 byte (kể cả 2 byte đầu), đồng thời vừa MTU hiện tại.
- Rớt kết nối giữa chừng: kết nối lại và gửi lại từ đầu, tối đa 3 lần.

Giao thức được tìm hiểu từ dự án [tsl0922/EPD-nRF5](https://github.com/tsl0922/EPD-nRF5) (GPL-3.0). Mã nguồn
trong repo này tự viết lại hoàn toàn, không chép mã của dự án gốc.

## Giấy phép

Mã nguồn: [MIT](LICENSE) © AJS JSC (AutoLISP JUST SIMPLE) — [autolisp.vn](https://autolisp.vn)

Logo AJS (`src/AjsEinkSync.Tray/Assets/logo-*.svg`) là nhận diện thương hiệu của AJS JSC, không thuộc phạm vi giấy phép MIT:
bản fork / phân phối lại cần thay bằng logo của mình.
