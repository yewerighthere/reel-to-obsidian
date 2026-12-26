# reel-to-obsidian

Chắt lọc **kiến thức thuần túy tiếng Việt** từ video ngắn (Instagram Reels / YouTube Shorts / TikTok) bằng **ASP.NET Core `.NET 8 LTS`**, `yt-dlp`, và **Gemini REST API**, kiểm tra trùng lặp bằng SQLite embedding cache, xem trước/duyệt trên **Chrome Side Panel (MV3)**, và đồng bộ sạch vào Obsidian Vault riêng.

> **Nguyên tắc dữ liệu & bảo mật**:
> - Vault riêng (`<VAULT_PATH>`, mặc định `<USER_HOME>\Documents\KnowledgeVault`), tách biệt hoàn toàn với các Vault cá nhân khác.
> - Note lưu phẳng trong `Knowledge/` kèm YAML `tags` và tự động cập nhật `Knowledge Index.md`.
> - **Pure knowledge only**: không lưu `reel_id`, URL nguồn hay metadata mạng xã hội.
> - Dữ liệu kỹ thuật (`cache.db`, `.backup/`) nằm trong `backend/data/`, **không** đặt trong Vault.
> - Video tải tạm và file upload trên Gemini luôn được xóa ngay trong `finally`.
> - Bind loopback (`127.0.0.1:8765`), khóa CORS theo `chrome-extension://<EXTENSION_ID>`, chặn SSRF & chỉ gửi `cookies.txt` cho domain `instagram.com`.

## Cấu trúc dự án

```text
reel-to-obsidian/
├── AGENTS.md                           # Workspace rules cho Antigravity
├── documents/                          # Context Hub (/docs)
├── backend/                            # ASP.NET Core .NET 8 LTS (net8.0) Minimal API
│   ├── ReelToObsidian.Backend.csproj
│   ├── Program.cs
│   ├── appsettings.json
│   ├── appsettings.Development.example.json
│   ├── Models/Contracts.cs
│   ├── Services/
│   │   ├── MediaService.cs             # Validate allowlist, anti-SSRF, yt-dlp, scoped cookies
│   │   ├── GeminiService.cs            # Gemini REST Files API, generateContent, embedContent
│   │   └── VaultSyncService.cs         # SQLite cache, cosine top-3, backup, index sync
│   └── data/                           # Chứa cache.db & .backup/ (gitignored)
└── extension/                          # Chrome Side Panel Extension (MV3)
    ├── manifest.json
    ├── background.js
    ├── sidepanel.html
    ├── sidepanel.js
    └── styles.css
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
dotnet user-secrets set "Cors:AllowedExtensionId" "<CHROME_EXTENSION_ID>"
```

Hoặc copy file mẫu:

```powershell
Copy-Item backend\appsettings.Development.example.json backend\appsettings.Development.json
```

> `appsettings.Development.json` và `cookies.txt` đã có trong `.gitignore`, **không** bao giờ commit lên Git.
> Tùy chọn bảo mật nâng cao: đặt thêm `Security:LocalToken` nếu muốn yêu cầu header `X-Local-Token`.

## 3. Xuất `cookies.txt` cho Instagram

1. Cài extension xuất cookie định dạng Netscape trên Chrome (ví dụ: *Get cookies.txt LOCALLY*).
2. Đăng nhập `instagram.com` (khuyên dùng tài khoản phụ).
3. Xuất cookie riêng của domain `instagram.com` vào `backend\cookies.txt`.
4. Backend **chỉ** truyền `--cookies` cho `yt-dlp` khi URL thuộc `instagram.com` / `*.instagram.com`.

## 4. Chạy Backend (`.NET 8 LTS`)

```powershell
cd backend
dotnet restore
dotnet build
dotnet run --urls http://127.0.0.1:8765
```

Kiểm tra nhanh tại `http://127.0.0.1:8765/health`.

## 5. Cài Extension (MV3) trên Edge / Chrome

1. Mở **Microsoft Edge** → truy cập `edge://extensions/` *(hoặc Chrome → `chrome://extensions/`)*.
2. Bật **Developer mode**.
3. Bấm **Load unpacked** → chọn thư mục `extension/`.
4. Copy **Extension ID** hiện trên thẻ extension và cấu hình vào `Cors:AllowedExtensionId` ở bước 2, rồi khởi động lại backend.
5. Ghim icon **Reel to Obsidian** lên thanh công cụ và bấm để mở Side Panel.

## API Contract

| Endpoint | Mô tả |
| :--- | :--- |
| `GET /health` | Trạng thái server, Gemini API key, Vault, `cookies.txt`, `yt-dlp`, số note đã index và job chờ duyệt. |
| `GET /pending` | Danh sách bản nháp kiến thức thuần túy đang chờ xác nhận. |
| `POST /analyze` | Body `{ "url": "..." }` → validate allowlist/SSRF, tải tạm, trích xuất tiếng Việt, so khớp Top 3, đề xuất `CREATE` / `MERGE` / `SKIP`. |
| `POST /confirm` | Body `{ "job_id", "action", "title?", "content?", "target_note?" }` → ghi Vault (backup gốc vào `backend/data/.backup/` trước khi `MERGE`) và cập nhật `Knowledge Index.md`. |
