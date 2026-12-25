using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Memory.Domain;

public enum BackupVerificationStatus
{
    Valid,
    Invalid,
}

public sealed record BackupVerificationReport(
    BackupVerificationStatus Status,
    bool IsValid,
    int SchemaVersion,
    int VerifiedFileCount,
    int TotalNotes,
    int ActiveNotes,
    DateTimeOffset? GeneratedAt,
    IReadOnlyList<string> Errors);

/// <summary>
/// Cryptographically verifies tenant backup ZIP archives produced by <c>/api/backup/download</c>.
/// Fails closed if <c>manifest.json</c> is missing, lacks SHA-256 file hashes, or if any listed
/// payload entry is missing or tampered by even a single byte.
/// </summary>
public static class BackupArchiveVerifier
{
    public static BackupVerificationReport VerifyFile(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            return Invalid("Backup archive file does not exist.");

        try
        {
            using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Verify(fs);
        }
        catch (Exception ex)
        {
            return Invalid($"Unable to open backup archive: {ex.Message}");
        }
    }

    public static BackupVerificationReport Verify(Stream zipStream)
    {
        if (zipStream is null)
            return Invalid("Backup archive stream is null.");

        try
        {
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            var manifestEntry = archive.GetEntry("manifest.json");
            if (manifestEntry is null)
                return Invalid("Backup archive is missing manifest.json.");

            using var manifestStream = manifestEntry.Open();
            using var doc = JsonDocument.Parse(manifestStream);
            var root = doc.RootElement;

            if (!root.TryGetProperty("schemaVersion", out var svEl) || svEl.ValueKind != JsonValueKind.Number)
                return Invalid("manifest.json is missing a numeric schemaVersion.");
            var schemaVersion = svEl.GetInt32();
            if (schemaVersion < 1)
                return Invalid($"Unsupported backup schemaVersion '{schemaVersion}'.");

            DateTimeOffset? generatedAt = null;
            if (root.TryGetProperty("generatedAt", out var genEl) && genEl.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(genEl.GetString(), out var parsedGen))
            {
                generatedAt = parsedGen;
            }

            var totalNotes = 0;
            var activeNotes = 0;
            if (root.TryGetProperty("counts", out var countsEl) && countsEl.ValueKind == JsonValueKind.Object)
            {
                if (countsEl.TryGetProperty("notes", out var nEl) && nEl.ValueKind == JsonValueKind.Number)
                    totalNotes = nEl.GetInt32();
                if (countsEl.TryGetProperty("activeNotes", out var aEl) && aEl.ValueKind == JsonValueKind.Number)
                    activeNotes = aEl.GetInt32();
            }

            if (!root.TryGetProperty("fileSha256", out var hashesEl) || hashesEl.ValueKind != JsonValueKind.Object)
                return Invalid("manifest.json is missing required fileSha256 integrity map (fail-closed).");

            var errors = new List<string>();
            var verifiedCount = 0;

            foreach (var prop in hashesEl.EnumerateObject())
            {
                var fileName = prop.Name;
                var expectedHex = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()?.Trim().ToLowerInvariant()
                    : null;

                if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains("..", StringComparison.Ordinal))
                {
                    errors.Add($"Unsafe entry path in manifest: '{fileName}'.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(expectedHex) || expectedHex.Length != 64)
                {
                    errors.Add($"Malformed SHA-256 hash for '{fileName}'.");
                    continue;
                }

                var entry = archive.GetEntry(fileName);
                if (entry is null)
                {
                    errors.Add($"Missing archived payload '{fileName}'.");
                    continue;
                }

                using var es = entry.Open();
                using var ms = new MemoryStream();
                es.CopyTo(ms);
                var actualHex = Convert.ToHexStringLower(SHA256.HashData(ms.ToArray()));

                if (!CryptographicOperations.FixedTimeEquals(
                        Encoding.ASCII.GetBytes(actualHex),
                        Encoding.ASCII.GetBytes(expectedHex)))
                {
                    errors.Add($"SHA-256 mismatch for '{fileName}': archive appears corrupted or tampered.");
                    continue;
                }

                verifiedCount++;
            }

            if (verifiedCount == 0 && errors.Count == 0)
                errors.Add("manifest.json fileSha256 map is empty (fail-closed).");

            var isValid = errors.Count == 0 && verifiedCount > 0;
            return new BackupVerificationReport(
                isValid ? BackupVerificationStatus.Valid : BackupVerificationStatus.Invalid,
                isValid,
                schemaVersion,
                verifiedCount,
                totalNotes,
                activeNotes,
                generatedAt,
                errors);
        }
        catch (Exception ex)
        {
            return Invalid($"Backup archive could not be parsed: {ex.Message}");
        }
    }

    private static BackupVerificationReport Invalid(string reason) =>
        new(BackupVerificationStatus.Invalid, IsValid: false, SchemaVersion: 0, VerifiedFileCount: 0, TotalNotes: 0, ActiveNotes: 0, GeneratedAt: null, Errors: [reason]);
}
