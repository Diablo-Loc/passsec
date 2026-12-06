# PassSec

**PassSec** là công cụ mã hóa thư mục di động (**1 file `.exe` duy nhất ~166 KB**, không cần cài đặt, không cần quyền Administrator, không phụ thuộc thư viện ngoài) dành cho Windows 10/11 (x64).

Ứng dụng kết hợp nhân mật mã gốc của Windows (`bcrypt.dll` / CNG + AES-NI) với giao diện DirectX GPU WPF gốc, cho phép vừa **khóa/mở thư mục tài liệu (`KhoMatKhau` ↔ `KhoDuLieu.lock`)**, vừa **Xem Nhanh tài liệu `.docx` & `.txt` trực tiếp trên RAM** mà không ghi bất kỳ byte nào xuống ổ cứng.

---

## Tính năng chính

- **Mã hóa chuẩn `PSEC_V02` hai ngăn khóa (Dual-Slot Envelope Encryption)**:
  - **Slot 1 (Mật khẩu chính)** & **Slot 2 (Mã Cứu Hộ 160-bit Base32)** đều bọc chung khóa dữ liệu ngẫu nhiên 512-bit (`AES-256` + `HMAC-SHA256`).
  - Quên mật khẩu vẫn có thể khôi phục toàn bộ kho bằng Mã Cứu Hộ 32 ký tự và đặt lại mật khẩu mới.
  - Đổi mật khẩu hoặc cấp lại Mã Cứu Hộ không làm hỏng dữ liệu cũ.
- **Xem Nhanh trên RAM (Zero-Disk Streaming RAM Viewer)**:
  - Sử dụng `SeekableAesCbcReadStream` giải mã truy cập ngẫu nhiên từng block 16-byte thẳng từ luồng mã hóa -> chỉ tốn **~64 KB RAM cố định**, không bị giới hạn 2 GB `MemoryStream` ngay cả với kho nhiều GB.
  - Dựng trực tiếp tệp **Microsoft Word `.docx`** bằng DirectWrite: bảo toàn chính xác điểm dừng **`Tab`** (`w:defaultTabStop`, `<w:tabs>`), bảng biểu (`<w:tbl>`), màu chữ, tô sáng, chữ đậm/nghiêng, nội dung trong `<w:sdt>`/`<w:ins>` và ảnh nhúng; hỗ trợ chuyển **Trang trắng / Nền tối**, thu phóng `70%–180%`, phím tắt `Ctrl+F`.
  - Dựng tệp **`.txt`** mở rộng cột `Tab` cố định (`Tab: 8 / 4`, `Giữ cột / Tự xuống dòng`).
  - Tự động chặn đọc tràn với tệp nhị phân hoặc tệp lớn `> 16 MB`.
- **Bảo mật vận hành trên Windows**:
  - **Chống chụp màn hình**: Bật sẵn `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`.
  - **Clipboard an toàn**: Chặn lưu vào lịch sử `Win+V` & Cloud Clipboard (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory = 0`, `CanUploadToCloudClipboard = 0`) và tự xóa sạch sau 15 giây.
  - **Bàn phím ảo xáo trộn ngẫu nhiên** chống Keylogger và tự động tắt IME (Unikey) trên ô nhập mật khẩu.
  - **Chống mất dữ liệu**: Kiểm tra tệp đang mở trong Word/Office trước khi khóa, kiểm tra dung lượng ổ đĩa trống, ghi nguyên tử qua file tạm `.tmp` + xác minh đọc ngược HMAC trước khi thay thế file cũ, và khôi phục tự động nếu mất điện giữa chừng.
  - **Tự động khóa**: Tự khóa lại khi khóa máy (`Win+L`) hoặc không thao tác 15 phút; chặn Windows Search Indexer (`NotContentIndexed`) và dọn shortcut `Recent` sau khi khóa.

---

## Kiến trúc mật mã (`PSEC_V02`)

| Thành phần | Thuật toán / Cơ chế |
| :--- | :--- |
| Dẫn xuất khóa (KDF) | `PBKDF2-HMAC-SHA512` qua Windows CNG (`bcrypt.dll`), `250.000` vòng mặc định *(vượt chuẩn OWASP 210k; tự động bảo toàn số vòng cũ như `600.000` trên kho đã tạo)* |
| Phân tách khóa ngăn | `HKDF-Expand` với `HMAC-SHA256` tách riêng khóa mã hóa và khóa MAC theo nhãn miền (`Slot1Password` / `Slot2Recovery`) |
| Mã hóa dữ liệu | `AES-256-CBC` (PKCS#7) với khóa phiên 256-bit ngẫu nhiên mỗi lần khóa (`RNGCryptoServiceProvider`) |
| Chống giả mạo | **Encrypt-then-MAC** bằng `HMAC-SHA256` độc lập phủ toàn bộ phần header prefix + ciphertext |
| Mã Cứu Hộ | 160-bit entropy mã hóa Base32 bỏ ký tự dễ nhầm (`0`, `1`, `O`, `I`), chia 8 cụm 4 ký tự |
| Bảo vệ RAM | `VirtualLock` (`PinnedSecret`) + DPAPI (`ProtectedData`) cho khóa phiên, `Array.Clear` tất định |
| Đóng gói | ZIP64 64-bit (`NoCompression` cho định dạng đã nén sẵn như `.mp4`/`.zip`/`.jpg`/`.pdf`/`.docx`, `Fastest` cho văn bản) |

---

## Biên dịch từ mã nguồn

Không cần cài Visual Studio hay .NET SDK. Chỉ cần Windows 10/11 (có sẵn `.NET Framework 4.8` `csc.exe`):

```bat
src\build.bat
```

Lệnh sẽ biên dịch trực tiếp ra 1 file độc lập `PassSec.exe` (~166 KB) ở thư mục gốc.

### Chạy bộ tự kiểm thử (`--self-test`)

Kiểm thử tự động toàn bộ quy trình khóa/mở, tương thích ngược kho `600.000` vòng + Mã Cứu Hộ, kiểm tra độ lệch tọa độ pixel cột Tab `.docx` (`0.00px`), phát hiện giả mạo HMAC, bảo vệ file đang mở và luồng tệp lớn lệch block 16-byte:

```bat
PassSec.exe --self-test "%TEMP%\passsec_selftest"
type "%TEMP%\passsec_selftest\selftest.log"
```

---

## Hướng dẫn sử dụng nhanh

1. Đặt `PassSec.exe` vào một thư mục riêng (có thể đặt trên ổ cứng hoặc USB).
2. **Lần đầu**: Mở `PassSec.exe`, bỏ tài liệu vào thư mục `KhoMatKhau`, đặt mật khẩu chính và **lưu Mã Cứu Hộ 32 ký tự ra nơi tách biệt** (chụp ảnh bằng điện thoại hoặc chép sang USB khác).
3. **Sử dụng hằng ngày**:
   - **Xem Nhanh (RAM)**: Nhập mật khẩu -> bấm **Xem Nhanh (RAM)** để tra cứu/sao chép nhanh mật khẩu mà không bung file xuống ổ cứng.
   - **Mở Thư Mục**: Nhập mật khẩu -> bấm **Mở Thư Mục** để chỉnh sửa/thêm tệp trong `KhoMatKhau`. Sau khi sửa xong, bấm **Khóa Kho & Đóng** (hoặc đóng cửa sổ).

> **Lưu ý chọn công cụ theo quy mô dữ liệu:**
> - **PassSec** tối ưu cho kho tài liệu mật, mật khẩu, hồ sơ, ảnh giấy tờ từ **vài KB đến vài chục GB** (khi khóa/mở cần ổ đĩa còn trống tối thiểu bằng dung lượng kho để ghi nguyên tử an toàn).
> - Với kho dữ liệu khổng lồ **hàng trăm GB đến nhiều TB** (video, bản sao lưu cả ổ cứng), nên dùng mã hóa cấp phân vùng/ổ đĩa theo block như **BitLocker** hoặc **VeraCrypt**.

---

## Cấu trúc mã nguồn

```text
passsec/
├── .gitignore
├── .gitattributes
├── LICENSE
├── README.md
└── src/
    ├── CryptoVault.cs        # Lõi mật mã PSEC_V02, SeekableAesCbcReadStream, HmacTeeWriteStream, Atomic Shred
    ├── DocxFlowRenderer.cs   # Bộ dựng DirectWrite .docx (chuẩn cột Tab & bảng) và .txt trên WPF FlowDocument
    ├── MainWindow.cs         # Giao diện chính DirectX WPF & điều phối vòng đời phiên bảo mật
    ├── SecondaryWindows.cs   # Cửa sổ Xem Nhanh RAM, Phiếu Mã Cứu Hộ, Đổi mật khẩu, Bàn phím ảo xáo trộn
    ├── NativeWin32.cs        # Windows 11 DWM Dark Titlebar, WDA_EXCLUDEFROMCAPTURE, Clipboard chặn Win+V
    ├── Program.cs            # Điểm khởi chạy đơn thể (Mutex) & bộ kiểm thử tự động --self-test
    ├── build.bat             # Script biên dịch 1 file PassSec.exe độc lập bằng csc.exe có sẵn trên Windows
    ├── make_icon.ps1         # Script tạo biểu tượng đa độ phân giải app.ico
    ├── app.ico               # Biểu tượng ứng dụng (16/32/48/256px)
    └── app.manifest          # Khai báo PerMonitorV2 DPI & quyền asInvoker
```

## Giấy phép

Phát hành theo giấy phép [MIT](LICENSE).
