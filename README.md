# reel-to-obsidian

Hộp nổi 1-click (**Floating Mini-Popup MV3**) chắt lọc **kiến thức thuần túy tiếng Việt có dấu** từ **Instagram Reels, Instagram Carousel (`/p/`), YouTube Shorts, TikTok và Bài viết Web** bằng **ASP.NET Core `.NET 8 LTS`**, `yt-dlp`, và **Gemini REST API**, kiểm tra trùng lặp bằng SQLite embedding cache, tự động gợi ý `[[Wikilinks]]`, xem **Diff Trước/Sau** khi `MERGE`, và đồng bộ sạch vào Obsidian Vault riêng.

> **Nguyên tắc dữ liệu & bảo mật**:
> - Vault riêng (`<VAULT_PATH>`, mặc định `<USER_HOME>\Documents\KnowledgeVault`), tách biệt hoàn toàn với các Vault cá nhân khác.
> - Note tự động phân loại vào **subfolder 1 cấp theo chủ đề tiếng Anh** (`Knowledge/Tech-AI/`, `Knowledge/Design-UI/`, `Knowledge/Cooking/`, ...) kèm YAML `tags`, callout `> [!summary] TL;DR`, `## Điểm chính / Các bước`, `## Liên quan` (`[[Wikilinks]]`) và tự động gom nhóm trong `Knowledge Index.md`.
> - **Pure knowledge only**: không lưu `reel_id`, URL nguồn hay metadata mạng xã hội.
> - Dữ liệu kỹ thuật (`cache.db`, `.backup/`) nằm trong `backend/data/`, **không** đặt trong Vault.
> - Video/ảnh tải tạm và file upload trên Gemini luôn được xóa ngay trong `finally`.
> - Bind loopback (`127.0.0.1:8765`), khóa CORS theo `chrome-extension://<EXTENSION_ID>`, chống SSRF (cả trên redirect), chỉ gửi `cookies.txt` cho domain `instagram.com`.

## Cấu trúc dự án

```text
reel-to-obsidian/
├── AGENTS.md                           # Workspace rules cho Antigravity
├── documents/                          # Context Hub (/docs)
├── backend/                            # ASP.NET Core .NET 8 LTS (net8.0) Minimal API
│   ├── ReelToObsidian.Backend.csproj
│   ├── Program.cs                      # DI, strict CORS, Endpoints (/health, /queue, /pending, /analyze, /confirm)
│   ├── appsettings.json
│   ├── appsettings.Development.example.json
│   ├── Properties/launchSettings.json
│   ├── Models/Contracts.cs
│   ├── Services/
│   │   ├── MediaService.cs             # Anti-SSRF, phân loại nguồn, yt-dlp, scoped cookies
│   │   ├── WebContentService.cs        # Bài viết Web & Instagram Carousel (anti-SSRF redirect)
│   │   ├── GeminiService.cs            # Gemini REST (video/ảnh/text), Smart Tags, Auto Wikilinks
│   │   ├── AnalyzeQueueService.cs      # Background Queue (Channel<T> + BackgroundService)
│   │   └── VaultSyncService.cs         # SQLite cache, cosine top-3, backup, index sync
│   └── data/                           # Chứa cache.db & .backup/ (gitignored)
└── extension/                          # Edge / Chrome Floating Mini-Popup (MV3)
    ├── manifest.json                   # MV3 + phím tắt Alt+S
    ├── background.js                   # Inject overlay, API proxy, badge đếm chờ duyệt
    └── content.js                      # Shadow DOM floating UI, auto-fill URL, Stepper, Diff View
```

## 1. Yêu cầu môi trường

- **.NET 8 SDK** (`net8.0`)
- **`yt-dlp`** và **`ffmpeg`** trên `PATH`:
  ```powershell
  winget install yt-dlp.yt-dlp
  winget install Gyan.FFmpeg
  ```
- **Google Gemini API Key** (lấy từ Google AI Studio)
- **Obsidian** (mở Vault riêng `<USER_HOME>\Documents\KnowledgeVault`)

## 2. Cấu hình Backend (an toàn, không commit secret)

Khuyến nghị dùng `dotnet user-secrets` trong thư mục `backend/`:

```powershell
cd backend
dotnet user-secrets set "Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>"
dotnet user-secrets set "Vault:Path" "<USER_HOME>\Documents\KnowledgeVault"
dotnet user-secrets set "Cors:AllowedExtensionId" "<EXTENSION_ID>"
```

## 3. Xuất `cookies.txt` cho Instagram

1. Cài extension xuất cookie định dạng Netscape trên Edge/Chrome (ví dụ: *Get cookies.txt LOCALLY*).
2. Đăng nhập `instagram.com` (khuyên dùng tài khoản phụ).
3. Xuất cookie riêng của domain `instagram.com` vào `backend\cookies.txt` (hoặc cấu hình tên file qua `dotnet user-secrets set "Media:CookiesPath" "<ten_file>"`).
4. Backend **chỉ** gửi cookie cho `instagram.com` / `*.instagram.com` (file `*cookies.txt` đã nằm trong `.gitignore`).

## 4. Chạy Backend (`.NET 8 LTS`)

```powershell
cd backend
dotnet run
```

Kiểm tra nhanh tại `http://127.0.0.1:8765/health`.

## 5. Cài Extension (MV3) trên Edge / Chrome

1. Mở **Microsoft Edge** → `edge://extensions/` *(hoặc Chrome → `chrome://extensions/`)*.
2. Bật **Developer mode** → bấm **Load unpacked** → chọn thư mục `extension/`.
3. Copy **Extension ID** cấu hình vào `Cors:AllowedExtensionId` ở bước 2 rồi khởi động lại backend.
4. Mở bất kỳ trang Instagram Reel / Carousel / YouTube Short / TikTok / bài viết Web → bấm icon **Reel to Obsidian** hoặc nhấn phím tắt **`Alt+S`** để mở hộp nổi (tự điền sẵn URL đang xem).

## API Contract

| Endpoint | Mô tả |
| :--- | :--- |
| `GET /health` | Trạng thái server, Gemini API key, Vault, `cookies.txt`, `yt-dlp`, số note đã index và job chờ duyệt. |
| `POST /queue` | Body `{ "url": "..." }` → validate anti-SSRF, đẩy vào hàng đợi nền (`202 Accepted`), trả `queue_id`. |
| `GET /queue` | Trạng thái real-time các job trong hàng đợi nền (`queued` → `download` → `extract` → `embed` → `dedup` → `done`/`error`). |
| `GET /pending` | Danh sách bản nháp kiến thức thuần túy đang chờ duyệt (kèm `original_content` cho Diff View). |
| `POST /analyze` | Xử lý đồng bộ 1 URL (video / IG carousel / bài viết web) và trả `PendingJobPayload`. |
| `POST /analyze/stream` | Xử lý 1 URL với SSE (`text/event-stream`) phát tiến trình từng giai đoạn. |
| `POST /confirm` | Body `{ "job_id", "action", "title?", "content?", "target_note?" }` → ghi Vault (backup gốc vào `backend/data/.backup/` trước khi `MERGE`) và cập nhật `Knowledge Index.md`. |
