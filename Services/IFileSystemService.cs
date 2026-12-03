using TestProject.Models;

namespace TestProject.Services;

/// <summary>Provides sandboxed filesystem browsing, search, transfer, and management operations.</summary>
public interface IFileSystemService
{
    Task<BrowseResponse> BrowseAsync(
        string? path,
        SortField sort,
        SortDirection direction,
        int offset,
        int? limit,
        CancellationToken cancellationToken);

    Task<SearchResponse> SearchAsync(
        string? scopePath,
        string query,
        SortField sort,
        SortDirection direction,
        int? limit,
        CancellationToken cancellationToken);

    DownloadFileDescriptor PrepareDownload(string path);

    Task<UploadResponse> UploadAsync(
        string? targetPath,
        IReadOnlyList<IFormFile> files,
        bool overwrite,
        CancellationToken cancellationToken);

    Task<FileSystemEntryResponse> CreateFolderAsync(
        CreateFolderRequest request,
        CancellationToken cancellationToken);

    Task<FileSystemEntryResponse> MoveAsync(
        MoveItemRequest request,
        CancellationToken cancellationToken);

    Task<FileSystemEntryResponse> CopyAsync(
        CopyItemRequest request,
        CancellationToken cancellationToken);

    Task DeleteAsync(
        string path,
        bool recursive,
        CancellationToken cancellationToken);
}
