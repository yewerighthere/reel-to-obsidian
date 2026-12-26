# 04 — Features & APIs

## 1. API Contract Conventions
- **Base URL**: `http://127.0.0.1:8765` (bind loopback only, không expose ra `0.0.0.0`).
- **CORS & Auth**:
  - Khóa CORS về đúng `chrome-extension://<EXTENSION_ID>` (không dùng wildcard `*`).
  - Hỗ trợ tùy chọn header `X-Local-Token` (cấu hình qua `user-secrets`/env var) để chặn tiến trình/extension lạ trên máy gọi API cục bộ.
- **Content-Type**: `application/json; charset=utf-8` (JSON field names dùng `snake_case` để khớp tuyệt đối với Chrome Extension hiện tại).
- **Error Format**: `{ "detail": "<thông báo tiếng Việt đã lọc>" }` kèm HTTP status:
  - `400`: Input không hợp lệ (URL sai scheme / ngoài allowlist / trỏ IP nội bộ, thiếu `target_note` khi `MERGE`, `content` rỗng, path traversal).
  - `401`: Thiếu hoặc sai `X-Local-Token` (khi bật chế độ token).
  - `404`: Không tìm thấy `job_id` hoặc file `target_note`.
  - `500`: Lỗi hệ thống/ngoại vi đã lọc an toàn (**không** trả raw stack trace, stderr `yt-dlp`, đường dẫn host, đường dẫn `cookies.txt` hay secret).

### Chi tiết Payload Endpoints
- **`GET /health`** → `{ status, gemini_configured, video_model, embed_model, vault_exists, notes_dir_exists, cookies_exists, yt_dlp_available, indexed_notes, pending_count }`
- **`GET /pending`** → `{ items: PendingJobPayload[], count: number }`
- **`POST /queue`** (`202 Accepted`) → Body `{ "url": "..." }` đẩy vào hàng đợi nền (`AnalyzeQueueService`), hỗ trợ video ngắn, IG Carousel (`/p/`) và bài viết Web (qua anti-SSRF).
- **`GET /queue`** → `{ items: QueueJobSnapshot[], active_count, queued_count }` theo dõi tiến trình real-time (`queued` → `download` → `extract` → `embed` → `dedup` → `done`/`error`).
- **`POST /analyze`**
  - Request: `{ "url": "https://..." }` (validate allowlist domain + chặn SSRF; chỉ gửi `cookies.txt` khi host là `instagram.com` / `*.instagram.com`)
  - Response: `PendingJobPayload` (KHÔNG trả lại `url`/`reel_id`)
- **`POST /analyze/stream`** *(SSE `text/event-stream`)*
  - Request: `{ "url": "https://..." }`
  - Events: `stage` (`download` → `extract` → `embed` → `dedup`), `done` (`PendingJobPayload`), `error` (`{ stage, detail }`)
- **`POST /confirm`**
  - Request: `{ "job_id": "...", "action": "CREATE|MERGE|SKIP", "title"?: "...", "content"?: "...", "target_note"?: "...", "folder"?: "Tech-AI|Design-UI|Cooking|..." }`
  - Response: `{ status: "ok", action, saved_note?, backup_file?, message }` *(chỉ trả relative path `<Category>/<Note>.md` và tên file backup, không trả đường dẫn tuyệt đối ổ cứng)*

## 2. Feature & Endpoint Status Matrix

| Module / Feature | Endpoint / Screen | Status | Key Files | Notes |
| :--- | :--- | :--- | :--- | :--- |
| **Vault mới & Index** | `Knowledge Index.md` | ✅ Done | `<VAULT_PATH>/Knowledge/Knowledge Index.md` | Đã khởi tạo tách riêng khỏi các Vault khác |
| **Floating Mini-Popup UI** | `content.js` / `background.js` | ✅ Implemented (MV3) | `extension/manifest.json`, `extension/content.js`, `extension/background.js` | Shadow DOM overlay, auto-fill URL + SPA watcher, `Alt+S`, badge, Diff View |
| **Background Queue & Multi-Source** | `POST /queue`, `GET /queue` | ✅ Implemented (`.NET 8`) | `backend/Services/AnalyzeQueueService.cs`, `backend/Services/WebContentService.cs` | `Channel<T>` + `BackgroundService`, bài viết Web & IG Carousel, anti-SSRF |
| **Health Check** | `GET /health` | ✅ Implemented (`.NET 8`) | `backend/Program.cs` | Trả trạng thái server, Gemini key, Vault, cookies, `yt-dlp` |
| **List Pending Jobs** | `GET /pending` | ✅ Implemented (`.NET 8`) | `backend/Services/VaultSyncService.cs` | Đọc từ `pending_jobs` trong `cache.db` (pure knowledge) |
| **Analyze Video Pipeline** | `POST /analyze` | ✅ Implemented (`.NET 8`) | `backend/Services/MediaService.cs`, `backend/Services/GeminiService.cs` | Allowlist + anti-SSRF + scoped cookies + Gemini REST + dedup Top 3 |
| **Confirm / Override / Merge** | `POST /confirm` | ✅ Implemented (`.NET 8`) | `backend/Services/VaultSyncService.cs` | Atomic write + backup vào `backend/data/.backup/` trước khi `MERGE` |
| **System Prerequisites** | `yt-dlp`, `ffmpeg`, `cookies.txt`, `GEMINI_API_KEY` | ❌ Missing | Local machine | Chưa có `yt-dlp`/`ffmpeg` trên `PATH`; cần cấu hình secret/cookies để test E2E |
