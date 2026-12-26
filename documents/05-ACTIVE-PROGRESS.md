# 05 — Active Progress

> Live Memory Bank cập nhật theo từng cột mốc.

## 1. Completed Milestones
- Chốt toàn bộ spec MVP `reel-to-obsidian` (pure knowledge only, Vault riêng, SQLite embedding cache, dedup Top 3, Chrome Side Panel MV3, backup trước `MERGE`).
- Khởi tạo Vault riêng mới với `Knowledge/Knowledge Index.md`.
- Scaffold **Chrome Side Panel Extension (MV3)** tại `extension/`.
- Hoàn tất bộ tài liệu `documents/00..05` đã hardening & ẩn toàn bộ thông tin cá nhân để sẵn sàng push Git.
- Chuyển đổi xong backend sang **ASP.NET Core `.NET 8 LTS` (`net8.0`) Minimal API** (`Program.cs`, `Models/Contracts.cs`, `Services/MediaService.cs`, `Services/GeminiService.cs`, `Services/VaultSyncService.cs`) kèm toàn bộ hardening bảo mật (`/sec`).
- Làm sạch `README.md`, `.gitignore` và thêm workspace rule `AGENTS.md` cho Antigravity.

## 2. Current Active Focus
- Đang hoàn tất verify (`dotnet build`, kiểm tra JSON/JS extension, smoke test `/health` & `/pending`) và khởi tạo Git repo + commit chuyên nghiệp từng module.

## 3. Known Gaps & Blockers

| Priority | Item | Chi tiết |
| :--- | :--- | :--- |
| **P1** | Thiếu `yt-dlp` & `ffmpeg` trên `PATH` | Cần cài (`winget install yt-dlp.yt-dlp; winget install Gyan.FFmpeg`) trước khi test E2E `POST /analyze`. |
| **P1** | Thiếu `GEMINI_API_KEY`, `Cors:AllowedExtensionId` & `cookies.txt` | User tự cấu hình qua `dotnet user-secrets` hoặc `appsettings.Development.json` và xuất `cookies.txt` IG riêng. |
| **P1** | Chưa có GitHub remote URL | Sẽ khởi tạo Git & commit từng module ở local; chờ user cung cấp remote URL để `git push`. |
| **P2** | Lưu ý vòng đời `.NET 8` | Theo lựa chọn hiện tại vẫn dùng `net8.0` cho MVP localhost (lưu ý `.NET 8` đã EOL từ `10/11/2026`; cân nhắc nâng `net10.0` nếu mở rộng ra ngoài localhost hoặc cần patch bảo mật). |
| **P2** | Extension chưa hỗ trợ gửi `X-Local-Token` trên UI | Backend đã sẵn sàng kiểm tra `X-Local-Token` khi bật; nếu bật token, cần bổ sung ô nhập/lưu `chrome.storage.local` bên `extension/sidepanel.js`. |
| **P2** | Extension chưa load thử trên Chrome | Chưa test `Load unpacked` và gọi E2E với backend thật. |

## 4. Next Steps
1. Cung cấp GitHub repo remote URL → `git remote add origin <URL>` và `git push -u origin main`.
2. Cài `yt-dlp` + `ffmpeg`, xuất `backend/cookies.txt`, cấu hình `Gemini:ApiKey` & `Cors:AllowedExtensionId`.
3. Test E2E trên Chrome (`Load unpacked` → mở Side Panel → `POST /analyze` → preview/override → `POST /confirm`).
