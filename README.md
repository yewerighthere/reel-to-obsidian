# reel-to-obsidian

[![.NET 8](https://img.shields.io/badge/.NET-8%20LTS-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Manifest V3](https://img.shields.io/badge/Extension-Manifest%20V3-4285F4?logo=googlechrome&logoColor=white)](https://developer.chrome.com/docs/extensions/mv3/intro/)
[![Obsidian](https://img.shields.io/badge/Obsidian-Local--First-7C3AED?logo=obsidian&logoColor=white)](https://obsidian.md/)
[![BYOK](https://img.shields.io/badge/Model-Gemini%20BYOK-1A73E8?logo=googlegemini&logoColor=white)](https://aistudio.google.com/)

A **local-first, Bring-Your-Own-Key (BYOK)** browser extension and lightweight `.NET 8` backend that turns **Instagram Reels, Instagram Carousels, YouTube Shorts, TikTok videos, and Web Articles** into clean, deduplicated, auto-categorized **Obsidian Markdown notes** — with zero social metadata clutter.

---

## Why Local-First (BYOK)?

- **Zero server cost & full privacy**: Notes, SQLite embeddings, and optional Instagram cookies never leave your machine.
- **Native Obsidian workflow**: Writes atomic Markdown directly into your local Vault with `[[Wikilinks]]`, YAML `tags`, callouts, and an auto-maintained `Knowledge Index.md`.
- **Pure knowledge only**: Strips source URLs, `reel_id`, creator handles, and social CTAs — keeping only structured, actionable knowledge.

## Key Features

- **Floating Mini-Popup (MV3 Shadow DOM)**: Open on any page with toolbar click or `Alt+S`. Auto-fills the active URL (tracks SPA Reel scrolling), stays open while you browse, draggable & collapsible, with a pending review badge.
- **Background Queue**: Enqueue multiple videos/articles while scrolling (`POST /queue`) with a live 5-step progress tracker.
- **Multimodal & Multi-Source Extraction**: Supports short videos (`yt-dlp` + Gemini Files API), Instagram image carousels (`/p/`), and public web articles.
- **Semantic Deduplication & Safe Merge**: Incremental SHA-256 + SQLite embedding cache (`gemini-embedding-001`) finds the Top 3 similar notes, proposes `CREATE` / `MERGE` / `SKIP`, renders a **Before/After Diff View**, and backs up the original note before any `MERGE`.
- **Smart Organization**: Auto-categorizes notes into 1-level English subfolders (`Tech-AI/`, `Design-UI/`, `Cooking/`, `Productivity/`, ...), reuses existing Vault tags/folders, appends `## Liên quan` `[[Wikilinks]]` for Obsidian Graph View, and groups `Knowledge Index.md`.

## Architecture

```mermaid
flowchart LR
    EXT["Floating Mini-Popup (MV3 Shadow DOM, Alt+S)"] -->|"sendMessage"| BG["background.js (API Proxy + Badge)"]
    BG -->|"127.0.0.1:8765"| API["ASP.NET Core .NET 8 Minimal API"]
    API --> Q["AnalyzeQueueService (Channel + BackgroundService)"]
    Q --> INGEST["MediaService & WebContentService (yt-dlp / Carousel / Web)"]
    INGEST --> AI["Gemini REST API (3.5 Flash Lite + embedding-001)"]
    Q --> VAULT["VaultSyncService (SQLite cache + .backup + Obsidian Vault)"]
```

## Quick Start

### 1. Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- `yt-dlp` and `ffmpeg` on `PATH` (Windows example):
  ```powershell
  winget install yt-dlp.yt-dlp
  winget install Gyan.FFmpeg
  ```
- A free or paid [Google Gemini API Key](https://aistudio.google.com/)
- [Obsidian](https://obsidian.md/) with a dedicated Vault folder (e.g. `<USER_HOME>\Documents\KnowledgeVault`)

### 2. Load the Extension (Edge / Chrome)
1. Open `edge://extensions/` (or `chrome://extensions/`) and enable **Developer mode**.
2. Click **Load unpacked** and select the `extension/` folder.
3. Copy the generated **Extension ID** for the next step.

### 3. Configure Secrets (BYOK) & Run Backend
Store your local settings via `dotnet user-secrets` (never committed to Git):

```powershell
cd backend
dotnet user-secrets set "Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>"
dotnet user-secrets set "Vault:Path" "<USER_HOME>\Documents\KnowledgeVault"
dotnet user-secrets set "Cors:AllowedExtensionId" "<YOUR_EXTENSION_ID>"
dotnet run
```

*(Optional — for login-gated Instagram Reels/Carousels)*: Export Netscape-format cookies for `instagram.com` only (e.g. via *Get cookies.txt LOCALLY*, preferably using a secondary account) to `backend/cookies.txt` (or set `Media:CookiesPath` in `user-secrets`).

Press **`Alt+S`** on any Reel, Short, TikTok, or web article, click **Ghi chú video vào Obsidian**, review/edit/diff the draft, and confirm.

## API Overview (`http://127.0.0.1:8765`)

| Endpoint | Purpose |
| :--- | :--- |
| `GET /health` | Server status, API key, Vault, `yt-dlp`, cookies, indexed & pending counts |
| `POST /queue` | Validate URL (anti-SSRF) and enqueue background processing (`202 Accepted`) |
| `GET /queue` | Live stage status for queued/active jobs (`queued` → `download` → `extract` → `embed` → `dedup` → `done`) |
| `GET /pending` | Pure-knowledge drafts awaiting approval (includes `original_content`, `folder`, `existing_folders`) |
| `POST /analyze` | Synchronous single-URL analysis |
| `POST /analyze/stream` | Real-time SSE (`text/event-stream`) single-URL analysis |
| `POST /confirm` | Apply `CREATE` / `MERGE` (with backup) / `SKIP` and sync `Knowledge Index.md` |

## Security & Privacy Guardrails

- **Loopback only**: Binds strictly to `127.0.0.1:8765` (never `0.0.0.0`).
- **Strict CORS**: Locked to `chrome-extension://<EXTENSION_ID>` (no wildcards); optional `X-Local-Token` header guard supported.
- **Anti-SSRF & Scoped Cookies**: Blocks loopback, private LAN, link-local, and internal IPv6 targets across every redirect hop; Instagram cookies are **only** sent to `instagram.com` / `*.instagram.com`.
- **Safe File I/O**: Prevents path traversal, enforces 1-level subfolders, uses atomic writes, backs up before `MERGE` into `backend/data/.backup/` (outside the Vault), and deletes temporary media + uploaded Gemini files in `finally`.

## Project Structure

```text
reel-to-obsidian/
├── backend/                # ASP.NET Core .NET 8 LTS Minimal API + SQLite cache
│   ├── Models/Contracts.cs
│   ├── Services/           # Media, WebContent, Gemini, AnalyzeQueue, VaultSync
│   └── Program.cs
├── extension/              # Edge / Chrome MV3 Floating Mini-Popup (Shadow DOM)
│   ├── manifest.json
│   ├── background.js
│   └── content.js
├── documents/              # Architecture, schema, API & progress docs
└── AGENTS.md               # Workspace engineering & security rules
```
