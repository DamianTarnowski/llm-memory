using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memory.Api;
using Memory.Domain;
using Microsoft.AspNetCore.Http;

namespace Memory.Api.Tests;

public sealed class BackupAndSecurityTests
{
    [Fact]
    public void BackupArchiveVerifier_AcceptsValidSha256Archive_And_FailsClosedOnTamper()
    {
        var notesBytes = Encoding.UTF8.GetBytes("""[{"id":"11111111-1111-1111-1111-111111111111","content":"Use .NET 11 GA"}]""");
        var mdBytes = Encoding.UTF8.GetBytes("---\nkind: Fact\n---\n\nUse .NET 11 GA");

        var goodZip = BuildZip(
            new Dictionary<string, byte[]>
            {
                ["notes.json"] = notesBytes,
                ["notes-md/2026-11-29_fact_use-net-11.md"] = mdBytes,
            },
            manifest: new
            {
                schemaVersion = 1,
                generatedAt = DateTimeOffset.UtcNow,
                counts = new { notes = 2, activeNotes = 1 },
                fileSha256 = new Dictionary<string, string>
                {
                    ["notes.json"] = Convert.ToHexStringLower(SHA256.HashData(notesBytes)),
                    ["notes-md/2026-11-29_fact_use-net-11.md"] = Convert.ToHexStringLower(SHA256.HashData(mdBytes)),
                },
            });

        using (var ms = new MemoryStream(goodZip))
        {
            var report = BackupArchiveVerifier.Verify(ms);
            Assert.True(report.IsValid);
            Assert.Equal(BackupVerificationStatus.Valid, report.Status);
            Assert.Equal(2, report.VerifiedFileCount);
            Assert.Equal(2, report.TotalNotes);
            Assert.Equal(1, report.ActiveNotes);
            Assert.Empty(report.Errors);
        }

        // Flip 1 character in notes.json while keeping original manifest hash -> MUST fail closed
        var tamperedNotes = Encoding.UTF8.GetBytes("""[{"id":"11111111-1111-1111-1111-111111111111","content":"Use .NET 10 GA"}]""");
        var tamperedZip = BuildZip(
            new Dictionary<string, byte[]>
            {
                ["notes.json"] = tamperedNotes,
                ["notes-md/2026-11-29_fact_use-net-11.md"] = mdBytes,
            },
            manifest: new
            {
                schemaVersion = 1,
                generatedAt = DateTimeOffset.UtcNow,
                counts = new { notes = 2, activeNotes = 1 },
                fileSha256 = new Dictionary<string, string>
                {
                    ["notes.json"] = Convert.ToHexStringLower(SHA256.HashData(notesBytes)),
                    ["notes-md/2026-11-29_fact_use-net-11.md"] = Convert.ToHexStringLower(SHA256.HashData(mdBytes)),
                },
            });

        using (var ms = new MemoryStream(tamperedZip))
        {
            var report = BackupArchiveVerifier.Verify(ms);
            Assert.False(report.IsValid);
            Assert.Equal(BackupVerificationStatus.Invalid, report.Status);
            Assert.Contains(report.Errors, e => e.Contains("SHA-256 mismatch", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void BackupArchiveVerifier_FailsClosed_OnMissingManifest_EmptyHashes_Or_PathTraversal()
    {
        var noManifest = BuildZip(new Dictionary<string, byte[]> { ["notes.json"] = Encoding.UTF8.GetBytes("[]") }, manifest: null);
        using (var ms = new MemoryStream(noManifest))
        {
            var r = BackupArchiveVerifier.Verify(ms);
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("manifest.json", StringComparison.OrdinalIgnoreCase));
        }

        var emptyHashes = BuildZip(
            new Dictionary<string, byte[]> { ["notes.json"] = Encoding.UTF8.GetBytes("[]") },
            manifest: new { schemaVersion = 1, fileSha256 = new Dictionary<string, string>() });
        using (var ms = new MemoryStream(emptyHashes))
        {
            var r = BackupArchiveVerifier.Verify(ms);
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("empty", StringComparison.OrdinalIgnoreCase));
        }

        var traversal = BuildZip(
            new Dictionary<string, byte[]>(),
            manifest: new
            {
                schemaVersion = 1,
                fileSha256 = new Dictionary<string, string>
                {
                    ["../evil.json"] = new string('a', 64),
                },
            });
        using (var ms = new MemoryStream(traversal))
        {
            var r = BackupArchiveVerifier.Verify(ms);
            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("Unsafe entry path", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void SlackWebhookSignature_FailsClosedInProduction_And_VerifiesValidHmac()
    {
        var now = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        const string secret = "slack_signing_secret_test_2026";
        const string body = """{"type":"url_verification","challenge":"abc123"}""";

        // 1. Production without signing secret -> fail-closed 503
        var prodMissing = WebhookEndpoints.ValidateSlackSignature(null, isProduction: true, null, null, body, now);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, prodMissing.StatusCode);

        // 2. Development without signing secret -> allowed 200
        var devMissing = WebhookEndpoints.ValidateSlackSignature(null, isProduction: false, null, null, body, now);
        Assert.Equal(StatusCodes.Status200OK, devMissing.StatusCode);

        // 3. Configured secret with missing headers -> 401
        var noHeaders = WebhookEndpoints.ValidateSlackSignature(secret, isProduction: true, null, null, body, now);
        Assert.Equal(StatusCodes.Status401Unauthorized, noHeaders.StatusCode);

        // 4. Stale timestamp (> 300s replay window) -> 401
        var staleTs = now.AddMinutes(-10).ToUnixTimeSeconds().ToString();
        var staleSig = SignSlack(secret, staleTs, body);
        var stale = WebhookEndpoints.ValidateSlackSignature(secret, isProduction: true, staleTs, staleSig, body, now);
        Assert.Equal(StatusCodes.Status401Unauthorized, stale.StatusCode);

        // 5. Wrong HMAC -> 401
        var freshTs = now.ToUnixTimeSeconds().ToString();
        var badSig = WebhookEndpoints.ValidateSlackSignature(secret, isProduction: true, freshTs, "v0=" + new string('0', 64), body, now);
        Assert.Equal(StatusCodes.Status401Unauthorized, badSig.StatusCode);

        // 6. Valid fresh HMAC-SHA256 -> 200
        var validSig = SignSlack(secret, freshTs, body);
        var ok = WebhookEndpoints.ValidateSlackSignature(secret, isProduction: true, freshTs, validSig, body, now);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
    }

    [Fact]
    public void BackupArchiveVerifier_VerifyFile_FailsClosedOnMissingOrCorruptArchive()
    {
        var missing = BackupArchiveVerifier.VerifyFile(Path.Combine(Path.GetTempPath(), $"does-not-exist-{Guid.NewGuid():N}.zip"));
        Assert.False(missing.IsValid);
        Assert.Equal(BackupVerificationStatus.Invalid, missing.Status);
        Assert.Contains(missing.Errors, e => e.Contains("does not exist", StringComparison.OrdinalIgnoreCase));

        var corruptPath = Path.Combine(Path.GetTempPath(), $"corrupt-backup-{Guid.NewGuid():N}.zip");
        try
        {
            File.WriteAllText(corruptPath, "definitely-not-a-valid-zip-file");
            var corrupt = BackupArchiveVerifier.VerifyFile(corruptPath);
            Assert.False(corrupt.IsValid);
            Assert.Equal(BackupVerificationStatus.Invalid, corrupt.Status);
            Assert.NotEmpty(corrupt.Errors);
        }
        finally
        {
            try { File.Delete(corruptPath); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void BackupArchiveVerifier_FailsClosedOnMissingReferencedPayloadEntry()
    {
        var zipWithMissingFile = BuildZip(
            new Dictionary<string, byte[]>(),
            manifest: new
            {
                schemaVersion = 1,
                generatedAt = DateTimeOffset.UtcNow,
                counts = new { notes = 1, activeNotes = 1 },
                fileSha256 = new Dictionary<string, string>
                {
                    ["notes.json"] = new string('a', 64),
                },
            });

        using var ms = new MemoryStream(zipWithMissingFile);
        var report = BackupArchiveVerifier.Verify(ms);
        Assert.False(report.IsValid);
        Assert.Equal(BackupVerificationStatus.Invalid, report.Status);
        Assert.Contains(report.Errors, e => e.Contains("Missing archived payload", StringComparison.OrdinalIgnoreCase));
    }

    private static string SignSlack(string secret, string ts, string body)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return "v0=" + Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes($"v0:{ts}:{body}")));
    }

    private static byte[] BuildZip(Dictionary<string, byte[]> files, object? manifest)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in files)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = entry.Open();
                s.Write(data, 0, data.Length);
            }
            if (manifest is not null)
            {
                var entry = zip.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using var s = entry.Open();
                JsonSerializer.Serialize(s, manifest);
            }
        }
        return ms.ToArray();
    }
}
