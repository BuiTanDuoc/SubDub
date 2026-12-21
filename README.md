# SubDub — tạo thuyết minh từ phụ đề (.NET 10)

Đầu vào là file `.srt`, đầu ra là **file MP3 giọng đọc**, hoặc **video có thuyết minh** nếu bạn đưa thêm video gốc.
Chọn được 2 engine TTS miễn phí:

| Engine | Chất lượng | Giới hạn | Cần mạng |
|---|---|---|---|
| `edge` (mặc định) | Rất tự nhiên (HoaiMy, NamMinh) | Dịch vụ không chính thức, có thể bị chặn hoặc giới hạn | Có |
| `edge-cli` | Giống `edge`, gọi lệnh `edge-tts` của Python | Như trên | Có |
| `piper` | Khá, hơi "máy" | Không giới hạn, chạy offline | Không |

Tool chỉ dùng thư viện chuẩn của .NET, không có gói NuGet nào; xử lý audio và video qua **ffmpeg**.

## Giao diện (SubDubGui.exe)

Ứng dụng WinForms dùng **SunnyUI**, cùng engine với bản dòng lệnh:

- Kéo thả file `.srt`/`.vtt`, video, hoặc model `.onnx` vào cửa sổ. Tên file xuất được tự gợi ý (`ten-phim.thuyetminh.mp4`).
- Chọn engine Edge / Edge (edge-tts) / Piper. Nút **Tải DS** lấy toàn bộ giọng Edge, giọng tiếng Việt xếp đầu.
- **Nghe thử** một câu mẫu với giọng và tốc độ đang chọn, trước khi chạy cả phim.
- Chỉnh tốc độ tối đa, mức hạ tiếng gốc, giữ hoặc bỏ tiếng gốc, âm lượng giọng, bitrate.
- Thanh tiến độ, log chi tiết, nút **Dừng** (lần sau chạy tiếp nhờ cache), nút **Mở thư mục** kết quả.
- Cài đặt tự lưu ở `%AppData%\SubDub\settings.json`.

Chạy bản dựng sẵn cần **.NET 10 Desktop Runtime** (x64) và ffmpeg.

## Cài đặt

1. **.NET 10 SDK**.
2. **ffmpeg** (có `ffmpeg` và `ffprobe` trong PATH). Trên Windows: `winget install Gyan.FFmpeg`.
3. Build:
   ```bash
   # Giao diện + dòng lệnh, 1 file exe mỗi app (cần .NET 10 Desktop Runtime)
   dotnet publish src/SubDub.Gui -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o dist
   dotnet publish src/SubDub     -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o dist
   # Muốn chạy không cần cài runtime: đổi thành -p:SelfContained=true (file nặng ~120 MB)
   ```
4. (Tùy chọn) **Piper** để đọc offline: xem mục [Cài đặt Piper (offline)](#cài-đặt-piper-offline).

## Cài đặt Piper (offline)

Piper chạy hoàn toàn trên máy bằng CPU, không cần mạng, không giới hạn số lần dùng.
Có 2 cách cài, SubDub dùng được cả hai.

### Bước 1: cài Piper

**Cách A: bản exe dựng sẵn (không cần Python, đơn giản nhất)**

1. Vào GitHub `rhasspy/piper` → **Releases** → bản `2023.11.14-2` → tải `piper_windows_amd64.zip`.
2. Giải nén, ví dụ vào `D:\Tools\piper\`. Giữ nguyên thư mục `espeak-ng-data` và các file `.dll` nằm cạnh `piper.exe`.

> Repo `rhasspy/piper` đã ngừng phát triển (archive từ 10/2025), dự án chuyển sang `OHF-Voice/piper1-gpl` (GPL-3.0).
> Bản exe cũ vẫn chạy tốt. File cấu hình giọng mới trên huggingface có các âm nhiều ký tự (`aɪ`, `eɪ`...) mà bản cũ
> không đọc được (lỗi `"aɪ" is not a single codepoint`). **SubDub tự xử lý lỗi này**: tạo bản sao `.json` đã lọc
> trong `%TEMP%\subdub-piper\` rồi chạy lại với `--config`; file gốc giữ nguyên.

**Cách B: bản pip mới (cần Python 3.9+)**

Mở PowerShell:

```powershell
mkdir D:\Tools\piper-py; cd D:\Tools\piper-py
py -m venv .venv
.venv\Scripts\python -m pip install --upgrade pip
.venv\Scripts\python -m pip install piper-tts
```

File chạy nằm ở `D:\Tools\piper-py\.venv\Scripts\piper.exe`. Nên cài trong venv như trên và luôn gọi
`python -m pip` để chắc pip thuộc đúng bản Python chạy Piper.

### Bước 2: tải giọng tiếng Việt

Giọng nằm trên huggingface: `rhasspy/piper-voices` → `vi/vi_VN/`. Nghe thử mẫu tại trang `rhasspy.github.io/piper-samples`.

| Giọng | Thư mục | Ghi chú |
|---|---|---|
| `vi_VN-vais1000-medium` | `vais1000/medium/` | **Nên dùng**, nghe rõ nhất (~63 MB) |
| `vi_VN-25hours_single-low` | `25hours_single/low/` | Một giọng, chất lượng low |
| `vi_VN-vivos-x_low` | `vivos/x_low/` | Chất lượng thấp nhất; nếu nhiều giọng thì đổi bằng Speaker |

Mỗi giọng cần **đủ 2 file**, để **cùng một thư mục**, giữ nguyên tên:

```
D:\Tools\piper\voices\vi_VN-vais1000-medium.onnx
D:\Tools\piper\voices\vi_VN-vais1000-medium.onnx.json
```

Thiếu file `.onnx.json` thì Piper không chạy. Trên huggingface bấm vào từng file → nút **download**.

Nếu cài theo cách B, có thể tải bằng lệnh (file tải về thư mục hiện tại):

```powershell
# piper-tts 1.9 trở lên (gói Python đã đổi tên thành piper_tts)
.venv\Scripts\python -m piper_tts.download_voices vi_VN-vais1000-medium
# bản cũ hơn 1.9
.venv\Scripts\python -m piper.download_voices vi_VN-vais1000-medium
```

### Bước 3: kiểm tra Piper chạy được (tùy chọn)

```powershell
echo "Xin chào các bạn" | D:\Tools\piper\piper.exe --model D:\Tools\piper\voices\vi_VN-vais1000-medium.onnx --output_file test.wav
```

Mở `test.wav` nghe thử. Với bản exe cũ, lệnh này sẽ báo lỗi `is not a single codepoint`; điều đó bình thường,
SubDub tự xử lý được (xem ghi chú ở cách A).

### Bước 4: cấu hình trong SubDub

**Giao diện (SubDubGui.exe):**

1. Chọn **Piper (offline)**.
2. **Piper**: chọn đường dẫn đầy đủ tới `piper.exe`
   (cách A: `D:\Tools\piper\piper.exe`, cách B: `D:\Tools\piper-py\.venv\Scripts\piper.exe`).
3. **Model**: chọn file `.onnx` (hoặc kéo thả file `.onnx` vào cửa sổ, app tự chuyển sang Piper).
4. **Speaker**: `-1` với model một giọng; model nhiều giọng thì thử `0`, `1`, `2`...
5. **Length**: `1.00` là tốc độ thường; `1.10` chậm hơn, `0.90` nhanh hơn.
6. Bấm **Nghe** để thử trước khi chạy cả phim.

**Dòng lệnh (cmd):**

```bat
subdub --srt phim.srt --out phim.mp3 -e piper ^
  --piper D:\Tools\piper\piper.exe ^
  -m D:\Tools\piper\voices\vi_VN-vais1000-medium.onnx ^
  --length-scale 1.0
```

### Lưu ý khi dùng Piper

- **Điền đường dẫn đầy đủ** tới `piper.exe` thay vì để chữ `piper`: bản pip thường không có trong PATH,
  và máy có thể có chương trình khác trùng tên.
- **Song song**: để `0` (tự động theo số nhân CPU). Piper không bị giới hạn như Edge nên không bao giờ bị cắt kết nối.
- **Tốc độ**: mỗi câu Piper nạp lại model một lần (~0,5–1 giây), phim nhiều câu sẽ hơi lâu.
- **Chất lượng**: giọng Piper tiếng Việt nghe "máy" hơn HoaiMy/NamMinh của Edge, bù lại ổn định và không phụ thuộc dịch vụ ngoài.
- **Giấy phép**: Piper bản mới là GPL-3.0; SubDub chỉ gọi Piper như chương trình bên ngoài. Mỗi giọng có file
  `MODEL_CARD` ghi giấy phép riêng, đọc kỹ nếu dùng thương mại.

### Lỗi thường gặp

| Lỗi | Cách xử lý |
|---|---|
| `Không chạy được 'piper'` | Điền đường dẫn đầy đủ tới `piper.exe` |
| `"aɪ" is not a single codepoint` | Đã được SubDub tự xử lý; nếu vẫn lỗi thì dùng cách B (bản pip) |
| `Không tìm thấy file cấu hình model` | Thiếu file `.onnx.json` cạnh file `.onnx`, hoặc sai tên |
| Exe báo thiếu `.dll` / `espeak-ng-data` | Giải nén lại đủ cả thư mục, không chỉ copy riêng `piper.exe` |
| Giọng đọc sai / lẫn giọng | Model nhiều giọng: chỉnh **Speaker** |

## Cách dùng

```bash
# Phụ đề → MP3 (giọng nữ Edge)
subdub --srt phim.srt --out thuyetminh.mp3

# Phụ đề + video → video thuyết minh, giọng nam, tiếng gốc tự hạ xuống khi đang đọc
subdub --srt phim.srt --video phim.mp4 --out phim-tm.mp4 --voice vi-VN-NamMinhNeural

# Dùng Piper offline
subdub --srt phim.srt --video phim.mkv --out phim-tm.mkv -e piper -m vi_VN-vais1000-medium.onnx

# Giữ tiếng gốc thành track thứ 2 (chọn được trong VLC/MPC)
subdub --srt phim.srt --video phim.mkv --out phim-tm.mkv --keep-original-track

# Liệt kê giọng Edge
subdub --list-voices vi-VN
```

Chạy `subdub --help` để xem toàn bộ tùy chọn.

## Cách khớp thời gian

- Mỗi câu được đọc trong khoảng từ lúc phụ đề xuất hiện đến ngay trước câu kế tiếp.
- Câu dài quá thì **đọc lại nhanh hơn bằng chính engine** (tham số rate của Edge, length_scale của Piper), nghe tự nhiên hơn so với kéo nhanh audio.
  Nếu vẫn chưa vừa thì bù thêm bằng `atempo`. Tổng mức tăng tốc không vượt `--max-speed` (mặc định 1.5).
- Các câu **không bao giờ đọc chồng lên nhau**: nếu câu trước chưa đọc xong, câu sau lùi lại một chút rồi tự khớp lại ở khoảng lặng kế tiếp.
  Cuối mỗi lần chạy, tool báo số câu bị lùi và độ lùi lớn nhất.
- Khoảng lặng đầu và cuối mỗi clip TTS được cắt bỏ.
- Tiếng gốc được hạ xuống `--duck` (mặc định 0.25 ≈ −12 dB), chuyển mượt trong 0.25 giây. Dùng `--replace-audio` để bỏ hẳn tiếng gốc.

## Cache và chạy lại

Mỗi câu đã tổng hợp được lưu trong `--cache` (mặc định nằm trong thư mục temp). Nếu bị ngắt giữa chừng, hoặc bạn sửa vài dòng phụ đề,
lần chạy sau chỉ tổng hợp những câu mới. Câu nào lỗi sẽ được bỏ qua và liệt kê ra; chương trình trả mã thoát 1 để bạn chạy lại.

## Khi Edge bị lỗi 403 / không kết nối được

Microsoft thỉnh thoảng đổi cơ chế xác thực. Client C# hiện dùng token **Sec-MS-GEC v2**, port từ edge-tts 7.4.2 và đã đối chiếu từng byte với bản Python.
Nếu bị chặn:

1. Thử `--edge-version 2-<phiên bản Edge mới hơn>`.
2. Hoặc `pip install -U edge-tts` rồi dùng `--engine edge-cli`. Thư viện Python thường được vá nhanh, và `edge-cli` dùng chung cache với `edge`.
3. Hoặc chuyển sang `--engine piper` (offline, không phụ thuộc ai).

> Lưu ý: dịch vụ Edge TTS không có điều khoản cho dùng thương mại. Với sản phẩm thương mại, nên dùng Piper (kiểm tra license của từng model) hoặc Azure TTS chính thức.

## Cấu trúc

```
src/
  SubDub.Core/              thư viện dùng chung (net10.0)
    DubPipeline.cs          toàn bộ quy trình + nghe thử, báo tiến độ qua IProgress
    Options.cs              cấu hình + tham số dòng lệnh
    Srt.cs                  đọc .srt/.vtt, bỏ tag <i>, {\an8}, ♪
    Dubber.cs               tổng hợp song song, khớp tốc độ, cache
    Engines/
      EdgeTtsEngine.cs      client WebSocket Edge Read Aloud
      EdgeToken.cs          token Sec-MS-GEC v2 (SHA-256 có tiền tố + CS64)
      EdgeTtsCliEngine.cs   gọi edge-tts (Python)
      PiperEngine.cs        gọi piper
    Audio/
      Ffmpeg.cs             giải mã, cắt lặng, atempo, ffprobe
      VoiceTrackWriter.cs   ghi track giọng đọc dạng stream (không tốn RAM với phim dài)
      Muxer.cs              xuất MP3 / ghép video + hạ tiếng gốc
  SubDub/                   bản dòng lệnh (subdub.exe)
  SubDub.Gui/               giao diện WinForms + SunnyUI (SubDubGui.exe)
    MainForm.cs             form chính (dựng bằng code, không dùng Designer)
    AppSettings.cs          lưu cài đặt
```
