using System.Collections.Concurrent;
using System.Threading.Channels;
using ReelToObsidian.Backend.Models;

namespace ReelToObsidian.Backend.Services;

public sealed class AnalyzeQueueService : BackgroundService
{
    private static readonly TimeSpan RetentionWindow = TimeSpan.FromHours(2);

    private readonly Channel<QueueWorkItem> _channel = Channel.CreateUnbounded<QueueWorkItem>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly ConcurrentDictionary<string, QueueJobSnapshot> _jobs = new(StringComparer.Ordinal);

    private readonly MediaService _media;
    private readonly WebContentService _webContent;
    private readonly GeminiService _gemini;
    private readonly VaultSyncService _vault;
    private readonly StorageOptions _storageOptions;
    private readonly ILogger<AnalyzeQueueService> _logger;

    public AnalyzeQueueService(
        MediaService media,
        WebContentService webContent,
        GeminiService gemini,
        VaultSyncService vault,
        StorageOptions storageOptions,
        ILogger<AnalyzeQueueService> logger)
    {
        _media = media;
        _webContent = webContent;
        _gemini = gemini;
        _vault = vault;
        _storageOptions = storageOptions;
        _logger = logger;
    }

    public QueueJobSnapshot Enqueue(Uri validatedUri, SourceKind sourceKind)
    {
        PruneOldJobs();
        var queueId = Guid.NewGuid().ToString("N")[..12];
        var now = DateTimeOffset.UtcNow.ToString("O");
        var snapshot = new QueueJobSnapshot(
            QueueId: queueId,
            SourceKind: sourceKind.ToString().ToLowerInvariant(),
            Stage: "queued",
            Message: "Đang chờ trong hàng đợi...",
            JobId: null,
            ErrorDetail: null,
            CreatedAt: now,
            UpdatedAt: now
        );

        _jobs[queueId] = snapshot;
        _channel.Writer.TryWrite(new QueueWorkItem(queueId, validatedUri, sourceKind));
        return snapshot;
    }

    public QueueListResponse GetSnapshots()
    {
        PruneOldJobs();
        var items = _jobs.Values
            .OrderByDescending(j => j.CreatedAt, StringComparer.Ordinal)
            .Take(20)
            .ToList();
        var active = items.Count(j => j.Stage is "download" or "extract" or "embed" or "dedup");
        var queued = items.Count(j => j.Stage == "queued");
        return new QueueListResponse(items, active, queued);
    }

    public async Task<PendingJobPayload> ExecuteAnalyzeAsync(
        Uri validatedUri,
        SourceKind sourceKind,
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

        var existingTags = _vault.GetExistingTags();
        var existingFolders = _vault.GetExistingFolders();
        CandidateNote candidate;

        if (sourceKind == SourceKind.WebArticle)
        {
            await NotifyAsync("download", "Đang tải nội dung bài viết web...");
            var (pageTitle, articleText) = await _webContent.FetchWebArticleAsync(validatedUri, ct);

            await NotifyAsync("extract", "Đang trích xuất kiến thức bằng Gemini...");
            candidate = await _gemini.ExtractKnowledgeFromTextAsync(pageTitle, articleText, existingTags, existingFolders, ct);
        }
        else if (sourceKind == SourceKind.InstagramPost)
        {
            await NotifyAsync("download", "Đang tải bài viết Instagram...");
            // Try video download first; if post is an image carousel, fall back to image extraction.
            DownloadedVideoSession? videoSession = null;
            if (_media.IsYtDlpAvailable())
            {
                try
                {
                    videoSession = await _media.DownloadTempVideoAsync(validatedUri, ct);
                }
                catch
                {
                    videoSession = null;
                }
            }

            if (videoSession is not null)
            {
                using (videoSession)
                {
                    await NotifyAsync("extract", "Đang upload & trích xuất kiến thức bằng Gemini...");
                    candidate = await _gemini.ExtractKnowledgeFromVideoAsync(videoSession.VideoFilePath, existingTags, existingFolders, ct);
                }
            }
            else
            {
                using var carousel = await _webContent.FetchInstagramCarouselAsync(validatedUri, ct);
                await NotifyAsync("extract", "Đang trích xuất kiến thức từ ảnh Instagram bằng Gemini...");
                candidate = await _gemini.ExtractKnowledgeFromImagesAsync(carousel.ImagePaths, carousel.Caption, existingTags, existingFolders, ct);
            }
        }
        else
        {
            if (!_media.IsYtDlpAvailable())
            {
                throw new InvalidOperationException("Chưa tìm thấy yt-dlp trên PATH. Hãy cài yt-dlp và ffmpeg trước khi phân tích video.");
            }

            await NotifyAsync("download", "Đang tải video tạm (yt-dlp)...");
            using var videoSession = await _media.DownloadTempVideoAsync(validatedUri, ct);

            await NotifyAsync("extract", "Đang upload & trích xuất kiến thức bằng Gemini...");
            candidate = await _gemini.ExtractKnowledgeFromVideoAsync(videoSession.VideoFilePath, existingTags, existingFolders, ct);
        }

        // Sync Vault embeddings incrementally & find Top-K similar notes.
        await NotifyAsync("embed", "Đang đồng bộ embedding & so khớp Top 3 trong Vault...");
        await _vault.SyncEmbeddingsAsync(_gemini.ComputeEmbeddingAsync, ct);
        var candidateEmbedding = await _gemini.ComputeEmbeddingAsync(candidate.Markdown, ct);
        var topMatches = await _vault.FindTopSimilarAsync(candidateEmbedding, _storageOptions.SimilarityTopK, ct);

        // Ask Gemini to recommend CREATE / MERGE / SKIP (+ merged markdown when MERGE).
        await NotifyAsync("dedup", "Đang đánh giá trùng lặp (CREATE / MERGE / SKIP)...");
        var decision = await _gemini.DecideDedupActionAsync(candidate, topMatches, existingTags, ct);

        var candidateWithLinks = GeminiService.AppendRelatedWikilinks(candidate.Markdown, topMatches, null);
        var finalContent = decision.SuggestedAction == "MERGE"
            ? GeminiService.AppendRelatedWikilinks(decision.Content, topMatches, decision.TargetNote)
            : candidateWithLinks;

        var originalContent = !string.IsNullOrWhiteSpace(decision.TargetNote)
            ? topMatches.FirstOrDefault(m => string.Equals(m.NoteName, decision.TargetNote, StringComparison.OrdinalIgnoreCase))?.Content
            : topMatches.FirstOrDefault()?.Content;

        // Persist pure knowledge preview only (NO source URL or reel_id).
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
            OriginalContent: originalContent,
            Folder: candidate.Category,
            ExistingFolders: existingFolders
        );

        _vault.SavePendingJob(payload);
        return payload;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            var currentStage = "download";
            try
            {
                var payload = await ExecuteAnalyzeAsync(
                    item.ValidatedUri,
                    item.SourceKind,
                    (stage, message) =>
                    {
                        currentStage = stage;
                        UpdateJob(item.QueueId, stage, message, null, null);
                        return Task.CompletedTask;
                    },
                    stoppingToken);

                UpdateJob(item.QueueId, "done", $"Sẵn sàng duyệt ({payload.SuggestedAction})", payload.JobId, null);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning("Queue item {QueueId} failed at stage {Stage}: {Message}", item.QueueId, currentStage, ex.Message);
                UpdateJob(item.QueueId, "error", "Phân tích thất bại.", null, ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in queue item {QueueId} at stage {Stage}.", item.QueueId, currentStage);
                UpdateJob(item.QueueId, "error", "Phân tích thất bại.", null, "Phân tích thất bại do lỗi hệ thống nội bộ.");
            }
        }
    }

    private void UpdateJob(string queueId, string stage, string message, string? jobId, string? errorDetail)
    {
        _jobs.AddOrUpdate(
            queueId,
            _ => new QueueJobSnapshot(queueId, "video", stage, message, jobId, errorDetail, DateTimeOffset.UtcNow.ToString("O"), DateTimeOffset.UtcNow.ToString("O")),
            (_, existing) => existing with
            {
                Stage = stage,
                Message = message,
                JobId = jobId ?? existing.JobId,
                ErrorDetail = errorDetail,
                UpdatedAt = DateTimeOffset.UtcNow.ToString("O")
            });
    }

    private void PruneOldJobs()
    {
        var cutoff = DateTimeOffset.UtcNow - RetentionWindow;
        foreach (var (id, snapshot) in _jobs)
        {
            if (snapshot.Stage is "done" or "error" &&
                DateTimeOffset.TryParse(snapshot.UpdatedAt, out var updatedAt) &&
                updatedAt < cutoff)
            {
                _jobs.TryRemove(id, out _);
            }
        }
    }

    private sealed record QueueWorkItem(string QueueId, Uri ValidatedUri, SourceKind SourceKind);
}
