# YouTheme (GlassDesk)

Bộ widget màn hình nền và thanh Dock phong cách **Glassmorphism** viết bằng **C# (.NET 8, WPF + Win32/DWM/WinRT)** dành cho Windows 10/11.

## Tính năng chính

- **Dynamic Island / Floating Lyrics**:
  - Tự động nhận diện bài nhạc đang phát qua Windows GSMTC (Spotify, trình duyệt Edge/Chrome, ứng dụng media...) và đồng bộ lời bài hát theo thời gian thực qua `LRCLIB`.
  - 3 kiểu hiển thị: **Chữ nổi nhiều dòng**, **Karaoke chạy màu từng từ**, và **Thanh Pill gọn cố định (`CompactPill`)**.
  - 6 hiệu ứng chuyển lời (`Fade`, `SlideUp`, `ScalePop`, `Typewriter`, `GlowBlur`, `Instant`), tùy chỉnh màu câu đang hát và màu lời thường trực tiếp.
  - Tích hợp nút **Bài trước / Phát-Tạm dừng / Bài tiếp**, nút **Khóa/Mở khóa vị trí**, và tự động căn lề trái/phải khi kéo sát mép màn hình.
- **Đồng hồ Desktop (Dương lịch & Âm lịch)**:
  - Hiển thị ngày Dương lịch và **Âm lịch Việt Nam** (kèm năm Can Chi, tháng nhuận).
  - 4 kiểu giao diện đồng hồ (`ModernStacked`, `MinimalInline`, `EditorialSplit`, `GlassCard`), tùy chỉnh font chữ riêng và định dạng 12h/24h.
- **Media Card**: Thẻ điều khiển nhạc với ảnh bìa album, thanh tiến độ tua được, nút chuyển bài và nền kính trong suốt.
- **System Monitor & Audio Visualizer**: Theo dõi % CPU, xung nhịp, RAM, pin, lưu lượng mạng và dải phổ âm thanh WASAPI loopback FFT theo thời gian thực.
- **File & App Hub (`Alt + Space`)**: Cửa sổ tìm kiếm & mở nhanh tệp/thư mục ngoài Desktop và danh sách thư mục ghim, tự đóng khi click ra ngoài (`ClickOutside`).
- **Floating Glass Dock & Start Menu**:
  - Đồng bộ app đã ghim và app đang chạy trên Taskbar Windows 11, hỗ trợ xem trước cửa sổ trực tiếp (`DwmRegisterThumbnail`) khi rê chuột.
  - Tích hợp Start Menu kính mờ, đồng hồ Dock (kèm Âm lịch), điều chỉnh/tắt âm lượng hệ thống và tùy chọn ẩn hoặc tự động ẩn Taskbar gốc của Windows (tự động khôi phục khi tắt app).
- **Quản lý giao diện & Chống đè thẻ**:
  - Bật/tắt **Hiển thị**, **Ghim** (`AlwaysOnTop`), **Khóa** vị trí cho từng component; hỗ trợ lưu nhiều mẫu cấu hình (`LayoutPreset`) và khôi phục **Về mặc định**.
  - Tự động đẩy các thẻ Desktop tránh đè lên nhau khi kéo hoặc kéo giãn kích thước (ngoại trừ `Dynamic Island` đặt tự do).

## Hướng dẫn cài đặt & sử dụng

### Cho người dùng cuối (từ bản đóng gói)
1. Chạy script đóng gói (hoặc giải nén file `GlassDesk-Portable-win-x64.zip`).
2. Bấm đúp **`Setup-GlassDesk.bat`** để cài vào `%LocalAppData%\GlassDesk` và tạo shortcut ngoài Desktop / Start Menu (hoặc chạy thẳng **`GlassDesk.App.exe`**).
3. Để gỡ cài đặt và khôi phục Taskbar gốc: chạy **`Uninstall-GlassDesk.bat`**.

### Phím tắt & thao tác nhanh
| Thao tác / Phím tắt | Chức năng |
| --- | --- |
| `Alt + Space` | Bật / ẩn `File & App Hub` |
| `Ctrl + Alt + Shift + T` | Khôi phục khẩn cấp Taskbar Windows |
| Nút bánh răng trên Dock / Icon khay hệ thống | Mở `Cài đặt GlassDesk` |
| Chuột phải vào từng widget | Ẩn widget, Ghim trên mọi giao diện, Khóa/Mở khóa hoặc mở Cài đặt |
| `Chỉnh sửa giao diện` (trong Cài đặt) | Đổi font chung, font & kiểu đồng hồ, kiểu kính (`ClearBlur` / `CrystalGlass` / `Acrylic`), độ mờ, cỡ Dock và lưu mẫu mới |

## Cấu trúc mã nguồn

```text
├── GlassDesk.sln
├── setup/                        # Script setup môi trường, đóng gói ZIP/Inno Setup, cài/gỡ
├── src/
│   ├── GlassDesk.Core/           # Models, SettingsService, LrcParser, FFT, Âm lịch, chống đè thẻ
│   ├── GlassDesk.Native/         # Win32/DWM Acrylic, Z-order, Taskbar, Shell Icon, DWM Thumbnail
│   ├── GlassDesk.Services/       # GSMTC Media, LRCLIB Lyrics, System Monitor, Audio WASAPI, FileSystem
│   └── GlassDesk.App/            # Giao diện WPF, View/Widget windows, Behavior & Tray host
└── tests/
    └── GlassDesk.Tests/          # Unit tests (xUnit)
```

## Build & đóng gói từ mã nguồn

Yêu cầu **Windows 10/11 (x64)** và **.NET 8 SDK**.

```powershell
# 1. Kiểm tra / cài đặt môi trường dev (.NET 8 SDK, restore & test)
powershell -ExecutionPolicy Bypass -File .\setup\setup-dev-env.ps1

# 2. Build & chạy unit test
dotnet build .\GlassDesk.sln -c Release
dotnet test .\tests\GlassDesk.Tests\GlassDesk.Tests.csproj -c Release

# 3. Đóng gói ra thư mục & file ZIP trong dist/
powershell -ExecutionPolicy Bypass -File .\setup\package.ps1
```
