using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ReelToObsidian.Backend.Models;

namespace ReelToObsidian.Backend.Services;

public sealed class VaultSyncService
{
    public const string IndexFilename = "Knowledge Index.md";
    private const string IndexStartMarker = "<!-- AUTO-INDEX:START -->";
    private const string IndexEndMarker = "<!-- AUTO-INDEX:END -->";

    private static readonly Regex InvalidFilenameChars = new(@"[<>:""/\\|?*\x00-\x1f]", RegexOptions.Compiled);
    private static readonly Regex MultiSpaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex FrontmatterRegex = new(@"^---\s*\r?\n(.*?)\r?\n---", RegexOptions.Singleline | RegexOptions.Compiled);

    private readonly string _vaultPath;
    private readonly string _notesDir;
    private readonly string _dataDir;
    private readonly string _backupDir;
    private readonly string _connectionString;

    public VaultSyncService(VaultOptions vaultOptions, StorageOptions storageOptions, IWebHostEnvironment env)
    {
        var baseDir = env.ContentRootPath;

        if (string.IsNullOrWhiteSpace(vaultOptions.Path))
        {
            var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            _vaultPath = Path.GetFullPath(Path.Combine(userHome, "Documents", "KnowledgeVault"));
        }
        else
        {
            _vaultPath = Path.GetFullPath(vaultOptions.Path);
        }

        var targetFolder = vaultOptions.TargetFolder.Trim().Trim('/', '\\');
        if (string.IsNullOrEmpty(targetFolder) || targetFolder.Split(['/', '\\']).Contains(".."))
        {
            throw new ArgumentException("Vault:TargetFolder không hợp lệ.");
        }

        _notesDir = Path.GetFullPath(Path.Combine(_vaultPath, targetFolder));
        if (!IsPathInside(_notesDir, _vaultPath))
        {
            throw new ArgumentException("Vault:TargetFolder phải nằm bên trong Vault:Path.");
        }

        _dataDir = string.IsNullOrWhiteSpace(storageOptions.DataDir)
            ? Path.GetFullPath(Path.Combine(baseDir, "data"))
            : Path.IsPathRooted(storageOptions.DataDir)
                ? Path.GetFullPath(storageOptions.DataDir)
                : Path.GetFullPath(Path.Combine(baseDir, storageOptions.DataDir));

        _backupDir = Path.Combine(_dataDir, ".backup");
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_backupDir);

        var dbPath = Path.Combine(_dataDir, "cache.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        InitDatabase();
    }

    public bool VaultExists() => Directory.Exists(_vaultPath);
    public bool NotesDirExists() => Directory.Exists(_notesDir);

    private SqliteConnection CreateConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    private void InitDatabase()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS note_embeddings (
                note_name TEXT PRIMARY KEY,
                content_hash TEXT NOT NULL,
                embedding_json TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS pending_jobs (
                job_id TEXT PRIMARY KEY,
                payload_json TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    public List<string> ListNoteFiles()
    {
        if (!Directory.Exists(_notesDir))
        {
            return [];
        }

        return Directory.GetFiles(_notesDir, "*.md", SearchOption.AllDirectories)
            .Where(p =>
            {
                var rel = Path.GetRelativePath(_notesDir, p);
                if (string.Equals(rel, IndexFilename, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
                var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                // Ignore hidden directories/files (e.g. .obsidian, .trash)
                return !parts.Any(seg => seg.StartsWith('.'));
            })
            .OrderBy(p => GetRelativeNoteName(p), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<string> GetExistingFolders()
    {
        if (!Directory.Exists(_notesDir))
        {
            return [];
        }

        return Directory.GetDirectories(_notesDir, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('.'))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private string GetRelativeNoteName(string fullPath)
    {
        return Path.GetRelativePath(_notesDir, fullPath).Replace('\\', '/');
    }

    public List<string> GetExistingTags(int maxTags = 50)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var filePath in ListNoteFiles())
        {
            try
            {
                var content = File.ReadAllText(filePath, Encoding.UTF8);
                foreach (var tag in ExtractFrontmatterTags(content))
                {
                    var normalized = tag.Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(normalized))
                    {
                        counts[normalized] = counts.TryGetValue(normalized, out var c) ? c + 1 : 1;
                    }
                }
            }
            catch
            {
                // Ignore unreadable note while scanning tags
            }
        }

        return counts
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(Math.Max(1, maxTags))
            .Select(kv => kv.Key)
            .ToList();
    }

    public int CountIndexedNotes()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM note_embeddings;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public int CountPendingJobs()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pending_jobs;";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public async Task<int> SyncEmbeddingsAsync(Func<string, CancellationToken, Task<float[]>> embedAsync, CancellationToken ct)
    {
        var noteFiles = ListNoteFiles();
        var currentNames = noteFiles.Select(GetRelativeNoteName).ToHashSet(StringComparer.Ordinal);
        var updatedCount = 0;

        var cachedHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var conn = CreateConnection())
        {
            using (var selectCmd = conn.CreateCommand())
            {
                selectCmd.CommandText = "SELECT note_name, content_hash FROM note_embeddings;";
                using var reader = selectCmd.ExecuteReader();
                while (reader.Read())
                {
                    cachedHashes[reader.GetString(0)] = reader.GetString(1);
                }
            }

            foreach (var stale in cachedHashes.Keys.Where(k => !currentNames.Contains(k)).ToList())
            {
                using var delCmd = conn.CreateCommand();
                delCmd.CommandText = "DELETE FROM note_embeddings WHERE note_name = $name;";
                delCmd.Parameters.AddWithValue("$name", stale);
                delCmd.ExecuteNonQuery();
            }
        }

        foreach (var filePath in noteFiles)
        {
            var noteName = GetRelativeNoteName(filePath);
            var content = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct);
            var contentHash = ComputeSha256(content);

            if (cachedHashes.TryGetValue(noteName, out var existingHash) && existingHash == contentHash)
            {
                continue;
            }

            var embedding = await embedAsync(content, ct);
            UpsertEmbeddingRow(noteName, contentHash, embedding);
            updatedCount++;
        }

        return updatedCount;
    }

    public async Task<List<SimilarityMatch>> FindTopSimilarAsync(float[] queryEmbedding, int topK, CancellationToken ct)
    {
        var rows = new List<(string NoteName, float[] Vector)>();
        using (var conn = CreateConnection())
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT note_name, embedding_json FROM note_embeddings;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(0);
                var vec = JsonSerializer.Deserialize<float[]>(reader.GetString(1));
                if (vec is { Length: > 0 })
                {
                    rows.Add((name, vec));
                }
            }
        }

        var matches = new List<SimilarityMatch>();
        foreach (var (noteName, vector) in rows)
        {
            var notePath = TryResolveNotePath(noteName);
            if (notePath is null || !File.Exists(notePath))
            {
                continue;
            }

            var score = Math.Round(CosineSimilarity(queryEmbedding, vector), 4);
            var content = await File.ReadAllTextAsync(notePath, Encoding.UTF8, ct);
            matches.Add(new SimilarityMatch(noteName, Path.GetFileNameWithoutExtension(notePath), score, content));
        }

        return matches
            .OrderByDescending(m => m.Score)
            .Take(Math.Max(1, topK))
            .ToList();
    }

    public void UpsertEmbeddingRow(string noteName, string contentHash, float[] embedding)
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO note_embeddings (note_name, content_hash, embedding_json, updated_at)
            VALUES ($name, $hash, $vec, $updated)
            ON CONFLICT(note_name) DO UPDATE SET
                content_hash = excluded.content_hash,
                embedding_json = excluded.embedding_json,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$name", noteName);
        cmd.Parameters.AddWithValue("$hash", contentHash);
        cmd.Parameters.AddWithValue("$vec", JsonSerializer.Serialize(embedding));
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public async Task<string> CreateNoteAsync(
        string title,
        string content,
        string? folder,
        Func<string, CancellationToken, Task<float[]>>? embedAsync,
        CancellationToken ct)
    {
        var safeFolder = SanitizeFolderName(folder);
        var targetDir = Path.GetFullPath(Path.Combine(_notesDir, safeFolder));
        if (!IsPathInside(targetDir, _notesDir))
        {
            throw new ArgumentException("Thư mục phân loại không hợp lệ.");
        }

        Directory.CreateDirectory(targetDir);
        var stem = SanitizeFilename(title);
        var candidatePath = Path.Combine(targetDir, $"{stem}.md");
        var counter = 2;
        while (File.Exists(candidatePath))
        {
            candidatePath = Path.Combine(targetDir, $"{stem} ({counter}).md");
            counter++;
        }

        var normalized = NormalizeNewlines(content);
        await AtomicWriteTextAsync(candidatePath, normalized, ct);
        await UpdateKnowledgeIndexAsync(ct);

        var relName = GetRelativeNoteName(candidatePath);
        if (embedAsync is not null)
        {
            var embedding = await embedAsync(normalized, ct);
            UpsertEmbeddingRow(relName, ComputeSha256(normalized), embedding);
        }

        return relName;
    }

    public async Task<(string SavedNote, string BackupFile)> MergeNoteAsync(
        string targetNoteName,
        string content,
        Func<string, CancellationToken, Task<float[]>>? embedAsync,
        CancellationToken ct)
    {
        var targetPath = ResolveStrictNotePath(targetNoteName);
        if (!File.Exists(targetPath))
        {
            throw new FileNotFoundException("Không tìm thấy ghi chú gốc cần hợp nhất.");
        }

        var backupFileName = $"{Path.GetFileNameWithoutExtension(targetPath)}_{DateTime.Now:yyyyMMdd_HHmmss_ffffff}.md";
        var backupPath = Path.Combine(_backupDir, backupFileName);
        File.Copy(targetPath, backupPath, overwrite: false);

        var normalized = NormalizeNewlines(content);
        await AtomicWriteTextAsync(targetPath, normalized, ct);
        await UpdateKnowledgeIndexAsync(ct);

        var savedName = GetRelativeNoteName(targetPath);
        if (embedAsync is not null)
        {
            var embedding = await embedAsync(normalized, ct);
            UpsertEmbeddingRow(savedName, ComputeSha256(normalized), embedding);
        }

        return (savedName, backupFileName);
    }

    public async Task UpdateKnowledgeIndexAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_notesDir);
        var indexPath = Path.Combine(_notesDir, IndexFilename);
        var noteFiles = ListNoteFiles();

        string autoBlock;
        if (noteFiles.Count > 0)
        {
            var grouped = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var note in noteFiles)
            {
                var rel = GetRelativeNoteName(note);
                var slashIdx = rel.IndexOf('/');
                var groupName = slashIdx > 0 ? rel[..slashIdx] : "General";

                var raw = await File.ReadAllTextAsync(note, Encoding.UTF8, ct);
                var tags = ExtractFrontmatterTags(raw);
                var stem = Path.GetFileNameWithoutExtension(note);
                var entry = $"[[{stem}]]";
                if (tags.Count > 0)
                {
                    var suffix = string.Join(" ", tags.Select(t => $"`#{t}`"));
                    entry = $"- {entry} — {suffix}";
                }
                else
                {
                    entry = $"- {entry}";
                }

                if (!grouped.TryGetValue(groupName, out var list))
                {
                    list = [];
                    grouped[groupName] = list;
                }
                list.Add(entry);
            }

            var sections = new List<string>();
            foreach (var (groupName, entries) in grouped)
            {
                sections.Add($"### {groupName}\n" + string.Join("\n", entries));
            }
            autoBlock = string.Join("\n\n", sections);
        }
        else
        {
            autoBlock = "_Chưa có ghi chú nào. Hãy phân tích và xác nhận một nội dung từ Floating Mini-Popup để bắt đầu._";
        }

        var replacement = $"{IndexStartMarker}\n{autoBlock}\n{IndexEndMarker}";
        string updated;
        if (File.Exists(indexPath))
        {
            var existing = await File.ReadAllTextAsync(indexPath, Encoding.UTF8, ct);
            var startIdx = existing.IndexOf(IndexStartMarker, StringComparison.Ordinal);
            var endIdx = existing.IndexOf(IndexEndMarker, StringComparison.Ordinal);
            if (startIdx >= 0 && endIdx > startIdx)
            {
                var afterEnd = endIdx + IndexEndMarker.Length;
                updated = existing[..startIdx] + replacement + existing[afterEnd..];
            }
            else
            {
                updated = existing.TrimEnd() + $"\n\n## Danh sách kiến thức\n\n{replacement}\n";
            }
        }
        else
        {
            updated = $"""
                ---
                tags:
                  - index
                  - knowledge
                ---

                # Knowledge Index

                > Danh mục tổng hợp các ghi chú kiến thức thuần túy được đồng bộ từ `reel-to-obsidian`.
                > Mỗi ghi chú chỉ lưu nội dung kiến thức (không lưu URL nguồn, `reel_id` hay metadata mạng xã hội).

                ## Danh sách kiến thức

                {replacement}
                """.Replace("\r\n", "\n") + "\n";
        }

        await AtomicWriteTextAsync(indexPath, updated, ct);
    }

    // --- Pending jobs persistence (pure knowledge only: no URL / reel_id) ---

    public void SavePendingJob(PendingJobPayload payload)
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pending_jobs (job_id, payload_json, created_at)
            VALUES ($id, $json, $created)
            ON CONFLICT(job_id) DO UPDATE SET
                payload_json = excluded.payload_json,
                created_at = excluded.created_at;
            """;
        cmd.Parameters.AddWithValue("$id", payload.JobId);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(payload));
        cmd.Parameters.AddWithValue("$created", payload.CreatedAt);
        cmd.ExecuteNonQuery();
    }

    public List<PendingJobPayload> ListPendingJobs()
    {
        var items = new List<PendingJobPayload>();
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM pending_jobs ORDER BY created_at DESC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var payload = JsonSerializer.Deserialize<PendingJobPayload>(reader.GetString(0));
            if (payload is not null)
            {
                items.Add(payload);
            }
        }
        return items;
    }

    public PendingJobPayload? GetPendingJob(string jobId)
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM pending_jobs WHERE job_id = $id;";
        cmd.Parameters.AddWithValue("$id", jobId);
        var json = cmd.ExecuteScalar() as string;
        return json is null ? null : JsonSerializer.Deserialize<PendingJobPayload>(json);
    }

    public void DeletePendingJob(string jobId)
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM pending_jobs WHERE job_id = $id;";
        cmd.Parameters.AddWithValue("$id", jobId);
        cmd.ExecuteNonQuery();
    }

    private string ResolveStrictNotePath(string noteName)
    {
        var resolved = TryResolveNotePath(noteName);
        if (resolved is null)
        {
            throw new ArgumentException("Tên ghi chú không hợp lệ hoặc nằm ngoài thư mục cho phép.");
        }
        return resolved;
    }

    private string? TryResolveNotePath(string noteName)
    {
        if (string.IsNullOrWhiteSpace(noteName) || noteName.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var normalized = noteName.Trim().Replace('\\', '/').TrimStart('/');
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 2)
        {
            return null;
        }
        if (parts.Any(p => p.StartsWith('.') || p.Contains(':')))
        {
            return null;
        }

        var filePart = parts[^1];
        if (string.Equals(filePart, IndexFilename, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (!filePart.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            parts[^1] = $"{filePart}.md";
        }

        var fullPath = Path.GetFullPath(Path.Combine([_notesDir, .. parts]));
        return IsPathInside(fullPath, _notesDir) ? fullPath : null;
    }

    public static string SanitizeFolderName(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return "General";
        }

        var trimmed = folder.Trim();
        if (trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            trimmed.Contains(':'))
        {
            throw new ArgumentException("Tên thư mục không được chứa đường dẫn hoặc ký tự '..'.");
        }

        var cleaned = InvalidFilenameChars.Replace(trimmed, " ");
        cleaned = MultiSpaces.Replace(cleaned, " ").Trim().Trim('.');
        if (string.IsNullOrEmpty(cleaned) || cleaned.Length > 60)
        {
            throw new ArgumentException("Tên thư mục không hợp lệ hoặc quá dài.");
        }
        return cleaned;
    }

    private static bool IsPathInside(string candidate, string root)
    {
        var rootWithSep = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return candidate.Equals(root, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
    }

    public static string SanitizeFilename(string title)
    {
        var cleaned = InvalidFilenameChars.Replace(title, " ");
        cleaned = MultiSpaces.Replace(cleaned, " ").Trim().TrimEnd('.');
        return string.IsNullOrEmpty(cleaned) ? "Ghi chu kien thuc" : cleaned;
    }

    public static double CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == 0 || b.Length == 0 || a.Length != b.Length)
        {
            return 0.0;
        }

        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        if (normA == 0 || normB == 0)
        {
            return 0.0;
        }

        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    public static List<string> ExtractFrontmatterTags(string markdown)
    {
        var match = FrontmatterRegex.Match(markdown);
        if (!match.Success)
        {
            return [];
        }

        var tags = new List<string>();
        var inTags = false;
        foreach (var rawLine in match.Groups[1].Value.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var stripped = line.Trim();
            if (stripped.StartsWith("tags:", StringComparison.Ordinal))
            {
                inTags = true;
                var inline = stripped["tags:".Length..].Trim();
                if (inline.StartsWith('[') && inline.EndsWith(']'))
                {
                    foreach (var part in inline[1..^1].Split(','))
                    {
                        var tag = part.Trim().Trim('\'', '"');
                        if (!string.IsNullOrEmpty(tag))
                        {
                            tags.Add(tag);
                        }
                    }
                    inTags = false;
                }
                continue;
            }

            if (inTags)
            {
                if (stripped.StartsWith("- ", StringComparison.Ordinal))
                {
                    var tag = stripped[2..].Trim().Trim('\'', '"');
                    if (!string.IsNullOrEmpty(tag))
                    {
                        tags.Add(tag);
                    }
                }
                else if (!string.IsNullOrEmpty(stripped) && !char.IsWhiteSpace(line[0]))
                {
                    inTags = false;
                }
            }
        }
        return tags;
    }

    private static string ComputeSha256(string content)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string NormalizeNewlines(string content)
    {
        return content.Replace("\r\n", "\n").TrimEnd() + "\n";
    }

    private static async Task AtomicWriteTextAsync(string targetPath, string content, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(targetPath)!;
        var tmpPath = Path.Combine(dir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tmpPath, content, new UTF8Encoding(false), ct);
            File.Move(tmpPath, targetPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tmpPath))
            {
                try { File.Delete(tmpPath); } catch { /* ignore */ }
            }
            throw;
        }
    }
}
