using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class AttachmentStoreTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
    private static readonly byte[] Gif = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1];
    private static readonly byte[] WebP = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50];

    [Fact]
    public async Task SavesAllowedImageTypesWithSanitizedNamesAndSha256()
    {
        using var dir = new TempDir();
        var store = new AttachmentStore(Options.Create(new EmailInboxOptions()), dir.Path);
        var candidates = new[]
        {
            new EmailAttachmentCandidate(@"..\..\card<img>.png", "image/png", Png),
            new EmailAttachmentCandidate("photo.JPEG", "image/jpeg", Jpeg),
            new EmailAttachmentCandidate("receipt.gif", "image/gif", Gif),
            new EmailAttachmentCandidate("screen.webp", "image/webp", WebP)
        };

        var result = await store.SaveAsync("<20261229@example.com>", candidates);

        Assert.Equal(4, result.Saved.Count);
        Assert.Empty(result.Warnings);
        foreach (var saved in result.Saved)
        {
            Assert.True(saved.IsImage);
            Assert.StartsWith(dir.Path, saved.StoredPath, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(saved.StoredPath));
            Assert.Equal(Convert.ToHexString(SHA256.HashData(
                candidates[result.Saved.IndexOf(saved)].Bytes)), saved.Sha256);
            Assert.DoesNotContain(Path.DirectorySeparatorChar, Path.GetFileName(saved.StoredPath));
            Assert.DoesNotContain("<", saved.FileName);
            Assert.DoesNotContain(">", saved.FileName);
        }
    }

    [Fact]
    public async Task RejectsNonImagesAndSpoofedMagicBytes()
    {
        using var dir = new TempDir();
        var store = new AttachmentStore(Options.Create(new EmailInboxOptions()), dir.Path);
        var candidates = new[]
        {
            new EmailAttachmentCandidate("malware.exe", "application/octet-stream", [0x4D, 0x5A, 1, 2]),
            new EmailAttachmentCandidate("spoofed.png", "image/png", Jpeg),
            new EmailAttachmentCandidate("notes.txt", "text/plain", Png)
        };

        var result = await store.SaveAsync("<msg-2>", candidates);

        Assert.Empty(result.Saved);
        Assert.Equal(3, result.Warnings.Count);
    }

    [Fact]
    public async Task EnforcesFileEmailAndCountCaps()
    {
        using var dir = new TempDir();
        var options = new EmailInboxOptions
        {
            MaxImageBytesPerFile = Png.Length,
            MaxImageBytesPerEmail = Png.Length * 2,
            MaxImagesPerEmail = 2
        };
        var store = new AttachmentStore(Options.Create(options), dir.Path);
        var big = Png.Concat(new byte[10]).ToArray();
        var candidates = new[]
        {
            new EmailAttachmentCandidate("big.png", "image/png", big),
            new EmailAttachmentCandidate("a.png", "image/png", Png),
            new EmailAttachmentCandidate("b.png", "image/png", Png),
            new EmailAttachmentCandidate("c.png", "image/png", Png)
        };

        var result = await store.SaveAsync("<msg-3>", candidates);

        Assert.Equal(2, result.Saved.Count);
        Assert.Equal(2, result.Warnings.Count);
    }

    [Fact]
    public async Task UnsafeMessageIdStaysInsideAttachmentRoot()
    {
        using var dir = new TempDir();
        var store = new AttachmentStore(Options.Create(new EmailInboxOptions()), dir.Path);

        var result = await store.SaveAsync("../../<evil>@id",
            [new EmailAttachmentCandidate("card.png", "image/png", Png)]);

        var saved = Assert.Single(result.Saved);
        Assert.StartsWith(dir.Path + Path.DirectorySeparatorChar, saved.StoredPath,
            StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(saved.StoredPath));
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "nlk-attachments-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }
}
