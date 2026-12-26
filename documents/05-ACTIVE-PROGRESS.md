# 05 — Active Progress

> Live Memory Bank cập nhật theo từng cột mốc.

## 1. Completed Milestones
- **MVP Core**: ASP.NET Core `.NET 8 LTS` (`net8.0`) Minimal API, SQLite embedding cache (`backend/data/cache.db`), backup trước `MERGE`, tự động cập nhật `Knowledge Index.md`, pure knowledge only, Vault tách biệt.
- **Security Hardening (`/sec`)**: Khóa CORS theo `chrome-extension://<EXTENSION_ID>`, bind loopback `127.0.0.1`, chống SSRF (cả qua redirect), scoped `cookies.txt` chỉ cho `instagram.com`, lọc an toàn lỗi `500`, `*_cookies.txt` trong `.gitignore`.
- **Markdown & AI Intelligence**: `gemini-3.5-flash-lite` + `gemini-embedding-001`, 100% tiếng Việt có dấu (UTF-8), callout `> [!summary] TL;DR`, chia nhóm `###`, **Smart Tag Taxonomy** (tái sử dụng tag Vault khi khớp chủ đề), **Auto `[[Wikilinks]]`** (`## Liên quan` cho Obsidian Graph View), `original_content` cho Merge Diff, auto-retry khi lỗi tạm thời `429`/`500`/`503`.
- **Background Queue & Multi-Source**: `AnalyzeQueueService` (`Channel<T>` + `BackgroundService`) với `POST /queue` (`202`) & `GET /queue`; hỗ trợ thêm **Bài viết Web** và **Instagram Carousel (`/p/`)**.
- **Floating Mini-Popup Extension (MV3)**: Thay Side Panel bằng hộp nổi **Shadow DOM** (`content.js`) + API proxy (`background.js`), tự điền URL & theo dõi đổi URL SPA trên Reels, nút `"Ghi chú video vào Obsidian"`, phím tắt **`Alt+S`**, badge đếm số chờ duyệt, Stepper 5 bước real-time, và **Diff View (Trước/Sau)** khi `MERGE`.
- **Verified E2E**: Đã test thật 2 Instagram Reels (tạo 2 note có dấu chuẩn trong `KnowledgeVault`), test `POST /queue` + `GET /queue` với bài viết Web, test Anti-SSRF (`400`), và test strict CORS.

## 2. Current Active Focus
- Hoàn tất toàn bộ kế hoạch nâng cấp `implementation_plan.md` qua 3 nhánh feature (`feat/smart-tags-wikilinks-diff`, `feat/background-queue-and-web-sources`, `feat/floating-overlay-extension`), merge sạch về `main` và push GitHub.

## 3. Known Gaps & Blockers

| Priority | Item | Chi tiết |
| :--- | :--- | :--- |
| **P2** | Lưu ý vòng đời `.NET 8` | Đang dùng `net8.0` theo lựa chọn của user cho MVP localhost (cân nhắc nâng `net10.0` nếu mở rộng ngoài localhost). |
| **P2** | Instagram Carousel (`/p/`) phụ thuộc cấu trúc HTML IG | Nếu IG đổi HTML/chặn tải ảnh bài viết cụ thể, backend trả thông báo lỗi tiếng Việt thân thiện đã lọc. |

## 4. Next Steps
1. Reload Extension trên `edge://extensions/` để kích hoạt Floating Mini-Popup (`Alt+S`).
2. Chạy `cd backend; dotnet run` và trải nghiệm gửi hàng loạt Reels/bài viết vào hàng đợi nền ngay trong lúc lướt.
