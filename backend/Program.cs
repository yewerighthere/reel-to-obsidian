using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReelToObsidian.Backend.Models;
using ReelToObsidian.Backend.Services;

var builder = WebApplication.CreateBuilder(args);

var appOptions = builder.Configuration.Get<AppOptions>() ?? new AppOptions();
builder.Services.AddSingleton(appOptions);
builder.Services.AddSingleton(appOptions.Gemini);
builder.Services.AddSingleton(appOptions.Vault);
builder.Services.AddSingleton(appOptions.Media);
builder.Services.AddSingleton(appOptions.Storage);
builder.Services.AddSingleton(appOptions.Cors);
builder.Services.AddSingleton(appOptions.Security);

builder.Services.AddSingleton<MediaService>();
builder.Services.AddSingleton<VaultSyncService>();
builder.Services.AddHttpClient<GeminiService>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(4);
});

const string CorsPolicyName = "ExtensionOnly";
var allowedExtensionId = appOptions.Cors.AllowedExtensionId.Trim();
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        if (!string.IsNullOrWhiteSpace(allowedExtensionId) && !allowedExtensionId.StartsWith('<'))
        {
            policy
                .WithOrigins($"chrome-extension://{allowedExtensionId}")
                .WithMethods("GET", "POST", "OPTIONS")
                .WithHeaders("Content-Type", "X-Local-Token");
        }
    });
});

// Bind loopback only by default (never 0.0.0.0).
if (string.IsNullOrWhiteSpace(builder.Configuration["ASPNETCORE_URLS"]) &&
    string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://127.0.0.1:8765");
}

var app = builder.Build();
app.UseCors(CorsPolicyName);

// Optional local header token check (skip /health and OPTIONS preflight).
app.Use(async (context, next) =>
{
    var expectedToken = appOptions.Security.LocalToken.Trim();
    if (!string.IsNullOrEmpty(expectedToken) &&
        !HttpMethods.IsOptions(context.Request.Method) &&
        !context.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase))
    {
        var providedToken = context.Request.Headers["X-Local-Token"].ToString();
        var expectedBytes = Encoding.UTF8.GetBytes(expectedToken);
        var providedBytes = Encoding.UTF8.GetBytes(providedToken);
        if (providedBytes.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("Thiếu hoặc sai X-Local-Token."));
            return;
        }
    }

    await next();
});

const int MaxTitleLength = 200;
const int MaxContentLength = 200_000;

app.MapGet("/health", (
    GeminiService gemini,
    GeminiOptions geminiOptions,
    MediaService media,
    VaultSyncService vault) =>
{
    return Results.Ok(new HealthResponse(
        Status: "ok",
        GeminiConfigured: gemini.IsConfigured(),
        VideoModel: geminiOptions.VideoModel,
        EmbedModel: geminiOptions.EmbedModel,
        VaultExists: vault.VaultExists(),
        NotesDirExists: vault.NotesDirExists(),
        CookiesExists: media.CookiesFileExists(),
        YtDlpAvailable: media.IsYtDlpAvailable(),
        IndexedNotes: vault.CountIndexedNotes(),
        PendingCount: vault.CountPendingJobs()
    ));
});

app.MapGet("/pending", (VaultSyncService vault) =>
{
    var items = vault.ListPendingJobs();
    return Results.Ok(new PendingListResponse(items, items.Count));
});

static async Task<PendingJobPayload> RunAnalyzePipelineAsync(
    Uri validatedUri,
    MediaService media,
    GeminiService gemini,
    VaultSyncService vault,
    StorageOptions storageOptions,
    Func<string, string, Task>? onStage,
    CancellationToken ct)
{
    async Task NotifyAsync(string stage, string message)
    {
        if (onStage is not null)
        {
            await onStage(stage, message);
        }
    }

    var existingTags = vault.GetExistingTags();

    // 1. Download temp video and guarantee local deletion in finally (using block).
    await NotifyAsync("download", "Đang tải video tạm (yt-dlp)...");
    CandidateNote candidate;
    using (var videoSession = await media.DownloadTempVideoAsync(validatedUri, ct))
    {
        // 2. Upload & extract pure Vietnamese knowledge via Gemini (reusing Vault tags).
        await NotifyAsync("extract", "Đang upload & trích xuất kiến thức bằng Gemini...");
        candidate = await gemini.ExtractKnowledgeFromVideoAsync(videoSession.VideoFilePath, existingTags, ct);
    }

    // 3. Sync Vault embeddings incrementally & find Top-K similar notes.
    await NotifyAsync("embed", "Đang đồng bộ embedding & so khớp Top 3 trong Vault...");
    await vault.SyncEmbeddingsAsync(gemini.ComputeEmbeddingAsync, ct);
    var candidateEmbedding = await gemini.ComputeEmbeddingAsync(candidate.Markdown, ct);
    var topMatches = await vault.FindTopSimilarAsync(candidateEmbedding, storageOptions.SimilarityTopK, ct);

    // 4. Ask Gemini to recommend CREATE / MERGE / SKIP (+ merged markdown when MERGE).
    await NotifyAsync("dedup", "Đang đánh giá trùng lặp (CREATE / MERGE / SKIP)...");
    var decision = await gemini.DecideDedupActionAsync(candidate, topMatches, existingTags, ct);

    var candidateWithLinks = GeminiService.AppendRelatedWikilinks(candidate.Markdown, topMatches, null);
    var finalContent = decision.SuggestedAction == "MERGE"
        ? GeminiService.AppendRelatedWikilinks(decision.Content, topMatches, decision.TargetNote)
        : candidateWithLinks;

    var originalContent = !string.IsNullOrWhiteSpace(decision.TargetNote)
        ? topMatches.FirstOrDefault(m => string.Equals(m.NoteName, decision.TargetNote, StringComparison.OrdinalIgnoreCase))?.Content
        : topMatches.FirstOrDefault()?.Content;

    // 5. Persist pure knowledge preview only (NO source URL or reel_id).
    var jobId = Guid.NewGuid().ToString();
    var payload = new PendingJobPayload(
        JobId: jobId,
        SuggestedAction: decision.SuggestedAction,
        TargetNote: decision.TargetNote,
        Reason: decision.Reason,
        Title: decision.FinalTitle,
        Tags: decision.FinalTags,
        Content: finalContent,
        CandidateTitle: candidate.Title,
        CandidateContent: candidateWithLinks,
        Matches: topMatches.Select(m => new SimilarityMatchDto(m.NoteName, m.Title, m.Score)).ToList(),
        CreatedAt: DateTimeOffset.UtcNow.ToString("O"),
        OriginalContent: originalContent
    );

    vault.SavePendingJob(payload);
    return payload;
}

app.MapPost("/analyze", async (
    AnalyzeRequest req,
    MediaService media,
    GeminiService gemini,
    VaultSyncService vault,
    StorageOptions storageOptions,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    Uri validatedUri;
    try
    {
        validatedUri = await media.ValidateVideoUrlAsync(req.Url, ct);
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new ErrorResponse(ex.Message));
    }

    if (!gemini.IsConfigured())
    {
        return Results.Json(
            new ErrorResponse("Chưa cấu hình Gemini API key (user-secrets hoặc biến môi trường GEMINI_API_KEY)."),
            statusCode: StatusCodes.Status500InternalServerError);
    }

    if (!media.IsYtDlpAvailable())
    {
        return Results.Json(
            new ErrorResponse("Chưa tìm thấy yt-dlp trên PATH. Hãy cài yt-dlp và ffmpeg trước khi phân tích video."),
            statusCode: StatusCodes.Status500InternalServerError);
    }

    try
    {
        var payload = await RunAnalyzePipelineAsync(validatedUri, media, gemini, vault, storageOptions, null, ct);
        return Results.Ok(payload);
    }
    catch (InvalidOperationException ex)
    {
        logger.LogWarning("Analyze failed with controlled error: {Message}", ex.Message);
        return Results.Json(new ErrorResponse(ex.Message), statusCode: StatusCodes.Status500InternalServerError);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unexpected error during /analyze.");
        return Results.Json(
            new ErrorResponse("Phân tích video thất bại do lỗi hệ thống nội bộ."),
            statusCode: StatusCodes.Status500InternalServerError);
    }
});

app.MapPost("/analyze/stream", async (
    HttpContext httpContext,
    AnalyzeRequest req,
    MediaService media,
    GeminiService gemini,
    VaultSyncService vault,
    StorageOptions storageOptions,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    Uri validatedUri;
    try
    {
        validatedUri = await media.ValidateVideoUrlAsync(req.Url, ct);
    }
    catch (ArgumentException ex)
    {
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        await httpContext.Response.WriteAsJsonAsync(new ErrorResponse(ex.Message), ct);
        return;
    }

    if (!gemini.IsConfigured())
    {
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(
            new ErrorResponse("Chưa cấu hình Gemini API key (user-secrets hoặc biến môi trường GEMINI_API_KEY)."),
            ct);
        return;
    }

    if (!media.IsYtDlpAvailable())
    {
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(
            new ErrorResponse("Chưa tìm thấy yt-dlp trên PATH. Hãy cài yt-dlp và ffmpeg trước khi phân tích video."),
            ct);
        return;
    }

    httpContext.Response.StatusCode = StatusCodes.Status200OK;
    httpContext.Response.Headers.ContentType = "text/event-stream; charset=utf-8";
    httpContext.Response.Headers.CacheControl = "no-cache";
    httpContext.Response.Headers["X-Accel-Buffering"] = "no";

    async Task WriteSseAsync(string eventName, object data)
    {
        var json = JsonSerializer.Serialize(data);
        await httpContext.Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", ct);
        await httpContext.Response.Body.FlushAsync(ct);
    }

    var currentStage = "download";
    try
    {
        var payload = await RunAnalyzePipelineAsync(
            validatedUri,
            media,
            gemini,
            vault,
            storageOptions,
            async (stage, message) =>
            {
                currentStage = stage;
                await WriteSseAsync("stage", new { stage, message });
            },
            ct);

        await WriteSseAsync("done", payload);
    }
    catch (OperationCanceledException)
    {
        // Client disconnected
    }
    catch (InvalidOperationException ex)
    {
        logger.LogWarning("Analyze stream failed at stage {Stage}: {Message}", currentStage, ex.Message);
        await WriteSseAsync("error", new { stage = currentStage, detail = ex.Message });
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unexpected error during /analyze/stream at stage {Stage}.", currentStage);
        await WriteSseAsync("error", new { stage = currentStage, detail = "Phân tích video thất bại do lỗi hệ thống nội bộ." });
    }
});

app.MapPost("/confirm", async (
    ConfirmRequest req,
    GeminiService gemini,
    VaultSyncService vault,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.JobId))
    {
        return Results.BadRequest(new ErrorResponse("Thiếu job_id."));
    }

    var action = req.Action?.Trim().ToUpperInvariant();
    if (action is not ("CREATE" or "MERGE" or "SKIP"))
    {
        return Results.BadRequest(new ErrorResponse("action chỉ chấp nhận CREATE, MERGE hoặc SKIP."));
    }

    var job = vault.GetPendingJob(req.JobId);
    if (job is null)
    {
        return Results.NotFound(new ErrorResponse("Không tìm thấy job chờ duyệt."));
    }

    if (action == "SKIP")
    {
        vault.DeletePendingJob(req.JobId);
        return Results.Ok(new ConfirmResponse(
            Status: "ok",
            Action: "SKIP",
            SavedNote: null,
            BackupFile: null,
            Message: "Đã bỏ qua ghi chú, không thay đổi Vault."
        ));
    }

    var title = string.IsNullOrWhiteSpace(req.Title) ? job.Title : req.Title.Trim();
    if (title.Length > MaxTitleLength)
    {
        return Results.BadRequest(new ErrorResponse("Tiêu đề vượt quá độ dài cho phép."));
    }

    var content = req.Content is not null ? req.Content.Trim() : job.Content.Trim();
    if (string.IsNullOrWhiteSpace(content))
    {
        return Results.BadRequest(new ErrorResponse("Nội dung ghi chú không được để trống."));
    }
    if (content.Length > MaxContentLength)
    {
        return Results.BadRequest(new ErrorResponse("Nội dung ghi chú vượt quá độ dài cho phép."));
    }

    Func<string, CancellationToken, Task<float[]>>? embedFn = gemini.IsConfigured()
        ? gemini.ComputeEmbeddingAsync
        : null;

    try
    {
        if (action == "CREATE")
        {
            var savedNote = await vault.CreateNoteAsync(title, content, embedFn, ct);
            vault.DeletePendingJob(req.JobId);
            return Results.Ok(new ConfirmResponse(
                Status: "ok",
                Action: "CREATE",
                SavedNote: savedNote,
                BackupFile: null,
                Message: $"Đã tạo ghi chú mới: {savedNote}"
            ));
        }

        var targetNote = string.IsNullOrWhiteSpace(req.TargetNote) ? job.TargetNote : req.TargetNote.Trim();
        if (string.IsNullOrWhiteSpace(targetNote))
        {
            return Results.BadRequest(new ErrorResponse("Hành động MERGE yêu cầu chỉ định target_note."));
        }

        var (mergedNote, backupFile) = await vault.MergeNoteAsync(targetNote, content, embedFn, ct);
        vault.DeletePendingJob(req.JobId);
        return Results.Ok(new ConfirmResponse(
            Status: "ok",
            Action: "MERGE",
            SavedNote: mergedNote,
            BackupFile: backupFile,
            Message: $"Đã backup và hợp nhất vào: {mergedNote}"
        ));
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new ErrorResponse(ex.Message));
    }
    catch (FileNotFoundException ex)
    {
        return Results.NotFound(new ErrorResponse(ex.Message));
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unexpected error during /confirm.");
        return Results.Json(
            new ErrorResponse("Xác nhận ghi chú thất bại do lỗi hệ thống nội bộ."),
            statusCode: StatusCodes.Status500InternalServerError);
    }
});

if (string.IsNullOrWhiteSpace(allowedExtensionId) || allowedExtensionId.StartsWith('<'))
{
    app.Logger.LogInformation(
        "CORS dang o che do khoa an toan. Dat Cors:AllowedExtensionId (chrome extension ID) trong user-secrets hoac appsettings.Development.json de cho phep Side Panel goi API.");
}

app.Run();
