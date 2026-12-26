# 02 — Architecture & Codebase Map

## 1. System Architecture & Data Flow
Mô hình **Localhost Service-Oriented Minimal API** (Backend ASP.NET Core `net8.0` + Chrome MV3 Side Panel Client), không dùng database server ngoài hay Vector DB nặng.

```mermaid
flowchart LR
    EXT["Chrome Side Panel (MV3)"] -->|"POST /analyze {url}"| API["ASP.NET Core net8.0 Minimal API (127.0.0.1:8765)"]
    API --> MEDIA["MediaService (yt-dlp CLI + domain allowlist + scoped cookies)"]
    MEDIA -->|"temp .mp4 (delete in finally)"| GEMINI["GeminiService (HttpClient REST API)"]
    GEMINI -->|"Files API upload -> generateContent -> delete"| EXT_AI["Gemini API (3.5 Flash Lite + embedding-001)"]
    API --> VAULT_SVC["VaultSyncService"]
    VAULT_SVC <-->|"SHA-256 + embeddings + pending_jobs"| DB["SQLite (backend/data/cache.db)"]
    VAULT_SVC -->|"Backup trước MERGE"| BAK["backend/data/.backup/"]
    VAULT_SVC <-->|"Read / Atomic Write / Auto-Index"| VAULT["<VAULT_PATH>/Knowledge/*.md"]
    EXT -->|"GET /pending & POST /confirm"| API
```

## 2. Annotated Directory Tree

```text
reel-to-obsidian/
├── .gitignore                          # Chặn secret, cookies, data, bin/obj
├── AGENTS.md                           # Workspace rules cho Antigravity
├── README.md                           # Hướng dẫn cài đặt, cấu hình & chạy
├── documents/                          # Context Hub (/docs)
├── backend/                            # ASP.NET Core .NET 8 LTS (net8.0) Minimal API
│   ├── ReelToObsidian.Backend.csproj   # net8.0 + Microsoft.Data.Sqlite
│   ├── Program.cs                      # DI, strict CORS, optional X-Local-Token, 4 endpoints
│   ├── appsettings.json                # Config mặc định (placeholder, không chứa secret)
│   ├── appsettings.Development.example.json
│   ├── Models/
│   │   └── Contracts.cs                # DTOs (snake_case), AppOptions, domain records
│   ├── Services/
│   │   ├── MediaService.cs             # Allowlist URL, anti-SSRF, yt-dlp CLI, scoped cookies
│   │   ├── GeminiService.cs            # REST upload/generate/embed/dedup/delete
│   │   └── VaultSyncService.cs         # SQLite cache, cosine top-3, backup, index sync
│   └── data/                           # Dữ liệu kỹ thuật (gitignored)
│       ├── .gitkeep
│       ├── cache.db                    # Tự sinh khi chạy server
│       └── .backup/                    # Bản gốc trước mỗi lần MERGE
└── extension/                          # Chrome Side Panel Extension (MV3)
    ├── manifest.json                   # MV3 permissions: sidePanel, activeTab, tabs
    ├── background.js                   # openPanelOnActionClick = true
    ├── sidepanel.html                  # UI Side Panel
    ├── sidepanel.js                    # Safe DOM rendering + fetch 127.0.0.1:8765
    └── styles.css                      # Styling compact cho Side Panel
```

### Obsidian Vault (ngoài repo)
```text
<VAULT_PATH>\
└── Knowledge\
    └── Knowledge Index.md              # Tự động đồng bộ giữa AUTO-INDEX markers
```

## 3. Key Entry Points & Commands

| Tác vụ | Lệnh (PowerShell) |
| :--- | :--- |
| Kiểm tra SDK đã cài | `dotnet --list-sdks` |
| Cài `yt-dlp` & `ffmpeg` *(nếu chưa có)* | `winget install yt-dlp.yt-dlp; winget install Gyan.FFmpeg` |
| Set API key an toàn | `cd backend; dotnet user-secrets set "Gemini:ApiKey" "<KEY>"` |
| Khóa CORS theo Extension ID | `cd backend; dotnet user-secrets set "Cors:AllowedExtensionId" "<EXTENSION_ID>"` |
| Restore & Build | `cd backend; dotnet restore; dotnet build` |
| Chạy Backend | `cd backend; dotnet run --urls http://127.0.0.1:8765` |
| Load Extension | `chrome://extensions/` → Developer mode → Load unpacked → `extension/` |
| Verify Extension JSON/JS | `Get-Content extension\manifest.json -Raw \| ConvertFrom-Json \| Out-Null; node --check extension\background.js; node --check extension\sidepanel.js` |
