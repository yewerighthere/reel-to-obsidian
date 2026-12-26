# 01 — Requirements & Rules

## 1. Core Business Requirements
- **Trích xuất kiến thức đa nguồn**: Nhận URL video ngắn (`yt-dlp`), Instagram Carousel `/p/` (tối đa 6 ảnh + caption), hoặc bài viết Web công khai (bóc text HTML sạch) và gửi sang Gemini trích xuất.
- **Định dạng ghi chú chuẩn (Pure Knowledge Only)**:
  - Chỉ lưu kiến thức thuần túy bằng **100% tiếng Việt có dấu (UTF-8)**, súc tích.
  - Cấu trúc Markdown cố định: YAML frontmatter chỉ gồm `tags:` → `# Tiêu đề` → callout `> [!summary] TL;DR` → `## Điểm chính / Các bước` (chia nhóm `###`, gạch đầu dòng `**Tên mục**: mô tả`) → `## Liên quan` (`[[Wikilinks]]` tự động khi có note tương đồng `>= 0.75`).
  - **Cấm lưu** `reel_id`, URL nguồn, tên creator, CTA mạng xã hội hoặc IG metadata.
- **Kiểm tra trùng lặp & Chuẩn hóa Tag (Semantic Dedup & Smart Tags)**:
  - Đồng bộ tăng dần embedding của các note hiện có trong `Knowledge/` (dựa trên SHA-256 hash nội dung để tránh gọi lại API dư thừa).
  - Truyền danh sách tags sẵn có trong Vault vào Gemini (chỉ tái sử dụng khi thực sự cùng chủ đề).
  - So sánh Cosine Similarity lấy **Top 3** note tương đồng nhất.
  - Gemini đề xuất `CREATE` / `MERGE` / `SKIP` kèm lý do ngắn gọn (+ bản Markdown đã hợp nhất và `original_content` để xem Diff khi `MERGE`).
- **Hàng đợi nền & Duyệt thủ công (Human-in-the-loop)**:
  - Xử lý nền tuần tự qua `AnalyzeQueueService` (`Channel<T>` + `BackgroundService`, `POST /queue` & `GET /queue`).
  - Toàn bộ đề xuất hiển thị trên **Floating Mini-Popup (MV3 Shadow DOM)** (bấm icon hoặc `Alt+S`) với Stepper 5 bước, badge đếm chờ duyệt, xem **Diff (Trước/Sau)** khi `MERGE`, và override `CREATE` / `MERGE` / `SKIP` trước khi ghi Vault.
- **An toàn dữ liệu Vault**:
  - Trước khi ghi đè (`MERGE`), bắt buộc backup file gốc vào `backend/data/.backup/<stem>_<timestamp>.md`.
  - Tự động đồng bộ `Knowledge Index.md` (giữa 2 marker `<!-- AUTO-INDEX:START -->` và `<!-- AUTO-INDEX:END -->`) sau mỗi lần `CREATE` hoặc `MERGE`.
  - Dữ liệu kỹ thuật (`cache.db`, `.backup/`) không bao giờ nằm trong Vault.

## 2. Coding Conventions & Security Rules
- **Backend (`.NET 8 LTS` / `net8.0` Minimal API)**:
  - Dependency tối thiểu (YAGNI): chỉ dùng `Microsoft.Data.Sqlite`; gọi Gemini REST API qua `HttpClient` thuần + `System.Text.Json`.
  - Phân tách trách nhiệm rõ ràng: `Program.cs` (Endpoints/DI/CORS) → `Models/Contracts.cs` (DTOs/Options) → `Services/` (`MediaService`, `WebContentService`, `GeminiService`, `AnalyzeQueueService`, `VaultSyncService`).
  - Dùng `ProcessStartInfo.ArgumentList` khi gọi `yt-dlp` (tuyệt đối không nối chuỗi command line để tránh command injection).
  - Mọi đường dẫn ghi file trong Vault phải kiểm tra nằm đúng bên trong `<VAULT_PATH>/<TARGET_FOLDER>` (chống path traversal) và sanitize ký tự cấm Windows (`<>:"/\|?*`).
  - Ghi file Vault bằng atomic write (ghi file `.tmp` rồi `File.Move(..., overwrite: true)`).
- **CORS & Local Auth Hardening**:
  - Không dùng wildcard `chrome-extension://*` hoặc mở toàn bộ `http://localhost:*` ở cấu hình sử dụng thật.
  - Khóa `CORS` về đúng **`chrome-extension://<EXTENSION_ID>`** cấu hình trong `appsettings.Development.json` / env var.
  - Tùy chọn bật header token cục bộ (`X-Local-Token`) để chặn các tiến trình/extension lạ trên máy gọi vào API hoặc đốt quota Gemini.
- **URL Validation, SSRF & Cookie Isolation**:
  - Phân loại nguồn tự động: Video ngắn (`instagram.com`, `youtube.com`, `youtu.be`, `tiktok.com`), IG Carousel (`/p/`), và Bài viết Web công khai (`https://`/`http://`, giới hạn body `2 MB`, timeout `15s`).
  - Chặn mọi host trỏ về loopback (`localhost`, `127.0.0.1`, `::1`), private LAN (`10.x`, `172.16-31.x`, `192.168.x`), và link-local/metadata (`169.254.x.x`) — **kiểm tra lại IP công khai trên từng hop redirect** (`AllowAutoRedirect = false`).
  - **Cookie Isolation**: **Chỉ** gửi cookie từ `cookies.txt` khi host khớp chính xác `instagram.com` hoặc subdomain `*.instagram.com` (tuyệt đối không gửi sang bài viết web hay domain khác).
- **Extension (Edge / Chrome MV3)**:
  - Floating Mini-Popup bọc trong **Shadow DOM** (`content.js`), gọi API qua Service Worker (`background.js`) để tránh Mixed Content / CSP của trang đích.
  - Không dùng `innerHTML` với dữ liệu động (luôn dùng `textContent` / DOM API an toàn chống XSS).
- **Error Handling & Log Hygiene**:
  - Validate chặt `action` (`CREATE` | `MERGE` | `SKIP`), `job_id`, `target_note`, độ dài tối đa của `url` / `title` / `content`.
  - HTTP `400` cho input sai, `404` khi không tìm thấy job/note.
  - HTTP `500` **chỉ trả thông báo thân thiện đã lọc** (không bao giờ trả raw stack trace, stderr của `yt-dlp`, đường dẫn máy host, đường dẫn `cookies.txt` hay `GEMINI_API_KEY`). Log chi tiết kỹ thuật chỉ ghi nội bộ ở local console (đã redact secret).
  - Luôn dọn file video tạm trên ổ cứng và file video upload trên Gemini trong khối `finally`.
- **Quy tắc đặt tên & ngôn ngữ**:
  - Docs/UI/thông báo lỗi: tiếng Việt ngắn gọn, giữ nguyên thuật ngữ kỹ thuật tiếng Anh (`Endpoint`, `DTO`, `Service`, `Payload`, `CORS`, `SSRF`, `Path Traversal`).
  - Tags trong YAML frontmatter: `kebab-case` chữ thường không dấu (2–5 tags/note).

## 3. Scope Boundaries

| Module / Task | Scope | Allowed Paths | Protected / Do-Not-Touch Paths |
| :--- | :--- | :--- | :--- |
| **Backend (`.NET 8 LTS`)** | Chuyển đổi từ Python nháp sang ASP.NET Core `net8.0` Minimal API | `backend/**` (giữ `backend/data/.gitkeep`) | Mọi Vault khác ngoài `<VAULT_PATH>` |
| **Extension (MV3)** | Floating Mini-Popup Shadow DOM, API proxy, phím tắt `Alt+S`, Diff View | `extension/**` | Giữ nguyên API contract `127.0.0.1:8765` |
| **KnowledgeVault** | Obsidian Vault riêng | `<VAULT_PATH>/<TARGET_FOLDER>/**` | Không lưu file kỹ thuật trong Vault |
| **Context Docs & Repo Config** | Tài liệu dự án & git hygiene | `documents/**`, `README.md`, `.gitignore` | Không commit `.env`, `cookies.txt`, `backend/data/*`, `appsettings.Development.json` |
