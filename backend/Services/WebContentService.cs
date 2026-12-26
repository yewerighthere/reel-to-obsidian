using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ReelToObsidian.Backend.Services;

public sealed class WebContentService
{
    private const int MaxRedirects = 5;
    private const int MaxArticleBytes = 2 * 1024 * 1024; // 2 MB
    private const int MaxImageBytes = 4 * 1024 * 1024;   // 4 MB per image
    private const int MaxCarouselImages = 6;
    private const int MaxExtractedTextChars = 25_000;

    private static readonly Regex ScriptStyleRegex = new(
        @"<(script|style|noscript|svg|iframe|nav|footer)[^>]*>.*?</\1>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex TitleRegex = new(
        @"<title[^>]*>(.*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex HtmlTagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex MultiWhitespace = new(@"[ \t\r\f\v]+", RegexOptions.Compiled);
    private static readonly Regex MultiNewline = new(@"\n{3,}", RegexOptions.Compiled);
    private static readonly Regex OgImageRegex = new(
        @"<meta[^>]+property=[""']og:image[""'][^>]+content=[""']([^""']+)[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex OgDescRegex = new(
        @"<meta[^>]+property=[""']og:description[""'][^>]+content=[""']([^""']+)[""']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DisplayUrlRegex = new(
        @"""display_url""\s*:\s*""(https:\\/\\/[^""]+)""",
        RegexOptions.Compiled);

    private readonly HttpClient _httpClient;
    private readonly MediaService _mediaService;
    private readonly ILogger<WebContentService> _logger;

    public WebContentService(HttpClient httpClient, MediaService mediaService, ILogger<WebContentService> logger)
    {
        _httpClient = httpClient;
        _mediaService = mediaService;
        _logger = logger;
    }

    public async Task<(string Title, string Text)> FetchWebArticleAsync(Uri validatedUri, CancellationToken ct)
    {
        using var response = await SendSafeGetAsync(validatedUri, sendInstagramCookies: false, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Web article fetch returned HTTP {StatusCode}.", (int)response.StatusCode);
            throw new InvalidOperationException("Không thể tải nội dung bài viết từ trang web này.");
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
        if (!string.IsNullOrEmpty(mediaType) &&
            !mediaType.Contains("html") &&
            !mediaType.Contains("text") &&
            !mediaType.Contains("xml"))
        {
            throw new InvalidOperationException("Đường dẫn không phải trang bài viết văn bản hợp lệ.");
        }

        var bytes = await ReadBoundedBytesAsync(response.Content, MaxArticleBytes, ct);
        var html = Encoding.UTF8.GetString(bytes);

        var titleMatch = TitleRegex.Match(html);
        var title = titleMatch.Success
            ? WebUtility.HtmlDecode(HtmlTagRegex.Replace(titleMatch.Groups[1].Value, " ")).Trim()
            : string.Empty;

        var stripped = ScriptStyleRegex.Replace(html, "\n");
        stripped = stripped
            .Replace("</p>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</div>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</li>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase);

        var plain = WebUtility.HtmlDecode(HtmlTagRegex.Replace(stripped, " "));
        plain = MultiWhitespace.Replace(plain, " ");
        plain = MultiNewline.Replace(plain.Replace("\r\n", "\n"), "\n\n").Trim();

        if (plain.Length < 80)
        {
            throw new InvalidOperationException("Trang web có quá ít nội dung văn bản hoặc yêu cầu JavaScript để hiển thị.");
        }

        if (plain.Length > MaxExtractedTextChars)
        {
            plain = plain[..MaxExtractedTextChars];
        }

        return (title, plain);
    }

    public async Task<DownloadedCarouselSession> FetchInstagramCarouselAsync(Uri validatedUri, CancellationToken ct)
    {
        if (!MediaService.IsInstagramHost(validatedUri.Host))
        {
            throw new ArgumentException("Chỉ hỗ trợ tải carousel từ domain instagram.com.");
        }

        using var response = await SendSafeGetAsync(validatedUri, sendInstagramCookies: true, ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("Instagram post fetch returned HTTP {StatusCode}.", (int)response.StatusCode);
            throw new InvalidOperationException("Không thể tải bài viết Instagram. Hãy kiểm tra cookies.txt hoặc quyền xem bài viết.");
        }

        var htmlBytes = await ReadBoundedBytesAsync(response.Content, MaxArticleBytes, ct);
        var html = Encoding.UTF8.GetString(htmlBytes);

        var caption = string.Empty;
        var descMatch = OgDescRegex.Match(html);
        if (descMatch.Success)
        {
            caption = WebUtility.HtmlDecode(descMatch.Groups[1].Value).Trim();
        }

        var imageUrls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in DisplayUrlRegex.Matches(html))
        {
            var unescaped = m.Groups[1].Value.Replace("\\/", "/").Replace("\\u0026", "&");
            if (seen.Add(unescaped))
            {
                imageUrls.Add(unescaped);
                if (imageUrls.Count >= MaxCarouselImages)
                {
                    break;
                }
            }
        }

        if (imageUrls.Count == 0)
        {
            var ogImg = OgImageRegex.Match(html);
            if (ogImg.Success)
            {
                imageUrls.Add(WebUtility.HtmlDecode(ogImg.Groups[1].Value));
            }
        }

        if (imageUrls.Count == 0 && string.IsNullOrWhiteSpace(caption))
        {
            throw new InvalidOperationException("Instagram không trả về ảnh hoặc nội dung cho bài viết này (có thể cần cập nhật cookies.txt).");
        }

        var tempDir = Path.Combine(Path.GetTempPath(), $"reel_obs_img_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var savedImages = new List<string>();

        try
        {
            var index = 1;
            foreach (var imgUrl in imageUrls.Take(MaxCarouselImages))
            {
                try
                {
                    var imgUri = await _mediaService.ValidatePublicUriAsync(imgUrl, requireVideoAllowlist: false, ct);
                    using var imgRes = await SendSafeGetAsync(imgUri, sendInstagramCookies: false, ct);
                    if (!imgRes.IsSuccessStatusCode)
                    {
                        continue;
                    }
                    var imgBytes = await ReadBoundedBytesAsync(imgRes.Content, MaxImageBytes, ct);
                    if (imgBytes.Length == 0)
                    {
                        continue;
                    }
                    var ext = GetImageExtension(imgRes.Content.Headers.ContentType?.MediaType);
                    var filePath = Path.Combine(tempDir, $"slide_{index++}{ext}");
                    await File.WriteAllBytesAsync(filePath, imgBytes, ct);
                    savedImages.Add(filePath);
                }
                catch
                {
                    // Skip unreadable slide and continue with remaining slides
                }
            }

            if (savedImages.Count == 0 && string.IsNullOrWhiteSpace(caption))
            {
                throw new InvalidOperationException("Không tải được ảnh nào từ bài viết Instagram này.");
            }

            return new DownloadedCarouselSession(tempDir, savedImages, caption);
        }
        catch
        {
            MediaService.SafeDeleteDirectory(tempDir);
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendSafeGetAsync(Uri initialUri, bool sendInstagramCookies, CancellationToken ct)
    {
        var currentUri = initialUri;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
            req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            req.Headers.TryAddWithoutValidation("Accept-Language", "vi-VN,vi;q=0.9,en;q=0.8");

            // Cookie isolation: ONLY attach Instagram cookies when host is instagram.com.
            if (sendInstagramCookies && MediaService.IsInstagramHost(currentUri.Host))
            {
                var cookieHeader = BuildInstagramCookieHeader();
                if (!string.IsNullOrEmpty(cookieHeader))
                {
                    req.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
                }
            }

            var response = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)response.StatusCode;
            if (code is >= 300 and < 400 && response.Headers.Location is not null)
            {
                var nextUri = response.Headers.Location.IsAbsoluteUri
                    ? response.Headers.Location
                    : new Uri(currentUri, response.Headers.Location);
                response.Dispose();

                // Anti-SSRF: validate every redirect hop against public IP rules.
                currentUri = await _mediaService.ValidatePublicUriAsync(nextUri.AbsoluteUri, requireVideoAllowlist: false, ct);
                continue;
            }

            return response;
        }

        throw new InvalidOperationException("Trang web chuyển hướng quá nhiều lần.");
    }

    private string BuildInstagramCookieHeader()
    {
        var cookiesPath = _mediaService.ResolveCookiesPath();
        if (string.IsNullOrEmpty(cookiesPath) || !File.Exists(cookiesPath))
        {
            return string.Empty;
        }

        var pairs = new List<string>();
        foreach (var rawLine in File.ReadLines(cookiesPath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }
            var parts = line.Split('\t');
            if (parts.Length < 7)
            {
                continue;
            }
            var domain = parts[0].Trim().TrimStart('.').ToLowerInvariant();
            if (!MediaService.IsInstagramHost(domain))
            {
                continue;
            }
            var name = parts[5].Trim();
            var value = parts[6].Trim();
            if (!string.IsNullOrEmpty(name))
            {
                pairs.Add($"{name}={value}");
            }
        }
        return string.Join("; ", pairs);
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read == 0)
            {
                break;
            }
            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException("Nội dung tải về vượt quá giới hạn kích thước cho phép.");
            }
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static string GetImageExtension(string? mimeType) => (mimeType?.ToLowerInvariant()) switch
    {
        "image/png" => ".png",
        "image/webp" => ".webp",
        _ => ".jpg"
    };
}

public sealed class DownloadedCarouselSession : IDisposable
{
    public string TempDirectory { get; }
    public List<string> ImagePaths { get; }
    public string Caption { get; }

    public DownloadedCarouselSession(string tempDirectory, List<string> imagePaths, string caption)
    {
        TempDirectory = tempDirectory;
        ImagePaths = imagePaths;
        Caption = caption;
    }

    public void Dispose()
    {
        MediaService.SafeDeleteDirectory(TempDirectory);
    }
}
