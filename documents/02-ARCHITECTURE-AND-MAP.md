# 02 — Architecture & Codebase Map

## 1. System Architecture & Data Flow
Mô hình **Localhost Service-Oriented Minimal API** (Backend ASP.NET Core `net8.0` + Edge/Chrome MV3 Floating Mini-Popup Client), không dùng database server ngoài hay Vector DB nặng.

```mermaid
flowchart LR
    EXT["Floating Mini-Popup (MV3 Shadow DOM, Alt+S)"] -->|"sendMessage"| BG["background.js (API Proxy + Badge)"]
    BG -->|"POST/GET /queue, /pending, /confirm"| API["ASP.NET Core net8.0 Minimal API (127.0.0.1:8765)"]
    API --> Q["AnalyzeQueueService (Channel<T> + BackgroundService)"]
    Q --> MEDIA["MediaService & WebContentService (yt-dlp / IG Carousel / Web + Anti-SSRF)"]
    MEDIA -->|"temp media (delete in finally) / clean text"| GEMINI["GeminiService (3.5 Flash Lite + embedding-001)"]
    Q --> VAULT_SVC["VaultSyncService"]
    VAULT_SVC <-->|"SHA-256 + embeddings + pending_jobs"| DB["SQLite (backend/data/cache.db)"]
    VAULT_SVC -->|"Backup trước MERGE"| BAK["backend/data/.backup/"]
    VAULT_SVC <-->|"Read / Atomic Write / Auto-Index"| VAULT["<VAULT_PATH>/Knowledge/*.md"]
```

## 2. Annotated Directory Tree

```text
reel-to-obsidian/
├── .gitignore                          # Chặn secret, *cookies.txt, data/*, bin/obj
├── AGENTS.md                           # Workspace rules cho Antigravity
├── README.md                           # Hướng dẫn cài đặt, cấu hình & chạy
├── documents/                          # Context Hub (/docs)
├── backend/                            # ASP.NET Core .NET 8 LTS (net8.0) Minimal API
│   ├── ReelToObsidian.Backend.csproj   # net8.0 + Microsoft.Data.Sqlite
│   ├── Program.cs                      # DI, strict CORS, optional X-Local-Token, Endpoints
│   ├── appsettings.json                # Config mặc định (placeholder, không chứa secret)
│   ├── appsettings.Development.example.json
│   ├── Properties/
│   │   └── launchSettings.json         # Profile Development tại http://127.0.0.1:8765
│   ├── Models/
│   │   └── Contracts.cs                # DTOs (snake_case), AppOptions, Queue & domain records
│   ├── Services/
│   │   ├── MediaService.cs             # Anti-SSRF, phân loại nguồn, yt-dlp CLI, scoped cookies
│   │   ├── WebContentService.cs        # Bài viết Web & IG Carousel (anti-SSRF trên mọi redirect)
│   │   ├── GeminiService.cs            # REST video/ảnh/text, Smart Tags, Auto Wikilinks, retry
│   │   ├── AnalyzeQueueService.cs      # Background Queue (Channel<T> + BackgroundService)
│   │   └── VaultSyncService.cs         # SQLite cache, cosine top-3, tag scan, backup, index sync
│   └── data/                           # Dữ liệu kỹ thuật (gitignored)
│       ├── .gitkeep
│       ├── cache.db                    # Tự sinh khi chạy server
│       └── .backup/                    # Bản gốc trước mỗi lần MERGE
└── extension/                          # Edge / Chrome Floating Mini-Popup Extension (MV3)
    ├── manifest.json                   # MV3 permissions: activeTab, tabs, scripting + Alt+S
    ├── background.js                   # Inject overlay, API proxy localhost:8765, badge đếm pending
    └── content.js                      # Shadow DOM UI, auto-fill URL + SPA watcher, Stepper, Diff View
```

### Obsidian Vault (ngoài repo)
```text
<VAULT_PATH>\
└── Knowledge\
    ├── Knowledge Index.md              # Tự động đồng bộ & gom nhóm theo subfolder giữa AUTO-INDEX markers
    ├── Tech-AI\                        # Ví dụ subfolder chủ đề tiếng Anh (1 cấp)
    ├── Design-UI\
    └── Cooking\
```

## 3. Key Entry Points & Commands

| Tác vụ | Lệnh (PowerShell) |
| :--- | :--- |
| Kiểm tra SDK đã cài | `dotnet --list-sdks` |
| Cài `yt-dlp` & `ffmpeg` | `winget install yt-dlp.yt-dlp; winget install Gyan.FFmpeg` |
| Cấu hình secret & CORS | `cd backend; dotnet user-secrets set "Gemini:ApiKey" "<KEY>"; dotnet user-secrets set "Cors:AllowedExtensionId" "<EXTENSION_ID>"` |
| Build Backend | `cd backend; dotnet build` |
| Chạy Backend | `cd backend; dotnet run` |
| Load Extension (Edge / Chrome) | `edge://extensions/` → Developer mode → Load unpacked → `extension/` |
| Verify Extension JSON/JS | `Get-Content extension\manifest.json -Raw \| ConvertFrom-Json \| Out-Null; node --check extension\background.js; node --check extension\content.js` |
