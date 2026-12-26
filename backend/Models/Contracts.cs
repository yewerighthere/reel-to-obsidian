using System.Text.Json.Serialization;

namespace ReelToObsidian.Backend.Models;

public sealed class AppOptions
{
    public GeminiOptions Gemini { get; init; } = new();
    public VaultOptions Vault { get; init; } = new();
    public MediaOptions Media { get; init; } = new();
    public StorageOptions Storage { get; init; } = new();
    public CorsOptions Cors { get; init; } = new();
    public SecurityOptions Security { get; init; } = new();
}

public sealed class GeminiOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string VideoModel { get; set; } = "gemini-3.5-flash-lite";
    public string EmbedModel { get; set; } = "gemini-embedding-001";
    public int EmbedDimension { get; set; } = 768;
}

public sealed class VaultOptions
{
    public string Path { get; set; } = string.Empty;
    public string TargetFolder { get; set; } = "Knowledge";
}

public sealed class MediaOptions
{
    public string YtDlpPath { get; set; } = "yt-dlp";
    public string CookiesPath { get; set; } = "cookies.txt";
    public string[] AllowedHosts { get; set; } =
    [
        "instagram.com",
        "www.instagram.com",
        "youtube.com",
        "www.youtube.com",
        "m.youtube.com",
        "youtu.be",
        "tiktok.com",
        "www.tiktok.com",
        "vm.tiktok.com"
    ];
}

public sealed class StorageOptions
{
    public string DataDir { get; set; } = "data";
    public int SimilarityTopK { get; set; } = 3;
}

public sealed class CorsOptions
{
    public string AllowedExtensionId { get; set; } = string.Empty;
}

public sealed class SecurityOptions
{
    public string LocalToken { get; set; } = string.Empty;
}

// --- API Request / Response DTOs (snake_case to match Chrome Extension contract) ---

public sealed record AnalyzeRequest(
    [property: JsonPropertyName("url")] string? Url
);

public sealed record ConfirmRequest(
    [property: JsonPropertyName("job_id")] string? JobId,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("title")] string? Title = null,
    [property: JsonPropertyName("content")] string? Content = null,
    [property: JsonPropertyName("target_note")] string? TargetNote = null,
    [property: JsonPropertyName("folder")] string? Folder = null
);

public sealed record ErrorResponse(
    [property: JsonPropertyName("detail")] string Detail
);

public sealed record HealthResponse(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("gemini_configured")] bool GeminiConfigured,
    [property: JsonPropertyName("video_model")] string VideoModel,
    [property: JsonPropertyName("embed_model")] string EmbedModel,
    [property: JsonPropertyName("vault_exists")] bool VaultExists,
    [property: JsonPropertyName("notes_dir_exists")] bool NotesDirExists,
    [property: JsonPropertyName("cookies_exists")] bool CookiesExists,
    [property: JsonPropertyName("yt_dlp_available")] bool YtDlpAvailable,
    [property: JsonPropertyName("indexed_notes")] int IndexedNotes,
    [property: JsonPropertyName("pending_count")] int PendingCount
);

public sealed record PendingListResponse(
    [property: JsonPropertyName("items")] List<PendingJobPayload> Items,
    [property: JsonPropertyName("count")] int Count
);

public sealed record SimilarityMatchDto(
    [property: JsonPropertyName("note_name")] string NoteName,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("score")] double Score
);

public sealed record PendingJobPayload(
    [property: JsonPropertyName("job_id")] string JobId,
    [property: JsonPropertyName("suggested_action")] string SuggestedAction,
    [property: JsonPropertyName("target_note")] string? TargetNote,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("tags")] List<string> Tags,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("candidate_title")] string CandidateTitle,
    [property: JsonPropertyName("candidate_content")] string CandidateContent,
    [property: JsonPropertyName("matches")] List<SimilarityMatchDto> Matches,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("original_content")] string? OriginalContent = null,
    [property: JsonPropertyName("folder")] string? Folder = null,
    [property: JsonPropertyName("existing_folders")] List<string>? ExistingFolders = null
);

public sealed record ConfirmResponse(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("saved_note")] string? SavedNote,
    [property: JsonPropertyName("backup_file")] string? BackupFile,
    [property: JsonPropertyName("message")] string Message
);

public enum SourceKind
{
    Video,
    InstagramPost,
    WebArticle
}

public sealed record QueueJobSnapshot(
    [property: JsonPropertyName("queue_id")] string QueueId,
    [property: JsonPropertyName("source_kind")] string SourceKind,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("job_id")] string? JobId,
    [property: JsonPropertyName("error_detail")] string? ErrorDetail,
    [property: JsonPropertyName("created_at")] string CreatedAt,
    [property: JsonPropertyName("updated_at")] string UpdatedAt
);

public sealed record QueueEnqueueResponse(
    [property: JsonPropertyName("queue_id")] string QueueId,
    [property: JsonPropertyName("source_kind")] string SourceKind,
    [property: JsonPropertyName("stage")] string Stage,
    [property: JsonPropertyName("message")] string Message
);

public sealed record QueueListResponse(
    [property: JsonPropertyName("items")] List<QueueJobSnapshot> Items,
    [property: JsonPropertyName("active_count")] int ActiveCount,
    [property: JsonPropertyName("queued_count")] int QueuedCount
);

// --- Internal Domain Records ---

public sealed record KnowledgeSection(
    [property: JsonPropertyName("heading")] string? Heading,
    [property: JsonPropertyName("items")] List<string> Items
);

public sealed record ExtractedKnowledge(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("category")] string? Category,
    [property: JsonPropertyName("tags")] List<string> Tags,
    [property: JsonPropertyName("tldr")] string Tldr,
    [property: JsonPropertyName("sections")] List<KnowledgeSection> Sections
);

public sealed record CandidateNote(
    string Title,
    string Category,
    List<string> Tags,
    string Tldr,
    List<KnowledgeSection> Sections,
    string Markdown
);

public sealed record SimilarityMatch(
    string NoteName,
    string Title,
    double Score,
    string Content
);

public sealed record DedupDecision(
    [property: JsonPropertyName("suggested_action")] string SuggestedAction,
    [property: JsonPropertyName("target_note")] string? TargetNote,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("final_title")] string FinalTitle,
    [property: JsonPropertyName("final_tags")] List<string> FinalTags,
    [property: JsonPropertyName("merged_markdown")] string? MergedMarkdown
);

public sealed record ResolvedDedup(
    string SuggestedAction,
    string? TargetNote,
    string Reason,
    string FinalTitle,
    List<string> FinalTags,
    string Content
);
