# 00 — Context Index (`reel-to-obsidian`)

> Điểm vào đầu tiên cho mọi AI agent. Đọc file này trước (~1 lượt), sau đó chỉ mở đúng file con liên quan tới task.

## Project Overview
- **Mục tiêu**: Chắt lọc **kiến thức thuần túy tiếng Việt** từ video ngắn (Instagram Reels / Shorts / TikTok) và đồng bộ sạch vào Obsidian Vault riêng.
- **Đối tượng dùng**: Cá nhân (single-user localhost tool), điều khiển trực tiếp từ **Edge / Chrome Floating Mini-Popup (MV3)** (phím tắt `Alt+S`).
- **Luồng chính**: Tự điền URL đang xem (Reels, IG Carousel, Shorts, TikTok, bài viết Web) → đẩy vào hàng đợi nền (`POST /queue`) → tải tạm / bóc text → Gemini trích xuất tiếng Việt có dấu (tái sử dụng tag Vault) → so khớp Top 3 bằng SQLite embedding cache → đề xuất `CREATE` / `MERGE` / `SKIP` + `[[Wikilinks]]` → duyệt/override/xem Diff trên hộp nổi → ghi Vault (backup gốc trước khi `MERGE`).
- **Tách biệt dữ liệu**: Sử dụng Obsidian Vault riêng (`<VAULT_PATH>`, ví dụ `<USER_HOME>\Documents\KnowledgeVault`), tách biệt hoàn toàn với các Vault cá nhân khác; dữ liệu kỹ thuật (`cache.db`, `.backup/`) nằm trong `backend/data/`.

## Tech Stack Matrix

| Layer | Technology & Version | Root Path |
| :--- | :--- | :--- |
| **Backend (đã chốt)** | **ASP.NET Core Minimal API — `.NET 8 LTS` (`net8.0`)** *(thay thế bản Python nháp hiện còn trên đĩa)* | `backend/` |
| **Frontend / Client** | Edge / Chrome Extension **Manifest V3** (Floating Mini-Popup Shadow DOM, `Alt+S`, Badge, Diff View) | `extension/` |
| **Video Ingestion** | `yt-dlp` CLI + `ffmpeg` + `cookies.txt` riêng *(chưa cài trên `PATH`)* | Local host |
| **AI Multimodal & Embedding** | Gemini REST API via `HttpClient` (`gemini-3.5-flash-lite`, `gemini-embedding-001` 768 dim) | External API |
| **Vector Cache & State** | SQLite (`Microsoft.Data.Sqlite`) + Cosine Similarity in-memory | `backend/data/cache.db` |
| **Backup Storage** | Local filesystem (copy bản gốc trước khi `MERGE`) | `backend/data/.backup/` |
| **Obsidian Vault** | Subfolder 1 cấp theo chủ đề tiếng Anh (`Tech-AI/`, `Design-UI/`, `Cooking/`, ...) + YAML `tags` + `Knowledge Index.md` gom nhóm | `<VAULT_PATH>/Knowledge/<Category>` |

## Golden Rules & Guardrails
- **Pure Knowledge Only**: **Không** lưu `reel_id`, URL nguồn hay IG metadata trong note Vault, `Knowledge Index.md`, hay `pending_jobs`.
- **Vault Isolation**: Chỉ đọc/ghi bên trong `<VAULT_PATH>/<TARGET_FOLDER>`; **không** đụng các Obsidian Vault khác.
- **No Technical Files in Vault**: `cache.db`, `.backup/`, `.env`, `cookies.txt` luôn nằm ngoài Vault.
- **Guaranteed Cleanup**: File video tạm và file upload trên Gemini **bắt buộc** xóa trong `finally`.
- **Safe Merge & Path Security**: Backup bản gốc vào `backend/data/.backup/` trước khi `MERGE`; chặn path traversal và sanitize tên file Windows.
- **Network & Secret Hardening**: `GEMINI_API_KEY` đọc từ env var, `dotnet user-secrets` hoặc `appsettings.Development.json` (gitignored). CORS khóa về đúng `chrome-extension://<EXTENSION_ID>`; chỉ gửi `cookies.txt` cho domain `instagram.com`.
- **Backend Target**: Dùng **`.NET 8 LTS` (`net8.0`)**, không mở rộng thêm bản Python nháp.

## Context Routing Map

| Task đang làm | Đọc file |
| :--- | :--- |
| Yêu cầu nghiệp vụ, rule bảo mật, phạm vi file | [01-REQUIREMENTS-AND-RULES.md](./01-REQUIREMENTS-AND-RULES.md) |
| Kiến trúc hệ thống, cây thư mục, lệnh chạy/build | [02-ARCHITECTURE-AND-MAP.md](./02-ARCHITECTURE-AND-MAP.md) |
| Schema SQLite (`cache.db`), cấu trúc Markdown & DTO | [03-DATABASE-AND-ENTITIES.md](./03-DATABASE-AND-ENTITIES.md) |
| API Contract (`localhost:8765`), ma trận tiến độ Endpoint/UI | [04-FEATURES-AND-APIS.md](./04-FEATURES-AND-APIS.md) |
| Trạng thái hiện tại, blockers, bước kế tiếp | [05-ACTIVE-PROGRESS.md](./05-ACTIVE-PROGRESS.md) |
