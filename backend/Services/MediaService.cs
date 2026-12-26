using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ReelToObsidian.Backend.Models;

namespace ReelToObsidian.Backend.Services;

public sealed class MediaService
{
    private const int MaxUrlLength = 2048;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(2);

    private readonly MediaOptions _options;
    private readonly string _baseDir;
    private readonly ILogger<MediaService> _logger;

    public MediaService(MediaOptions options, IWebHostEnvironment env, ILogger<MediaService> logger)
    {
        _options = options;
        _baseDir = env.ContentRootPath;
        _logger = logger;
    }

    public string ResolveCookiesPath()
    {
        if (string.IsNullOrWhiteSpace(_options.CookiesPath))
        {
            return string.Empty;
        }

        return Path.IsPathRooted(_options.CookiesPath)
            ? Path.GetFullPath(_options.CookiesPath)
            : Path.GetFullPath(Path.Combine(_baseDir, _options.CookiesPath));
    }

    public bool CookiesFileExists()
    {
        var path = ResolveCookiesPath();
        return !string.IsNullOrEmpty(path) && File.Exists(path);
    }

    public bool IsYtDlpAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _options.YtDlpPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--version");

            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(3000))
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public bool IsAllowedVideoHost(string host)
    {
        var normalizedHost = host.Trim().TrimEnd('.').ToLowerInvariant();
        return _options.AllowedHosts.Any(allowed =>
        {
            var normalized = allowed.Trim().TrimEnd('.').ToLowerInvariant();
            return normalizedHost == normalized || normalizedHost.EndsWith("." + normalized, StringComparison.Ordinal);
        });
    }

    public SourceKind DetectSourceKind(Uri uri)
    {
        var host = uri.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (IsInstagramHost(host) && uri.AbsolutePath.StartsWith("/p/", StringComparison.OrdinalIgnoreCase))
        {
            return SourceKind.InstagramPost;
        }
        return IsAllowedVideoHost(host) ? SourceKind.Video : SourceKind.WebArticle;
    }

    public Task<Uri> ValidateVideoUrlAsync(string? rawUrl, CancellationToken ct)
        => ValidatePublicUriAsync(rawUrl, requireVideoAllowlist: true, ct);

    public async Task<Uri> ValidatePublicUriAsync(string? rawUrl, bool requireVideoAllowlist, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            throw new ArgumentException("URL không được để trống.");
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > MaxUrlLength)
        {
            throw new ArgumentException("URL vượt quá độ dài cho phép.");
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ArgumentException("URL không hợp lệ. Chỉ chấp nhận http:// hoặc https://.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("URL không được chứa thông tin đăng nhập.");
        }

        var host = uri.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host == "localhost" || host.EndsWith(".local", StringComparison.Ordinal))
        {
            throw new ArgumentException("Không chấp nhận URL trỏ về địa chỉ nội bộ.");
        }

        if (requireVideoAllowlist && !IsAllowedVideoHost(host))
        {
            throw new ArgumentException("Domain video chưa nằm trong danh sách cho phép.");
        }

        // Anti-SSRF: verify resolved IP addresses are public (not loopback/private/link-local).
        if (IPAddress.TryParse(host, out var literalIp))
        {
            if (IsDisallowedIp(literalIp))
            {
                throw new ArgumentException("Không chấp nhận URL trỏ về địa chỉ mạng nội bộ.");
            }
        }
        else
        {
            IPAddress[] addresses;
            try
            {
                addresses = await Dns.GetHostAddressesAsync(host, ct);
            }
            catch (SocketException)
            {
                throw new ArgumentException("Không thể phân giải domain của URL.");
            }

            if (addresses.Length == 0 || addresses.Any(IsDisallowedIp))
            {
                throw new ArgumentException("Domain trỏ về địa chỉ IP không được phép.");
            }
        }

        return uri;
    }

    public static bool IsInstagramHost(string host)
    {
        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        return normalized == "instagram.com" || normalized.EndsWith(".instagram.com", StringComparison.Ordinal);
    }

    public async Task<DownloadedVideoSession> DownloadTempVideoAsync(Uri validatedUri, CancellationToken ct)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"reel_obs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var outputTemplate = Path.Combine(tempDir, "video.%(ext)s");
            var psi = new ProcessStartInfo
            {
                FileName = _options.YtDlpPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            psi.ArgumentList.Add("--no-playlist");
            psi.ArgumentList.Add("--quiet");
            psi.ArgumentList.Add("--no-warnings");
            psi.ArgumentList.Add("--format");
            psi.ArgumentList.Add("mp4/best[ext=mp4]/best");
            psi.ArgumentList.Add("--merge-output-format");
            psi.ArgumentList.Add("mp4");
            psi.ArgumentList.Add("--output");
            psi.ArgumentList.Add(outputTemplate);

            // Cookie isolation: ONLY send Instagram cookies.txt to instagram.com hosts.
            var cookiesPath = ResolveCookiesPath();
            if (IsInstagramHost(validatedUri.Host) && !string.IsNullOrEmpty(cookiesPath) && File.Exists(cookiesPath))
            {
                psi.ArgumentList.Add("--cookies");
                psi.ArgumentList.Add(cookiesPath);
            }

            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(validatedUri.AbsoluteUri);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(DownloadTimeout);

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Không khởi chạy được yt-dlp.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                throw new InvalidOperationException("Quá thời gian tải video bằng yt-dlp.");
            }

            await Task.WhenAll(stdoutTask, stderrTask);

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("yt-dlp exited with code {ExitCode} for host {Host}.", process.ExitCode, validatedUri.Host);
                throw new InvalidOperationException("yt-dlp không thể tải video. Hãy kiểm tra cài đặt yt-dlp/ffmpeg hoặc cookies Instagram.");
            }

            var files = Directory.GetFiles(tempDir);
            if (files.Length == 0)
            {
                throw new InvalidOperationException("Không tìm thấy file video sau khi tải.");
            }

            var selected = files.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ".mp4", StringComparison.OrdinalIgnoreCase))
                ?? files.OrderByDescending(f => new FileInfo(f).Length).First();

            return new DownloadedVideoSession(tempDir, selected);
        }
        catch
        {
            SafeDeleteDirectory(tempDir);
            throw;
        }
    }

    private static bool IsDisallowedIp(IPAddress address)
    {
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            {
                return true;
            }
            var bytes = address.GetAddressBytes();
            // fc00::/7 unique local addresses
            if ((bytes[0] & 0xFE) == 0xFC)
            {
                return true;
            }
        }

        return false;
    }

    internal static void SafeDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}

public sealed class DownloadedVideoSession : IDisposable
{
    public string TempDirectory { get; }
    public string VideoFilePath { get; }

    public DownloadedVideoSession(string tempDirectory, string videoFilePath)
    {
        TempDirectory = tempDirectory;
        VideoFilePath = videoFilePath;
    }

    public void Dispose()
    {
        MediaService.SafeDeleteDirectory(TempDirectory);
    }
}
