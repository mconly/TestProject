using System.Text;
using Microsoft.AspNetCore.Http;
using TestProject.Models;
using TestProject.Options;
using TestProject.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace TestProject.Tests;

public sealed class FileSystemServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SafePathResolver _resolver;
    private readonly FileSystemService _service;

    public FileSystemServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"fb-service-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        Directory.CreateDirectory(Path.Combine(_tempRoot, "Docs"));
        Directory.CreateDirectory(Path.Combine(_tempRoot, "Docs", "Archive"));
        File.WriteAllText(Path.Combine(_tempRoot, "readme.txt"), "hello world"); // 11 bytes
        File.WriteAllText(Path.Combine(_tempRoot, "alpha.log"), "12345"); // 5 bytes
        File.WriteAllText(Path.Combine(_tempRoot, "Docs", "report-2026.csv"), "a,b,c"); // 5 bytes
        File.WriteAllText(Path.Combine(_tempRoot, "Docs", "Archive", "report-old.csv"), "old"); // 3 bytes

        _resolver = new SafePathResolver(_tempRoot);
        _service = CreateService();
    }

    private FileSystemService CreateService(Action<FileBrowserOptions>? configure = null)
    {
        var options = new FileBrowserOptions
        {
            RootDirectory = _tempRoot,
            MaxUploadSizeBytes = 1024 * 1024,
            DefaultPageSize = 50,
            MaxSearchResults = 100
        };
        configure?.Invoke(options);
        return new FileSystemService(_resolver, MsOptions.Create(options));
    }

    [Fact]
    public async Task BrowseAsync_ComputesCountsSizesBreadcrumbsAndPagination()
    {
        var page1 = await _service.BrowseAsync(null, SortField.Name, SortDirection.Asc, offset: 0, limit: 2, CancellationToken.None);

        Assert.Equal(string.Empty, page1.CurrentPath);
        Assert.Null(page1.ParentPath);
        Assert.Single(page1.Breadcrumbs);
        Assert.Equal(1, page1.Stats.FolderCount);
        Assert.Equal(2, page1.Stats.FileCount);
        Assert.Equal(16, page1.Stats.TotalSizeBytes);
        Assert.Equal(3, page1.TotalItems);
        Assert.True(page1.HasMore);
        Assert.Equal(2, page1.Entries.Count);
        Assert.True(page1.Entries[0].IsDirectory);
        Assert.Equal("Docs", page1.Entries[0].Name);
        Assert.Equal("alpha.log", page1.Entries[1].Name);

        var page2 = await _service.BrowseAsync(null, SortField.Name, SortDirection.Asc, offset: 2, limit: 2, CancellationToken.None);
        Assert.False(page2.HasMore);
        Assert.Single(page2.Entries);
        Assert.Equal("readme.txt", page2.Entries[0].Name);
    }

    [Fact]
    public async Task SearchAsync_FindsNestedMatchesAndHonorsResultLimit()
    {
        var all = await _service.SearchAsync(null, "REPORT", SortField.Name, SortDirection.Asc, limit: 10, CancellationToken.None);

        Assert.False(all.Truncated);
        Assert.Equal(0, all.Stats.FolderCount);
        Assert.Equal(2, all.Stats.FileCount);
        Assert.Equal(8, all.Stats.TotalSizeBytes);
        Assert.Contains(all.Entries, e => e.RelativePath == "Docs/report-2026.csv");
        Assert.Contains(all.Entries, e => e.RelativePath == "Docs/Archive/report-old.csv");

        var capped = await _service.SearchAsync(null, "report", SortField.Name, SortDirection.Asc, limit: 1, CancellationToken.None);
        Assert.True(capped.Truncated);
        Assert.Single(capped.Entries);
    }

    [Fact]
    public async Task SearchAsync_CancelledToken_ThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            _service.SearchAsync(null, "report", SortField.Name, SortDirection.Asc, limit: 10, cts.Token));
    }

    [Fact]
    public async Task UploadAsync_StreamsFile_EnforcesOverwriteAndSizeLimit()
    {
        var file = CreateFormFile("../injected/uploaded.txt", "streamed payload");

        var uploaded = await _service.UploadAsync("Docs", [file], overwrite: false, CancellationToken.None);
        var entry = Assert.Single(uploaded.Uploaded);
        Assert.Equal("Docs/uploaded.txt", entry.RelativePath);
        Assert.Equal("streamed payload", await File.ReadAllTextAsync(Path.Combine(_tempRoot, "Docs", "uploaded.txt")));

        // Duplicate without overwrite -> 409 Conflict
        await Assert.ThrowsAsync<PathAlreadyExistsException>(() =>
            _service.UploadAsync("Docs", [CreateFormFile("uploaded.txt", "v2")], overwrite: false, CancellationToken.None));

        // Duplicate with overwrite -> succeeds
        await _service.UploadAsync("Docs", [CreateFormFile("uploaded.txt", "v2")], overwrite: true, CancellationToken.None);
        Assert.Equal("v2", await File.ReadAllTextAsync(Path.Combine(_tempRoot, "Docs", "uploaded.txt")));

        // Exceeding MaxUploadSizeBytes -> 413 PayloadTooLarge
        var tightService = CreateService(o => o.MaxUploadSizeBytes = 4);
        await Assert.ThrowsAsync<PayloadTooLargeException>(() =>
            tightService.UploadAsync("Docs", [CreateFormFile("big.txt", "12345")], overwrite: true, CancellationToken.None));
    }

    [Fact]
    public async Task CreateMoveCopyDelete_EndToEndOperationsAndGuards()
    {
        var folder = await _service.CreateFolderAsync(
            new CreateFolderRequest { ParentPath = "", Name = "Work" },
            CancellationToken.None);
        Assert.True(folder.IsDirectory);
        Assert.Equal("Work", folder.RelativePath);

        // Copy directory recursively
        var copiedDir = await _service.CopyAsync(
            new CopyItemRequest { SourcePath = "Docs", DestinationPath = "Work/DocsCopy" },
            CancellationToken.None);
        Assert.Equal("Work/DocsCopy", copiedDir.RelativePath);
        Assert.True(File.Exists(Path.Combine(_tempRoot, "Work", "DocsCopy", "Archive", "report-old.csv")));

        // Reject copying directory into itself
        await Assert.ThrowsAsync<InvalidPathException>(() =>
            _service.CopyAsync(new CopyItemRequest { SourcePath = "Docs", DestinationPath = "Docs/Archive/NestedCopy" }, CancellationToken.None));

        // Move file
        var moved = await _service.MoveAsync(
            new MoveItemRequest { SourcePath = "alpha.log", DestinationPath = "Work/alpha-moved.log" },
            CancellationToken.None);
        Assert.Equal("Work/alpha-moved.log", moved.RelativePath);
        Assert.False(File.Exists(Path.Combine(_tempRoot, "alpha.log")));
        Assert.True(File.Exists(Path.Combine(_tempRoot, "Work", "alpha-moved.log")));

        // Reject moving directory into its own descendant
        await Assert.ThrowsAsync<InvalidPathException>(() =>
            _service.MoveAsync(new MoveItemRequest { SourcePath = "Docs", DestinationPath = "Docs/Archive/Inside" }, CancellationToken.None));

        // Reject deleting non-empty directory when recursive=false
        await Assert.ThrowsAsync<InvalidPathException>(() =>
            _service.DeleteAsync("Work", recursive: false, CancellationToken.None));

        // Reject deleting root
        await Assert.ThrowsAsync<PathAccessDeniedException>(() =>
            _service.DeleteAsync("", recursive: true, CancellationToken.None));

        // Delete recursively succeeds
        await _service.DeleteAsync("Work", recursive: true, CancellationToken.None);
        Assert.False(Directory.Exists(Path.Combine(_tempRoot, "Work")));
    }

    private static IFormFile CreateFormFile(string fileName, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "files", fileName);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
