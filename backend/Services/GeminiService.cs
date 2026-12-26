using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReelToObsidian.Backend.Models;

namespace ReelToObsidian.Backend.Services;

public sealed class GeminiService
{
    private const string GeminiBaseUrl = "https://generativelanguage.googleapis.com";
    private const string PlaceholderKey = "<YOUR_GEMINI_API_KEY>";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex CodeFenceStart = new(@"^```(?:json)?\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CodeFenceEnd = new(@"\s*```$", RegexOptions.Compiled);
    private static readonly Regex SpacesOrUnderscores = new(@"[\s_]+", RegexOptions.Compiled);
    private static readonly Regex NonTagChars = new(@"[^a-z0-9\-]", RegexOptions.Compiled);
    private static readonly Regex MultiDash = new(@"-{2,}", RegexOptions.Compiled);

    private readonly HttpClient _httpClient;
    private readonly GeminiOptions _options;
    private readonly ILogger<GeminiService> _logger;

    public GeminiService(HttpClient httpClient, GeminiOptions options, ILogger<GeminiService> logger)
    {
        _httpClient = httpClient;
        _options = options;
        _logger = logger;
    }

    public bool IsConfigured()
    {
        var key = ResolveApiKey();
        return !string.IsNullOrWhiteSpace(key) && !string.Equals(key, PlaceholderKey, StringComparison.Ordinal);
    }

    private string ResolveApiKey()
    {
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            return _options.ApiKey.Trim();
        }
        return Environment.GetEnvironmentVariable("GEMINI_API_KEY")?.Trim() ?? string.Empty;
    }

    private string RequireApiKey()
    {
        var key = ResolveApiKey();
        if (string.IsNullOrWhiteSpace(key) || string.Equals(key, PlaceholderKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Chưa cấu hình Gemini API key.");
        }
        return key;
    }

    public async Task<CandidateNote> ExtractKnowledgeFromVideoAsync(string videoFilePath, CancellationToken ct)
    {
        var apiKey = RequireApiKey();
        var mimeType = GetMimeType(videoFilePath);
        string? uploadedName = null;

        try
        {
            var uploaded = await UploadFileResumableAsync(videoFilePath, mimeType, apiKey, ct);
            uploadedName = uploaded.Name;

            var activeFile = await WaitForFileActiveAsync(uploaded.Name, apiKey, TimeSpan.FromMinutes(3), ct);

            const string prompt = """
                Hãy xem và nghe toàn bộ video này, sau đó chắt lọc CHỈ phần kiến thức thuần túy bằng tiếng Việt súc tích, dễ áp dụng lại trong Obsidian.
                Quy tắc bắt buộc:
                - Viết tiếng Việt CÓ DẤU đầy đủ, tự nhiên (UTF-8).
                - KHÔNG nhắc tới nguồn video, URL, reel_id, Instagram, tên creator, CTA follow/like/share.
                - KHÔNG bịa thêm kiến thức ngoài nội dung video.
                - `title`: ngắn gọn, chuẩn hóa, rõ chủ đề.
                - `tags`: 2–5 tag kebab-case chữ thường không dấu.
                - `tldr`: 1–2 câu tóm tắt trọng tâm.
                - `key_points`: danh sách ý chính hoặc các bước thực hiện cụ thể.
                """;

            var schema = new
            {
                type = "OBJECT",
                properties = new
                {
                    title = new { type = "STRING" },
                    tags = new { type = "ARRAY", items = new { type = "STRING" } },
                    tldr = new { type = "STRING" },
                    key_points = new { type = "ARRAY", items = new { type = "STRING" } }
                },
                required = new[] { "title", "tags", "tldr", "key_points" }
            };

            var body = new
            {
                contents = new object[]
                {
                    new
                    {
                        parts = new object[]
                        {
                            new { fileData = new { mimeType = activeFile.MimeType, fileUri = activeFile.Uri } },
                            new { text = prompt }
                        }
                    }
                },
                generationConfig = new
                {
                    temperature = 0.2,
                    responseMimeType = "application/json",
                    responseSchema = schema
                }
            };

            var jsonText = await GenerateJsonAsync(body, apiKey, ct);
            var extracted = JsonSerializer.Deserialize<ExtractedKnowledge>(jsonText, JsonOptions)
                ?? throw new InvalidOperationException("Không parse được dữ liệu kiến thức từ Gemini.");

            var tags = NormalizeTags(extracted.Tags);
            var cleanTitle = string.IsNullOrWhiteSpace(extracted.Title) ? "Ghi chú kiến thức" : extracted.Title.Trim();
            var cleanTldr = extracted.Tldr?.Trim() ?? string.Empty;
            var cleanPoints = (extracted.KeyPoints ?? [])
                .Select(p => p.Trim())
                .Where(p => !string.IsNullOrEmpty(p))
                .ToList();

            var markdown = BuildMarkdown(cleanTitle, tags, cleanTldr, cleanPoints);
            return new CandidateNote(cleanTitle, tags, cleanTldr, cleanPoints, markdown);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(uploadedName))
            {
                await TryDeleteFileAsync(uploadedName, apiKey);
            }
        }
    }

    public async Task<float[]> ComputeEmbeddingAsync(string text, CancellationToken ct)
    {
        var apiKey = RequireApiKey();
        var model = _options.EmbedModel.Trim();
        var url = $"{GeminiBaseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:embedContent";

        var payload = new
        {
            model = $"models/{model}",
            content = new { parts = new[] { new { text } } },
            taskType = "SEMANTIC_SIMILARITY",
            outputDimensionality = _options.EmbedDimension
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-goog-api-key", apiKey);

        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Gemini embedContent returned HTTP {StatusCode}.", (int)response.StatusCode);
            throw new InvalidOperationException("Gemini không thể tạo vector embedding.");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!doc.RootElement.TryGetProperty("embedding", out var embeddingEl) ||
            !embeddingEl.TryGetProperty("values", out var valuesEl))
        {
            throw new InvalidOperationException("Phản hồi embedding từ Gemini không hợp lệ.");
        }

        var vector = new float[valuesEl.GetArrayLength()];
        var idx = 0;
        foreach (var item in valuesEl.EnumerateArray())
        {
            vector[idx++] = item.GetSingle();
        }
        return vector;
    }

    public async Task<ResolvedDedup> DecideDedupActionAsync(
        CandidateNote candidate,
        List<SimilarityMatch> topMatches,
        CancellationToken ct)
    {
        if (topMatches.Count == 0)
        {
            return new ResolvedDedup(
                "CREATE",
                null,
                "Vault chưa có ghi chú liên quan để so sánh, đề xuất tạo ghi chú mới.",
                candidate.Title,
                candidate.Tags,
                candidate.Markdown
            );
        }

        var apiKey = RequireApiKey();
        var matchesBuilder = new StringBuilder();
        for (var i = 0; i < topMatches.Count; i++)
        {
            var m = topMatches[i];
            var snippet = m.Content.Length > 4000 ? m.Content[..4000] : m.Content;
            matchesBuilder.AppendLine($"### Ứng viên #{i + 1} | file: {m.NoteName} | score: {m.Score:F4}");
            matchesBuilder.AppendLine(snippet);
            matchesBuilder.AppendLine();
        }

        var prompt = $"""
            Bạn là trợ lý quản lý kho kiến thức Obsidian cá nhân.
            Hãy so sánh KIẾN THỨC MỚI với TOP các ghi chú có sẵn bên dưới và đề xuất đúng 1 hành động:
            - `CREATE`: kiến thức mới thực sự khác biệt, nên tạo ghi chú riêng.
            - `MERGE`: cùng chủ đề với 1 ghi chú có sẵn và có thêm ý/bước bổ ích cần hợp nhất.
            - `SKIP`: kiến thức gần như trùng lặp hoàn toàn với 1 ghi chú có sẵn.

            Quy tắc nghiêm ngặt:
            - Chỉ giữ kiến thức thuần túy (KHÔNG thêm URL nguồn, reel_id hay metadata mạng xã hội).
            - Nếu chọn `MERGE`, `target_note` PHẢI đúng tên file trong danh sách ứng viên, và `merged_markdown` phải giữ đúng định dạng: frontmatter YAML chỉ gồm `tags:` -> `# Tiêu đề` -> `## TL;DR` -> `## Điểm chính / Các bước`.
            - Nếu chọn `SKIP`, `target_note` PHẢI đúng tên file ứng viên bị trùng.
            - Phản hồi hoàn toàn bằng tiếng Việt CÓ DẤU đầy đủ, súc tích (UTF-8).

            ## KIẾN THỨC MỚI
            {candidate.Markdown}

            ## TOP GHI CHÚ CÓ SẴN
            {matchesBuilder}
            """;

        var schema = new
        {
            type = "OBJECT",
            properties = new
            {
                suggested_action = new { type = "STRING", @enum = new[] { "CREATE", "MERGE", "SKIP" } },
                target_note = new { type = "STRING", nullable = true },
                reason = new { type = "STRING" },
                final_title = new { type = "STRING" },
                final_tags = new { type = "ARRAY", items = new { type = "STRING" } },
                merged_markdown = new { type = "STRING", nullable = true }
            },
            required = new[] { "suggested_action", "reason", "final_title", "final_tags" }
        };

        var body = new
        {
            contents = new object[]
            {
                new { parts = new object[] { new { text = prompt } } }
            },
            generationConfig = new
            {
                temperature = 0.1,
                responseMimeType = "application/json",
                responseSchema = schema
            }
        };

        var jsonText = await GenerateJsonAsync(body, apiKey, ct);
        var decision = JsonSerializer.Deserialize<DedupDecision>(jsonText, JsonOptions)
            ?? throw new InvalidOperationException("Không parse được quyết định dedup từ Gemini.");

        var validNames = topMatches.Select(m => m.NoteName).ToHashSet(StringComparer.Ordinal);
        var action = decision.SuggestedAction?.Trim().ToUpperInvariant() ?? "CREATE";
        if (action is not ("CREATE" or "MERGE" or "SKIP"))
        {
            action = "CREATE";
        }

        var targetNote = !string.IsNullOrWhiteSpace(decision.TargetNote) && validNames.Contains(decision.TargetNote)
            ? decision.TargetNote
            : null;
        if (action is "MERGE" or "SKIP" && targetNote is null)
        {
            action = "CREATE";
        }

        var finalTags = NormalizeTags(decision.FinalTags is { Count: > 0 } ? decision.FinalTags : candidate.Tags);
        var finalTitle = string.IsNullOrWhiteSpace(decision.FinalTitle) ? candidate.Title : decision.FinalTitle.Trim();
        var content = action == "MERGE" && !string.IsNullOrWhiteSpace(decision.MergedMarkdown)
            ? decision.MergedMarkdown.Trim() + "\n"
            : candidate.Markdown;

        return new ResolvedDedup(action, targetNote, decision.Reason?.Trim() ?? string.Empty, finalTitle, finalTags, content);
    }

    private async Task<GeminiFileInfo> UploadFileResumableAsync(
        string filePath,
        string mimeType,
        string apiKey,
        CancellationToken ct)
    {
        var fileInfo = new FileInfo(filePath);
        var startUrl = $"{GeminiBaseUrl}/upload/v1beta/files";
        var startBody = JsonSerializer.Serialize(new { file = new { display_name = "temp-video" } });

        using var startReq = new HttpRequestMessage(HttpMethod.Post, startUrl)
        {
            Content = new StringContent(startBody, Encoding.UTF8, "application/json")
        };
        startReq.Headers.Add("x-goog-api-key", apiKey);
        startReq.Headers.Add("X-Goog-Upload-Protocol", "resumable");
        startReq.Headers.Add("X-Goog-Upload-Command", "start");
        startReq.Headers.Add("X-Goog-Upload-Header-Content-Length", fileInfo.Length.ToString());
        startReq.Headers.Add("X-Goog-Upload-Header-Content-Type", mimeType);

        using var startRes = await _httpClient.SendAsync(startReq, ct);
        if (!startRes.IsSuccessStatusCode)
        {
            _logger.LogWarning("Gemini upload start returned HTTP {StatusCode}.", (int)startRes.StatusCode);
            throw new InvalidOperationException("Không khởi tạo được phiên upload video lên Gemini.");
        }

        if (!startRes.Headers.TryGetValues("X-Goog-Upload-URL", out var uploadUrls))
        {
            throw new InvalidOperationException("Gemini không trả về upload URL.");
        }
        var uploadUrl = uploadUrls.First();

        await using var fileStream = File.OpenRead(filePath);
        using var streamContent = new StreamContent(fileStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        streamContent.Headers.ContentLength = fileInfo.Length;

        using var uploadReq = new HttpRequestMessage(HttpMethod.Post, uploadUrl)
        {
            Content = streamContent
        };
        uploadReq.Headers.Add("X-Goog-Upload-Offset", "0");
        uploadReq.Headers.Add("X-Goog-Upload-Command", "upload, finalize");

        using var uploadRes = await _httpClient.SendAsync(uploadReq, ct);
        if (!uploadRes.IsSuccessStatusCode)
        {
            _logger.LogWarning("Gemini upload finalize returned HTTP {StatusCode}.", (int)uploadRes.StatusCode);
            throw new InvalidOperationException("Upload video lên Gemini thất bại.");
        }

        using var doc = await JsonDocument.ParseAsync(await uploadRes.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var fileEl = doc.RootElement.TryGetProperty("file", out var nested) ? nested : doc.RootElement;
        return ParseFileInfo(fileEl, mimeType);
    }

    private async Task<GeminiFileInfo> WaitForFileActiveAsync(
        string fileName,
        string apiKey,
        TimeSpan timeout,
        CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        var pollUrl = $"{GeminiBaseUrl}/v1beta/{fileName}";

        while (DateTimeOffset.UtcNow < deadline)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, pollUrl);
            req.Headers.Add("x-goog-api-key", apiKey);

            using var res = await _httpClient.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gemini file poll returned HTTP {StatusCode}.", (int)res.StatusCode);
                throw new InvalidOperationException("Không kiểm tra được trạng thái video trên Gemini.");
            }

            using var doc = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var info = ParseFileInfo(doc.RootElement, "video/mp4");
            if (string.Equals(info.State, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                return info;
            }
            if (string.Equals(info.State, "FAILED", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Gemini xử lý video thất bại.");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }

        throw new InvalidOperationException("Hết thời gian chờ Gemini xử lý video.");
    }

    private async Task TryDeleteFileAsync(string fileName, string apiKey)
    {
        try
        {
            var deleteUrl = $"{GeminiBaseUrl}/v1beta/{fileName}";
            using var req = new HttpRequestMessage(HttpMethod.Delete, deleteUrl);
            req.Headers.Add("x-goog-api-key", apiKey);
            using var _ = await _httpClient.SendAsync(req);
        }
        catch
        {
            // Best-effort remote cleanup
        }
    }

    private async Task<string> GenerateJsonAsync(object body, string apiKey, CancellationToken ct)
    {
        var model = _options.VideoModel.Trim();
        var url = $"{GeminiBaseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-goog-api-key", apiKey);

        using var response = await _httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Gemini generateContent returned HTTP {StatusCode}.", (int)response.StatusCode);
            throw new InvalidOperationException("Gemini API từ chối hoặc gặp lỗi khi phân tích.");
        }

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var text = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString()?.Trim();

        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("Gemini trả về phản hồi rỗng.");
        }

        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            text = CodeFenceStart.Replace(text, string.Empty);
            text = CodeFenceEnd.Replace(text, string.Empty).Trim();
        }

        return text;
    }

    private static GeminiFileInfo ParseFileInfo(JsonElement el, string fallbackMime)
    {
        var name = el.GetProperty("name").GetString() ?? string.Empty;
        var uri = el.TryGetProperty("uri", out var uriEl) ? uriEl.GetString() ?? string.Empty : string.Empty;
        var mime = el.TryGetProperty("mimeType", out var mimeEl) ? mimeEl.GetString() ?? fallbackMime : fallbackMime;
        var state = el.TryGetProperty("state", out var stateEl) ? stateEl.GetString() ?? string.Empty : string.Empty;
        return new GeminiFileInfo(name, uri, mime, state);
    }

    private static string GetMimeType(string filePath)
    {
        return Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            _ => "video/mp4"
        };
    }

    public static List<string> NormalizeTags(IEnumerable<string>? tags)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (tags is not null)
        {
            foreach (var raw in tags)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }
                var tag = raw.Trim().ToLowerInvariant().TrimStart('#');
                tag = SpacesOrUnderscores.Replace(tag, "-");
                tag = NonTagChars.Replace(tag, string.Empty);
                tag = MultiDash.Replace(tag, "-").Trim('-');
                if (!string.IsNullOrEmpty(tag) && seen.Add(tag))
                {
                    result.Add(tag);
                }
            }
        }
        return result.Count > 0 ? result : ["knowledge"];
    }

    public static string BuildMarkdown(string title, List<string> tags, string tldr, List<string> keyPoints)
    {
        var cleanTitle = title.Trim().TrimStart('#').Trim();
        if (string.IsNullOrEmpty(cleanTitle))
        {
            cleanTitle = "Ghi chú kiến thức";
        }

        var sb = new StringBuilder();
        sb.AppendLine("---");
        sb.AppendLine("tags:");
        foreach (var tag in NormalizeTags(tags))
        {
            sb.AppendLine($"  - {tag}");
        }
        sb.AppendLine("---");
        sb.AppendLine();
        sb.AppendLine($"# {cleanTitle}");
        sb.AppendLine();
        sb.AppendLine("## TL;DR");
        sb.AppendLine(tldr.Trim());
        sb.AppendLine();
        sb.AppendLine("## Điểm chính / Các bước");
        if (keyPoints.Count == 0)
        {
            sb.AppendLine("- (Chưa có điểm chính)");
        }
        else
        {
            foreach (var point in keyPoints)
            {
                sb.AppendLine($"- {point.Trim()}");
            }
        }
        return sb.ToString().Replace("\r\n", "\n");
    }

    private sealed record GeminiFileInfo(string Name, string Uri, string MimeType, string State);
}
