using System.Globalization;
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
    private static readonly Regex LeadingBullet = new(@"^(?:[-•]\s+|\*(?!\*)\s+)", RegexOptions.Compiled);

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

    public async Task<CandidateNote> ExtractKnowledgeFromVideoAsync(
        string videoFilePath,
        IReadOnlyList<string> existingTags,
        IReadOnlyList<string> existingFolders,
        CancellationToken ct)
    {
        var apiKey = RequireApiKey();
        var mimeType = GetMimeType(videoFilePath);
        string? uploadedName = null;

        try
        {
            var uploaded = await UploadFileResumableAsync(videoFilePath, mimeType, apiKey, ct);
            uploadedName = uploaded.Name;

            var activeFile = await WaitForFileActiveAsync(uploaded.Name, apiKey, TimeSpan.FromMinutes(3), ct);
            var prompt = BuildExtractionPrompt("video này", existingTags, existingFolders);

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
                    responseSchema = BuildExtractionSchema()
                }
            };

            return await GenerateCandidateNoteAsync(body, apiKey, ct);
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(uploadedName))
            {
                await TryDeleteFileAsync(uploadedName, apiKey);
            }
        }
    }

    public async Task<CandidateNote> ExtractKnowledgeFromTextAsync(
        string pageTitle,
        string articleText,
        IReadOnlyList<string> existingTags,
        IReadOnlyList<string> existingFolders,
        CancellationToken ct)
    {
        var apiKey = RequireApiKey();
        var prompt = BuildExtractionPrompt("bài viết dưới đây", existingTags, existingFolders);
        var fullInput = string.IsNullOrWhiteSpace(pageTitle)
            ? $"{prompt}\n\n## NỘI DUNG BÀI VIẾT\n{articleText}"
            : $"{prompt}\n\n## TIÊU ĐỀ TRANG\n{pageTitle}\n\n## NỘI DUNG BÀI VIẾT\n{articleText}";

        var body = new
        {
            contents = new object[]
            {
                new { parts = new object[] { new { text = fullInput } } }
            },
            generationConfig = new
            {
                temperature = 0.2,
                responseMimeType = "application/json",
                responseSchema = BuildExtractionSchema()
            }
        };

        return await GenerateCandidateNoteAsync(body, apiKey, ct);
    }

    public async Task<CandidateNote> ExtractKnowledgeFromImagesAsync(
        IReadOnlyList<string> imagePaths,
        string captionText,
        IReadOnlyList<string> existingTags,
        IReadOnlyList<string> existingFolders,
        CancellationToken ct)
    {
        var apiKey = RequireApiKey();
        var prompt = BuildExtractionPrompt("bộ ảnh (carousel) và mô tả kèm theo", existingTags, existingFolders);
        var parts = new List<object>();

        foreach (var path in imagePaths)
        {
            var bytes = await File.ReadAllBytesAsync(path, ct);
            parts.Add(new
            {
                inlineData = new
                {
                    mimeType = GetImageMimeType(path),
                    data = Convert.ToBase64String(bytes)
                }
            });
        }

        var textPart = string.IsNullOrWhiteSpace(captionText)
            ? prompt
            : $"{prompt}\n\n## MÔ TẢ KÈM THEO\n{captionText}";
        parts.Add(new { text = textPart });

        var body = new
        {
            contents = new object[]
            {
                new { parts = parts.ToArray() }
            },
            generationConfig = new
            {
                temperature = 0.2,
                responseMimeType = "application/json",
                responseSchema = BuildExtractionSchema()
            }
        };

        return await GenerateCandidateNoteAsync(body, apiKey, ct);
    }

    private static string GetImageMimeType(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    private static string BuildExtractionPrompt(
        string sourceNoun,
        IReadOnlyList<string> existingTags,
        IReadOnlyList<string> existingFolders)
    {
        var tagHint = existingTags.Count > 0
            ? $"\n- Tag sẵn có trong Vault: {string.Join(", ", existingTags)}. CHỈ tái sử dụng tag sẵn có khi THỰC SỰ cùng chủ đề; nếu khác chủ đề thì bắt buộc tạo 2–5 tag mới sát nội dung."
            : string.Empty;

        var defaultFolders = new[] { "Tech-AI", "Design-UI", "Cooking", "Productivity", "Finance", "Health", "Career", "Lifestyle", "General" };
        var mergedFolders = existingFolders
            .Concat(defaultFolders)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var folderHint = string.Join(", ", mergedFolders);

        return $"""
            Hãy phân tích toàn bộ nội dung {sourceNoun}, sau đó chắt lọc CHỈ phần kiến thức thuần túy để lưu vào Obsidian.
            Quy tắc BẮT BUỘC:
            - 100% tiếng Việt CÓ DẤU đầy đủ, chuẩn chính tả (UTF-8) cho `title`, `tldr`, `heading` và `items` (chỉ giữ nguyên tên riêng/thuật ngữ kỹ thuật tiếng Anh chuẩn, `category` tiếng Anh và `tags` không dấu).
            - TUYỆT ĐỐI KHÔNG viết tiếng Việt không dấu.
            - KHÔNG nhắc tới nguồn, URL, reel_id, Instagram, tên tác giả/creator, CTA follow/like/share.
            - KHÔNG bịa thêm kiến thức ngoài nội dung gốc.
            - `title`: tiêu đề tiếng Việt có dấu ngắn gọn, rõ chủ đề.
            - `category`: đúng 1 tên thư mục tiếng Anh ngắn gọn (PascalCase hoặc Hyphen, KHÔNG dấu, KHÔNG ký tự `/`). Ưu tiên chọn từ danh sách: {folderHint}. Chỉ tạo tên tiếng Anh mới nếu không thư mục nào khớp.
            - `tags`: 2–5 tag kebab-case chữ thường không dấu (vd: ui-design, productivity).{tagHint}
            - `tldr`: 1–2 câu tiếng Việt có dấu tóm tắt cốt lõi, đi thẳng vào trọng tâm.
            - `sections`: tổ chức nội dung thật gọn gàng, dễ quét mắt (1 đến 4 nhóm hợp lý):
              * `heading`: tên nhóm ngắn gọn bằng tiếng Việt có dấu (để chuỗi rỗng "" nếu nội dung chỉ có 1 danh sách đơn giản).
              * `items`: các ý chính hoặc bước thực hiện; mỗi ý nên bắt đầu bằng `**Tên mục / Công cụ / Bước**: mô tả ngắn gọn, rõ ràng`.
            """;
    }

    private static object BuildExtractionSchema() => new
    {
        type = "OBJECT",
        properties = new
        {
            title = new { type = "STRING" },
            category = new { type = "STRING" },
            tags = new { type = "ARRAY", items = new { type = "STRING" } },
            tldr = new { type = "STRING" },
            sections = new
            {
                type = "ARRAY",
                items = new
                {
                    type = "OBJECT",
                    properties = new
                    {
                        heading = new { type = "STRING" },
                        items = new { type = "ARRAY", items = new { type = "STRING" } }
                    },
                    required = new[] { "heading", "items" }
                }
            }
        },
        required = new[] { "title", "category", "tags", "tldr", "sections" }
    };

    private async Task<CandidateNote> GenerateCandidateNoteAsync(object body, string apiKey, CancellationToken ct)
    {
        var jsonText = await GenerateJsonAsync(body, apiKey, ct);
        var extracted = JsonSerializer.Deserialize<ExtractedKnowledge>(jsonText, JsonOptions)
            ?? throw new InvalidOperationException("Không parse được dữ liệu kiến thức từ Gemini.");

        var tags = NormalizeTags(extracted.Tags);
        var cleanTitle = string.IsNullOrWhiteSpace(extracted.Title) ? "Ghi chú kiến thức" : extracted.Title.Trim();
        var rawCategory = (extracted.Category ?? "General").Trim().Replace("/", "-").Replace("\\", "-");
        string cleanCategory;
        try
        {
            cleanCategory = VaultSyncService.SanitizeFolderName(rawCategory);
        }
        catch
        {
            cleanCategory = "General";
        }
        var cleanTldr = extracted.Tldr?.Trim() ?? string.Empty;
        var cleanSections = (extracted.Sections ?? [])
            .Select(sec => new KnowledgeSection(
                sec.Heading?.Trim() ?? string.Empty,
                (sec.Items ?? []).Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)).ToList()
            ))
            .Where(sec => sec.Items.Count > 0)
            .ToList();

        var markdown = BuildMarkdown(cleanTitle, tags, cleanTldr, cleanSections);
        return new CandidateNote(cleanTitle, cleanCategory, tags, cleanTldr, cleanSections, markdown);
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
        IReadOnlyList<string> existingTags,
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

        var tagHint = existingTags.Count > 0
            ? $"\n- Tag sẵn có trong Vault (ưu tiên tái sử dụng để tránh phân mảnh): {string.Join(", ", existingTags)}."
            : string.Empty;

        var prompt = $"""
            Bạn là trợ lý quản lý kho kiến thức Obsidian cá nhân.
            Hãy so sánh KIẾN THỨC MỚI với TOP các ghi chú có sẵn bên dưới và đề xuất đúng 1 hành động:
            - `CREATE`: kiến thức mới thực sự khác biệt, nên tạo ghi chú riêng.
            - `MERGE`: cùng chủ đề với 1 ghi chú có sẵn và có thêm ý/bước bổ ích cần hợp nhất.
            - `SKIP`: kiến thức gần như trùng lặp hoàn toàn với 1 ghi chú có sẵn.

            Quy tắc nghiêm ngặt:
            - Chỉ giữ kiến thức thuần túy (KHÔNG thêm URL nguồn, reel_id hay metadata mạng xã hội).
            - Nếu chọn `MERGE`, `target_note` PHẢI đúng tên file trong danh sách ứng viên, và `merged_markdown` phải giữ đúng định dạng Obsidian gọn gàng: frontmatter YAML chỉ gồm `tags:` -> `# Tiêu đề` -> callout `> [!summary] TL;DR` -> `## Điểm chính / Các bước` (có thể chia `### Nhóm` và gạch đầu dòng `**Tên mục**: mô tả`).
            - Nếu chọn `SKIP`, `target_note` PHẢI đúng tên file ứng viên bị trùng.
            - Phản hồi hoàn toàn bằng tiếng Việt CÓ DẤU đầy đủ, chuẩn chính tả (UTF-8), TUYỆT ĐỐI không viết không dấu.{tagHint}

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
        var serializedBody = JsonSerializer.Serialize(body);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(serializedBody, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("x-goog-api-key", apiKey);

            using var response = await _httpClient.SendAsync(request, ct);
            var statusCode = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Gemini generateContent returned HTTP {StatusCode} (attempt {Attempt}).", statusCode, attempt);
                if (attempt == 1 && statusCode is 429 or 500 or 503)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                    continue;
                }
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

        throw new InvalidOperationException("Gemini API từ chối hoặc gặp lỗi khi phân tích.");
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
                var tag = FoldVietnameseDiacritics(raw.Trim().ToLowerInvariant().TrimStart('#'));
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

    private static string FoldVietnameseDiacritics(string input)
    {
        var normalized = input.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string BuildMarkdown(string title, List<string> tags, string tldr, List<KnowledgeSection> sections)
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
        sb.AppendLine("> [!summary] TL;DR");
        foreach (var line in (tldr ?? string.Empty).Replace("\r\n", "\n").Trim().Split('\n'))
        {
            sb.AppendLine($"> {line.Trim()}");
        }
        sb.AppendLine();
        sb.AppendLine("## Điểm chính / Các bước");

        if (sections.Count == 0)
        {
            sb.AppendLine();
            sb.AppendLine("- (Chưa có điểm chính)");
        }
        else
        {
            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                var heading = (section.Heading ?? string.Empty).Trim().TrimStart('#').Trim();
                if (!string.IsNullOrEmpty(heading) && (sections.Count > 1 || !string.Equals(heading, "Điểm chính / Các bước", StringComparison.OrdinalIgnoreCase)))
                {
                    sb.AppendLine();
                    sb.AppendLine($"### {heading}");
                }
                else if (i == 0)
                {
                    sb.AppendLine();
                }

                foreach (var item in section.Items)
                {
                    var cleanedItem = LeadingBullet.Replace(item.Trim(), string.Empty).Trim();
                    if (!string.IsNullOrEmpty(cleanedItem))
                    {
                        sb.AppendLine($"- {cleanedItem}");
                    }
                }
            }
        }

        return sb.ToString().Replace("\r\n", "\n");
    }

    public static string AppendRelatedWikilinks(
        string markdown,
        List<SimilarityMatch> topMatches,
        string? excludeNoteName,
        double minScore = 0.75)
    {
        if (markdown.Contains("## Liên quan", StringComparison.OrdinalIgnoreCase))
        {
            return markdown;
        }

        var related = topMatches
            .Where(m => m.Score >= minScore &&
                (string.IsNullOrEmpty(excludeNoteName) || !string.Equals(m.NoteName, excludeNoteName, StringComparison.OrdinalIgnoreCase)))
            .Take(3)
            .Select(m => m.Title.Trim())
            .Where(t => !string.IsNullOrEmpty(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (related.Count == 0)
        {
            return markdown;
        }

        var sb = new StringBuilder(markdown.TrimEnd());
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine("## Liên quan");
        foreach (var title in related)
        {
            sb.AppendLine($"- [[{title}]]");
        }
        return sb.ToString().Replace("\r\n", "\n");
    }

    private sealed record GeminiFileInfo(string Name, string Uri, string MimeType, string State);
}
