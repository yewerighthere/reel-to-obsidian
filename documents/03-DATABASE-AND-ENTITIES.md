# 03 — Database & Entities

## 1. Storage Engine & Setup
- **Database engine**: **SQLite** file cục bộ tại `backend/data/cache.db` (tuyệt đối **không** đặt trong Vault).
- **Driver mục tiêu (`.NET 8 LTS`)**: `Microsoft.Data.Sqlite` (raw parameterized SQL, chống SQL Injection, không dùng EF Core/migrations nặng nề).
- **Khởi tạo schema**: `CREATE TABLE IF NOT EXISTS` tự chạy khi `VaultSyncService` khởi tạo.
- **Backup storage**: Local files tại `backend/data/.backup/<stem>_<yyyyMMdd_HHmmss_ffffff>.md` (copy trước mỗi lần `MERGE`).

## 2. SQLite Schema (`cache.db`)

```mermaid
erDiagram
    NOTE_EMBEDDINGS {
        TEXT note_name PK
        TEXT content_hash
        TEXT embedding_json
        TEXT updated_at
    }
    PENDING_JOBS {
        TEXT job_id PK
        TEXT payload_json
        TEXT created_at
    }
```

| Table | Key Columns & Types | Constraints / Purpose | Planned Source |
| :--- | :--- | :--- | :--- |
| `note_embeddings` | `note_name TEXT PK`, `content_hash TEXT NOT NULL`, `embedding_json TEXT NOT NULL`, `updated_at TEXT NOT NULL` | Cache SHA-256 + vector embedding (`float[768]`) cho từng file `.md` trong `Knowledge/` (trừ `Knowledge Index.md`). Xóa record mồ côi khi note bị xóa khỏi Vault. | `backend/Services/VaultSyncService.cs` |
| `pending_jobs` | `job_id TEXT PK`, `payload_json TEXT NOT NULL`, `created_at TEXT NOT NULL` | Lưu bản nháp chờ duyệt để restart backend không mất preview. **Pure knowledge only**: không chứa `url`, `reel_id` hay metadata IG. | `backend/Services/VaultSyncService.cs` |

## 3. Domain DTOs & Pure Markdown Format

### Implemented DTOs (`backend/Models/Contracts.cs`)
- `AnalyzeRequest`: `{ url: string }`
- `ConfirmRequest`: `{ job_id: string, action: "CREATE" | "MERGE" | "SKIP", title?: string, content?: string, target_note?: string, folder?: string }`
- `SourceKind`: `Video` | `InstagramPost` | `WebArticle`
- `QueueJobSnapshot`: `{ queue_id, source_kind, stage, message, job_id?, error_detail?, created_at, updated_at }`
- `ExtractedKnowledge`: `{ title, category, tags[], tldr, sections: [{ heading, items[] }] }`
- `DedupDecision`: `{ suggested_action, target_note?, reason, final_title, final_tags[], merged_markdown? }`
- `SimilarityMatch`: `{ note_name, title, score }` *(dùng relative path dạng `<Category>/<Title>.md`)*
- `PendingJobPayload`: `{ job_id, suggested_action, target_note?, reason, title, tags[], content, candidate_title, candidate_content, matches[], created_at, original_content?, folder?, existing_folders? }`

### Enum / Action Lifecycle
- `suggested_action` / `action`:
  - `CREATE`: tạo file `.md` mới (nếu trùng tên thì thêm hậu tố `(2)`, `(3)`...).
  - `MERGE`: backup file gốc vào `backend/data/.backup/` → ghi đè atomic file đích.
  - `SKIP`: không thay đổi Vault, xóa job khỏi `pending_jobs`.

### Chuẩn Note Markdown trong `<VAULT_PATH>/Knowledge/`
```markdown
---
tags:
  - tag-mot
  - tag-hai
---

# Tiêu đề kiến thức tiếng Việt có dấu

> [!summary] TL;DR
> Tóm tắt 1–2 câu tiếng Việt có dấu súc tích.

## Điểm chính / Các bước

### Nhóm chủ đề (nếu có nhiều nhóm)
- **Tên mục / Bước 1**: Mô tả ngắn gọn, rõ ràng.
- **Tên mục / Bước 2**: Mô tả ngắn gọn, rõ ràng.

## Liên quan
- [[Ghi chú liên quan nếu độ tương đồng >= 0.75]]
```

### Quy tắc toàn vẹn dữ liệu
- **Không** có trường `source`, `url`, `reel_id`, `author`, `created_from` trong frontmatter hoặc nội dung note.
- Tên file `Knowledge Index.md` được bảo vệ, không thể bị ghi đè qua `merge_note`.
- Danh sách tự động trong `Knowledge Index.md` chỉ được thay thế bên trong cặp marker `<!-- AUTO-INDEX:START -->` … `<!-- AUTO-INDEX:END -->`.
