# Project Rules — `reel-to-obsidian`

> Workspace rules dành riêng cho dự án `reel-to-obsidian` (áp dụng tự động cho các phiên làm việc trong thư mục này).

## 1. Context First
- Luôn đọc `documents/00-CONTEXT-INDEX.md` trước khi khảo sát hoặc sửa module lớn.
- Giữ tài liệu trong `documents/` đồng bộ khi thay đổi kiến trúc, schema SQLite, hoặc API contract.

## 2. Tech Stack & Architecture Boundaries
- Backend cố định là **ASP.NET Core `.NET 8 LTS` (`net8.0`) Minimal API** + `Microsoft.Data.Sqlite` + `HttpClient` (Gemini REST API). Không tự ý nâng lên `.NET 10` hoặc thêm framework/Vector DB nặng nếu chưa được duyệt.
- Giữ đúng API contract `snake_case` tại `http://127.0.0.1:8765` khớp với Edge/Chrome Floating Mini-Popup Extension (MV3).
- Tuân thủ tách lớp rõ ràng: `Program.cs` (DI/CORS/Endpoints) → `Models/Contracts.cs` (DTOs/Options) → `Services/` (`MediaService`, `WebContentService`, `GeminiService`, `AnalyzeQueueService`, `VaultSyncService`).

## 3. Git Workflow & Branching Discipline
- **Commit chuyên nghiệp theo từng module**: Tách commit nhỏ, rõ phạm vi, dùng Conventional Commits (ví dụ: `chore(repo): ...`, `docs(context): ...`, `feat(backend): ...`, `feat(extension): ...`, `chore(rules): ...`). Không gom toàn bộ thay đổi không liên quan vào một commit duy nhất.
- **Rẽ nhánh khi gặp khó khăn / thay đổi rủi ro**: Nếu gặp bug phức tạp, refactor lớn, thử nghiệm thư viện/cách làm mới hoặc tích hợp khó, **tạo nhánh riêng** (`feat/<ten>`, `fix/<ten>`, `chore/<ten>`) để triển khai và verify xong mới merge về `main`.
- **An toàn trước khi commit/push**: Tuyệt đối không commit secret (`GEMINI_API_KEY`, `appsettings.Development.json`), `cookies.txt`, `backend/data/*` (trừ `.gitkeep`), `bin/`, `obj/`, hoặc thông tin cá nhân/đường dẫn tuyệt đối máy host (bao gồm cả trong `documents/` và `README.md`).

## 4. Security & Data Guardrails
- **Pure Knowledge Only**: Không lưu `reel_id`, URL nguồn hay metadata mạng xã hội vào Vault, `Knowledge Index.md`, hay `pending_jobs`.
- **Vault Isolation**: Chỉ thao tác bên trong `<VAULT_PATH>/<TARGET_FOLDER>`; không đụng các Obsidian Vault khác; dữ liệu kỹ thuật (`cache.db`, `.backup/`) luôn đặt ngoài Vault.
- **Guaranteed Cleanup**: File video tạm local và file upload trên Gemini luôn xóa trong `finally`.
- **Security Hardening**: Giữ `CORS` khóa theo `chrome-extension://<EXTENSION_ID>`, bind loopback `127.0.0.1`, giữ allowlist domain + anti-SSRF, chỉ gửi `--cookies` cho `instagram.com`, dùng `ArgumentList` cho `yt-dlp`, chống path traversal, và lọc an toàn lỗi `500`.

## 5. Verification Before Done
- Sau mỗi thay đổi backend: chạy `dotnet build` trong `backend/`.
- Sau mỗi thay đổi extension: kiểm tra JSON `extension/manifest.json` và cú pháp `node --check extension/*.js`.
- Báo cáo đúng kết quả thực tế (không suy đoán pass).
