using System.ComponentModel.DataAnnotations;

namespace TestProject.Models;

/// <summary>Supported columns for sorting directory and search results.</summary>
public enum SortField
{
    Name,
    Type,
    Size,
    Modified
}

/// <summary>Sort order direction.</summary>
public enum SortDirection
{
    Asc,
    Desc
}

/// <summary>Represents a single navigable segment in a breadcrumb trail.</summary>
public sealed record BreadcrumbItem(
    string Name,
    string Path);

/// <summary>Represents a file or directory item returned by the API.</summary>
public sealed record FileSystemEntryResponse(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long? SizeBytes,
    string Extension,
    DateTimeOffset LastModifiedUtc);

/// <summary>Aggregate file and folder statistics for the current view.</summary>
public sealed record ViewStatsResponse(
    int FolderCount,
    int FileCount,
    long TotalSizeBytes);

/// <summary>Response returned when browsing a directory.</summary>
public sealed record BrowseResponse(
    string CurrentPath,
    string? ParentPath,
    IReadOnlyList<BreadcrumbItem> Breadcrumbs,
    ViewStatsResponse Stats,
    int TotalItems,
    int Offset,
    int Limit,
    bool HasMore,
    IReadOnlyList<FileSystemEntryResponse> Entries);

/// <summary>Response returned when searching for files and folders.</summary>
public sealed record SearchResponse(
    string ScopePath,
    string Query,
    ViewStatsResponse Stats,
    bool Truncated,
    long ElapsedMs,
    IReadOnlyList<FileSystemEntryResponse> Entries);

/// <summary>Response returned after uploading one or more files.</summary>
public sealed record UploadResponse(
    string TargetPath,
    IReadOnlyList<FileSystemEntryResponse> Uploaded);

/// <summary>Payload for creating a new directory.</summary>
public sealed record CreateFolderRequest
{
    /// <summary>Relative path of the parent directory (empty for home directory).</summary>
    public string ParentPath { get; init; } = string.Empty;

    /// <summary>Name of the new folder to create.</summary>
    [Required, MaxLength(255)]
    public required string Name { get; init; }
}

/// <summary>Payload for moving or renaming a file or directory.</summary>
public sealed record MoveItemRequest
{
    /// <summary>Relative path of the existing file or directory.</summary>
    [Required]
    public required string SourcePath { get; init; }

    /// <summary>Destination relative path (including target name).</summary>
    [Required]
    public required string DestinationPath { get; init; }

    /// <summary>Whether to overwrite an existing destination item.</summary>
    public bool Overwrite { get; init; }
}

/// <summary>Payload for copying a file or directory.</summary>
public sealed record CopyItemRequest
{
    /// <summary>Relative path of the source file or directory.</summary>
    [Required]
    public required string SourcePath { get; init; }

    /// <summary>Destination relative path (including target name).</summary>
    [Required]
    public required string DestinationPath { get; init; }

    /// <summary>Whether to overwrite an existing destination item.</summary>
    public bool Overwrite { get; init; }
}

/// <summary>Metadata needed by the controller to stream a file download.</summary>
public sealed record DownloadFileDescriptor(
    string FullPath,
    string FileName,
    string ContentType);
