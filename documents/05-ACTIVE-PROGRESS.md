# 05 — Active Progress

> Live Memory Bank cập nhật theo từng cột mốc.

## 1. Completed Milestones
- Chốt toàn bộ spec MVP `reel-to-obsidian` (pure knowledge only, Vault riêng, SQLite embedding cache, dedup Top 3, Chrome/Edge Side Panel MV3, backup trước `MERGE`).
- Khởi tạo Vault riêng mới với `Knowledge/Knowledge Index.md`.
- Hoàn tất bộ tài liệu `documents/00..05` đã hardening & ẩn toàn bộ thông tin cá nhân cho Git.
- Hoàn tất backend **ASP.NET Core `.NET 8 LTS` (`net8.0`) Minimal API** kèm toàn bộ hardening bảo mật (`/sec`), `launchSettings.json`, và fix tương thích SourceLink với repo Git `sha256`.
- Nâng cấp Side Panel Extension (`yt-dlp` status trên thanh health, nút `Copy MD`, hiển thị tên file backup khi `MERGE`).
- Cài đặt `yt-dlp` + `ffmpeg`, cấu hình `Gemini:ApiKey` qua `dotnet user-secrets`, và nâng mặc định model sang `gemini-3.5-flash-lite`.
- **Verify E2E thành công** với 2 video ngắn thật: tải video tạm → trích xuất kiến thức thuần túy → tính embedding + cosine similarity → dedup → `CREATE` 2 note trong Vault → tự động cập nhật `Knowledge Index.md` → `0` file tạm sót lại & `0` rò rỉ URL/`reel_id`.
- Khởi tạo Git repo (`sha256`), thêm workspace rules `AGENTS.md`, commit chuyên nghiệp theo từng module và push lên GitHub.

## 2. Current Active Focus
- MVP đã hoạt động E2E hoàn chỉnh ở backend + Vault; chỉ còn 2 bước cấu hình phía trình duyệt **Microsoft Edge** của user (`Extension ID` cho CORS và tùy chọn `cookies.txt` cho Reels yêu cầu đăng nhập).

## 3. Known Gaps & Blockers

| Priority | Item | Chi tiết |
| :--- | :--- | :--- |
| **P1** | Chưa cấu hình `Cors:AllowedExtensionId` | User load unpacked `extension/` trên `edge://extensions/` rồi set `Cors:AllowedExtensionId` trong `dotnet user-secrets` để mở CORS cho Side Panel. |
| **P2** | Chưa xuất `backend/cookies.txt` | Video public đã tải được không cần cookie, nhưng Reels yêu cầu đăng nhập sẽ cần `cookies.txt` riêng của `instagram.com`. |
| **P2** | Lưu ý vòng đời `.NET 8` | Theo lựa chọn hiện tại vẫn dùng `net8.0` cho MVP localhost (cân nhắc nâng `net10.0` nếu mở rộng ngoài localhost). |

## 4. Next Steps
1. User load unpacked `extension/` trên Microsoft Edge (`edge://extensions/`), lấy **Extension ID** và chạy:
   `cd backend; dotnet user-secrets set "Cors:AllowedExtensionId" "<EXTENSION_ID>"`
2. (Tùy chọn) Xuất `cookies.txt` cho `instagram.com` vào `backend/cookies.txt` nếu cần phân tích Reels yêu cầu đăng nhập.
3. Chạy `cd backend; dotnet run`, mở Side Panel trên Edge và mở Vault trong Obsidian để sử dụng hằng ngày.
