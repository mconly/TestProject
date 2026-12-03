using System.Diagnostics;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using TestProject.Models;
using TestProject.Options;

namespace TestProject.Services;

/// <summary>
/// High-performance, sandboxed implementation of <see cref="IFileSystemService"/>.
/// Uses lazy enumeration, iterative BFS search with cancellation, and streamed file I/O.
/// </summary>
public sealed class FileSystemService : IFileSystemService
{
    private const int StreamBufferSize = 64 * 1024;

    private static readonly EnumerationOptions SafeEnumerationOptions = new()
    {
        IgnoreInaccessible = true,
        ReturnSpecialDirectories = false,
        AttributesToSkip = 0
    };

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly ISafePathResolver _pathResolver;
    private readonly FileBrowserOptions _options;
    private readonly FileExtensionContentTypeProvider _contentTypeProvider = new();

    public FileSystemService(
        ISafePathResolver pathResolver,
        IOptions<FileBrowserOptions> options)
    {
        _pathResolver = pathResolver;
        _options = options.Value;
    }

    public Task<BrowseResponse> BrowseAsync(
        string? path,
        SortField sort,
        SortDirection direction,
        int offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        var resolved = _pathResolver.Resolve(path);
        var directory = new DirectoryInfo(resolved.FullPath);
        if (!directory.Exists)
        {
            throw new PathNotFoundException($"Directory '{resolved.RelativePath}' was not found.");
        }

        var safeOffset = Math.Max(0, offset);
        var safeLimit = Math.Clamp(limit ?? _options.DefaultPageSize, 1, Math.Max(1, _options.MaxPageSize));

        var allEntries = new List<FileSystemEntryResponse>();
        var folderCount = 0;
        var fileCount = 0;
        long totalSizeBytes = 0;
        var seen = 0;

        foreach (var info in directory.EnumerateFileSystemInfos("*", SafeEnumerationOptions))
        {
            if ((++seen & 63) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (_pathResolver.IsEscapingSymlink(info))
            {
                continue;
            }

            var entry = ToEntryResponse(info);
            allEntries.Add(entry);

            if (entry.IsDirectory)
            {
                folderCount++;
            }
            else
            {
                fileCount++;
                totalSizeBytes += entry.SizeBytes ?? 0;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var sorted = SortEntries(allEntries, sort, direction);
        var page = sorted.Skip(safeOffset).Take(safeLimit).ToList();
        var hasMore = safeOffset + page.Count < sorted.Count;

        var response = new BrowseResponse(
            CurrentPath: resolved.RelativePath,
            ParentPath: GetParentPath(resolved.RelativePath),
            Breadcrumbs: BuildBreadcrumbs(resolved.RelativePath),
            Stats: new ViewStatsResponse(folderCount, fileCount, totalSizeBytes),
            TotalItems: sorted.Count,
            Offset: safeOffset,
            Limit: safeLimit,
            HasMore: hasMore,
            Entries: page);

        return Task.FromResult(response);
    }

    public Task<SearchResponse> SearchAsync(
        string? scopePath,
        string query,
        SortField sort,
        SortDirection direction,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            throw new InvalidPathException("Search query cannot be empty.");
        }

        var trimmedQuery = query.Trim();
        var resolvedScope = _pathResolver.Resolve(scopePath);
        var rootDir = new DirectoryInfo(resolvedScope.FullPath);
        if (!rootDir.Exists)
        {
            throw new PathNotFoundException($"Directory '{resolvedScope.RelativePath}' was not found.");
        }

        var maxResults = Math.Clamp(limit ?? _options.MaxSearchResults, 1, Math.Max(1, _options.MaxSearchResults));
        var stopwatch = Stopwatch.StartNew();

        var matches = new List<FileSystemEntryResponse>();
        var queue = new Queue<DirectoryInfo>();
        var visited = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        queue.Enqueue(rootDir);
        visited.Add(rootDir.FullName);

        var folderCount = 0;
        var fileCount = 0;
        long totalSizeBytes = 0;
        var truncated = false;
        var inspected = 0;

        while (queue.Count > 0 && !truncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = queue.Dequeue();

            IEnumerable<FileSystemInfo> children;
            try
            {
                children = currentDir.EnumerateFileSystemInfos("*", SafeEnumerationOptions);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or DirectoryNotFoundException or IOException)
            {
                continue;
            }

            foreach (var child in children)
            {
                if ((++inspected & 63) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (_pathResolver.IsEscapingSymlink(child))
                {
                    continue;
                }

                if (child is DirectoryInfo subDir)
                {
                    var canonical = Path.GetFullPath(subDir.FullName);
                    if (visited.Add(canonical))
                    {
                        queue.Enqueue(subDir);
                    }
                }

                if (!child.Name.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (matches.Count >= maxResults)
                {
                    truncated = true;
                    break;
                }

                var entry = ToEntryResponse(child);
                matches.Add(entry);

                if (entry.IsDirectory)
                {
                    folderCount++;
                }
                else
                {
                    fileCount++;
                    totalSizeBytes += entry.SizeBytes ?? 0;
                }
            }
        }

        stopwatch.Stop();

        var sorted = SortEntries(matches, sort, direction);
        var response = new SearchResponse(
            ScopePath: resolvedScope.RelativePath,
            Query: trimmedQuery,
            Stats: new ViewStatsResponse(folderCount, fileCount, totalSizeBytes),
            Truncated: truncated,
            ElapsedMs: stopwatch.ElapsedMilliseconds,
            Entries: sorted);

        return Task.FromResult(response);
    }

    public DownloadFileDescriptor PrepareDownload(string path)
    {
        var resolved = _pathResolver.Resolve(path);
        if (resolved.IsRoot || !File.Exists(resolved.FullPath))
        {
            throw new PathNotFoundException($"File '{resolved.RelativePath}' was not found.");
        }

        var fileName = Path.GetFileName(resolved.FullPath);
        if (!_contentTypeProvider.TryGetContentType(fileName, out var contentType))
        {
            contentType = "application/octet-stream";
        }

        return new DownloadFileDescriptor(resolved.FullPath, fileName, contentType);
    }

    public async Task<UploadResponse> UploadAsync(
        string? targetPath,
        IReadOnlyList<IFormFile> files,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            throw new InvalidPathException("At least one file must be provided for upload.");
        }

        var targetDir = _pathResolver.Resolve(targetPath);
        if (!Directory.Exists(targetDir.FullPath))
        {
            throw new PathNotFoundException($"Target directory '{targetDir.RelativePath}' was not found.");
        }

        long totalBytes = 0;
        foreach (var file in files)
        {
            totalBytes += file.Length;
            if (file.Length > _options.MaxUploadSizeBytes || totalBytes > _options.MaxUploadSizeBytes)
            {
                throw new PayloadTooLargeException(
                    $"Upload exceeds the maximum allowed size of {_options.MaxUploadSizeBytes} bytes.");
            }
        }

        var uploaded = new List<FileSystemEntryResponse>(files.Count);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var rawFileName = Path.GetFileName(file.FileName);
            var safeName = _pathResolver.ValidateSingleName(rawFileName);
            var relativeDest = CombineRelative(targetDir.RelativePath, safeName);
            var resolvedDest = _pathResolver.Resolve(relativeDest);

            if (Directory.Exists(resolvedDest.FullPath))
            {
                throw new PathAlreadyExistsException($"A directory named '{safeName}' already exists.");
            }

            if (File.Exists(resolvedDest.FullPath) && !overwrite)
            {
                throw new PathAlreadyExistsException($"File '{safeName}' already exists.");
            }

            var createdNew = false;
            try
            {
                var fileMode = overwrite ? FileMode.Create : FileMode.CreateNew;
                await using var destinationStream = new FileStream(
                    resolvedDest.FullPath,
                    fileMode,
                    FileAccess.Write,
                    FileShare.None,
                    StreamBufferSize,
                    useAsync: true);

                createdNew = true;
                await using var sourceStream = file.OpenReadStream();
                await sourceStream.CopyToAsync(destinationStream, StreamBufferSize, cancellationToken);
                await destinationStream.FlushAsync(cancellationToken);
            }
            catch (IOException) when (!overwrite && File.Exists(resolvedDest.FullPath))
            {
                throw new PathAlreadyExistsException($"File '{safeName}' already exists.");
            }
            catch
            {
                if (createdNew && File.Exists(resolvedDest.FullPath))
                {
                    try { File.Delete(resolvedDest.FullPath); } catch { /* best-effort cleanup */ }
                }

                throw;
            }

            uploaded.Add(ToEntryResponse(new FileInfo(resolvedDest.FullPath)));
        }

        return new UploadResponse(targetDir.RelativePath, uploaded);
    }

    public Task<FileSystemEntryResponse> CreateFolderAsync(
        CreateFolderRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var parent = _pathResolver.Resolve(request.ParentPath);
        if (!Directory.Exists(parent.FullPath))
        {
            throw new PathNotFoundException($"Parent directory '{parent.RelativePath}' was not found.");
        }

        var safeName = _pathResolver.ValidateSingleName(request.Name);
        var destination = _pathResolver.Resolve(CombineRelative(parent.RelativePath, safeName));

        if (Directory.Exists(destination.FullPath) || File.Exists(destination.FullPath))
        {
            throw new PathAlreadyExistsException($"An item named '{safeName}' already exists.");
        }

        var created = Directory.CreateDirectory(destination.FullPath);
        return Task.FromResult(ToEntryResponse(created));
    }

    public Task<FileSystemEntryResponse> MoveAsync(
        MoveItemRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var source = _pathResolver.Resolve(request.SourcePath);
        var destination = _pathResolver.Resolve(request.DestinationPath);

        if (source.IsRoot)
        {
            throw new PathAccessDeniedException("The home directory cannot be moved.");
        }

        if (destination.IsRoot)
        {
            throw new InvalidPathException("Destination path must include a target file or folder name.");
        }

        var isFile = File.Exists(source.FullPath);
        var isDirectory = !isFile && Directory.Exists(source.FullPath);
        if (!isFile && !isDirectory)
        {
            throw new PathNotFoundException($"Source '{source.RelativePath}' was not found.");
        }

        EnsureDestinationParentExists(destination.FullPath);

        var isExactSamePath = source.FullPath.Equals(destination.FullPath, StringComparison.Ordinal);
        var isCaseOnlyRename = !isExactSamePath &&
                               OperatingSystem.IsWindows() &&
                               source.FullPath.Equals(destination.FullPath, StringComparison.OrdinalIgnoreCase);

        if (isExactSamePath)
        {
            FileSystemInfo currentInfo = isFile
                ? new FileInfo(source.FullPath)
                : new DirectoryInfo(source.FullPath);
            return Task.FromResult(ToEntryResponse(currentInfo));
        }

        if (isDirectory && !isCaseOnlyRename && _pathResolver.IsSameOrDescendant(destination.FullPath, source.FullPath))
        {
            throw new InvalidPathException("Cannot move a directory into itself or one of its subdirectories.");
        }

        if (!isCaseOnlyRename && (File.Exists(destination.FullPath) || Directory.Exists(destination.FullPath)))
        {
            if (!request.Overwrite)
            {
                throw new PathAlreadyExistsException($"Destination '{destination.RelativePath}' already exists.");
            }

            DeleteExistingEntry(destination.FullPath);
        }

        if (isFile)
        {
            if (isCaseOnlyRename)
            {
                var tempPath = destination.FullPath + $".tmp_{Guid.NewGuid():N}";
                File.Move(source.FullPath, tempPath);
                File.Move(tempPath, destination.FullPath);
            }
            else
            {
                File.Move(source.FullPath, destination.FullPath, overwrite: request.Overwrite);
            }

            return Task.FromResult(ToEntryResponse(new FileInfo(destination.FullPath)));
        }

        if (isCaseOnlyRename)
        {
            var tempPath = destination.FullPath + $".tmp_{Guid.NewGuid():N}";
            Directory.Move(source.FullPath, tempPath);
            Directory.Move(tempPath, destination.FullPath);
        }
        else
        {
            Directory.Move(source.FullPath, destination.FullPath);
        }

        return Task.FromResult(ToEntryResponse(new DirectoryInfo(destination.FullPath)));
    }

    public async Task<FileSystemEntryResponse> CopyAsync(
        CopyItemRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var source = _pathResolver.Resolve(request.SourcePath);
        var destination = _pathResolver.Resolve(request.DestinationPath);

        if (source.IsRoot)
        {
            throw new PathAccessDeniedException("The home directory cannot be copied.");
        }

        if (destination.IsRoot)
        {
            throw new InvalidPathException("Destination path must include a target file or folder name.");
        }

        var isFile = File.Exists(source.FullPath);
        var isDirectory = !isFile && Directory.Exists(source.FullPath);
        if (!isFile && !isDirectory)
        {
            throw new PathNotFoundException($"Source '{source.RelativePath}' was not found.");
        }

        if (source.FullPath.Equals(destination.FullPath, PathComparison))
        {
            throw new InvalidPathException("Source and destination paths cannot be identical.");
        }

        if (isDirectory && _pathResolver.IsSameOrDescendant(destination.FullPath, source.FullPath))
        {
            throw new InvalidPathException("Cannot copy a directory into itself or one of its subdirectories.");
        }

        EnsureDestinationParentExists(destination.FullPath);

        if (File.Exists(destination.FullPath) || Directory.Exists(destination.FullPath))
        {
            if (!request.Overwrite)
            {
                throw new PathAlreadyExistsException($"Destination '{destination.RelativePath}' already exists.");
            }

            DeleteExistingEntry(destination.FullPath);
        }

        if (isFile)
        {
            await CopyFileStreamAsync(source.FullPath, destination.FullPath, cancellationToken);
            return ToEntryResponse(new FileInfo(destination.FullPath));
        }

        await CopyDirectoryIterativeAsync(source.FullPath, destination.FullPath, cancellationToken);
        return ToEntryResponse(new DirectoryInfo(destination.FullPath));
    }

    public Task DeleteAsync(
        string path,
        bool recursive,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var resolved = _pathResolver.Resolve(path);
        if (resolved.IsRoot)
        {
            throw new PathAccessDeniedException("The home directory cannot be deleted.");
        }

        if (File.Exists(resolved.FullPath))
        {
            File.Delete(resolved.FullPath);
            return Task.CompletedTask;
        }

        if (Directory.Exists(resolved.FullPath))
        {
            if (!recursive && Directory.EnumerateFileSystemEntries(resolved.FullPath).Any())
            {
                throw new InvalidPathException("Directory is not empty. Pass recursive=true to delete it.");
            }

            Directory.Delete(resolved.FullPath, recursive);
            return Task.CompletedTask;
        }

        throw new PathNotFoundException($"Item '{resolved.RelativePath}' was not found.");
    }

    private async Task CopyDirectoryIterativeAsync(
        string sourceFullPath,
        string destinationFullPath,
        CancellationToken cancellationToken)
    {
        var pending = new Queue<(string SourceDir, string DestDir)>();
        pending.Enqueue((sourceFullPath, destinationFullPath));

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (currentSource, currentDest) = pending.Dequeue();

            Directory.CreateDirectory(currentDest);

            var dirInfo = new DirectoryInfo(currentSource);
            foreach (var entry in dirInfo.EnumerateFileSystemInfos("*", SafeEnumerationOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (_pathResolver.IsEscapingSymlink(entry))
                {
                    continue;
                }

                var targetChildPath = Path.Combine(currentDest, entry.Name);
                if (entry is DirectoryInfo)
                {
                    pending.Enqueue((entry.FullName, targetChildPath));
                }
                else if (entry is FileInfo)
                {
                    await CopyFileStreamAsync(entry.FullName, targetChildPath, cancellationToken);
                }
            }
        }
    }

    private static async Task CopyFileStreamAsync(
        string sourceFullPath,
        string destinationFullPath,
        CancellationToken cancellationToken)
    {
        await using var sourceStream = new FileStream(
            sourceFullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            StreamBufferSize,
            useAsync: true);

        await using var destinationStream = new FileStream(
            destinationFullPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            StreamBufferSize,
            useAsync: true);

        await sourceStream.CopyToAsync(destinationStream, StreamBufferSize, cancellationToken);
        await destinationStream.FlushAsync(cancellationToken);
    }

    private void EnsureDestinationParentExists(string destinationFullPath)
    {
        var parentDir = Path.GetDirectoryName(destinationFullPath);
        if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
        {
            throw new PathNotFoundException("Destination parent directory does not exist.");
        }
    }

    private static void DeleteExistingEntry(string fullPath)
    {
        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
        else if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive: true);
        }
    }

    private FileSystemEntryResponse ToEntryResponse(FileSystemInfo info)
    {
        var isDir = info is DirectoryInfo;
        long? sizeBytes = info is FileInfo fileInfo ? fileInfo.Length : null;
        var extension = isDir ? string.Empty : Path.GetExtension(info.Name).TrimStart('.').ToLowerInvariant();

        return new FileSystemEntryResponse(
            Name: info.Name,
            RelativePath: _pathResolver.ToRelativePath(info.FullName),
            IsDirectory: isDir,
            SizeBytes: sizeBytes,
            Extension: extension,
            LastModifiedUtc: new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero));
    }

    private static List<FileSystemEntryResponse> SortEntries(
        List<FileSystemEntryResponse> entries,
        SortField sort,
        SortDirection direction)
    {
        var desc = direction == SortDirection.Desc;

        // Keep directories grouped before files for natural file-explorer navigation.
        IOrderedEnumerable<FileSystemEntryResponse> ordered = sort switch
        {
            SortField.Type => desc
                ? entries.OrderByDescending(e => e.IsDirectory)
                    .ThenByDescending(e => e.Extension, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                : entries.OrderByDescending(e => e.IsDirectory)
                    .ThenBy(e => e.Extension, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),

            SortField.Size => desc
                ? entries.OrderByDescending(e => e.IsDirectory)
                    .ThenByDescending(e => e.SizeBytes ?? -1)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                : entries.OrderByDescending(e => e.IsDirectory)
                    .ThenBy(e => e.SizeBytes ?? -1)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),

            SortField.Modified => desc
                ? entries.OrderByDescending(e => e.IsDirectory)
                    .ThenByDescending(e => e.LastModifiedUtc)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                : entries.OrderByDescending(e => e.IsDirectory)
                    .ThenBy(e => e.LastModifiedUtc)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase),

            _ => desc
                ? entries.OrderByDescending(e => e.IsDirectory)
                    .ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase)
                : entries.OrderByDescending(e => e.IsDirectory)
                    .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
        };

        return ordered.ToList();
    }

    private static string? GetParentPath(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return null;
        }

        var lastSlash = relativePath.LastIndexOf('/');
        return lastSlash < 0 ? string.Empty : relativePath[..lastSlash];
    }

    private static IReadOnlyList<BreadcrumbItem> BuildBreadcrumbs(string relativePath)
    {
        var items = new List<BreadcrumbItem> { new("Home", string.Empty) };
        if (string.IsNullOrEmpty(relativePath))
        {
            return items;
        }

        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var running = string.Empty;
        foreach (var segment in segments)
        {
            running = string.IsNullOrEmpty(running) ? segment : $"{running}/{segment}";
            items.Add(new BreadcrumbItem(segment, running));
        }

        return items;
    }

    private static string CombineRelative(string parentRelative, string childName)
    {
        return string.IsNullOrEmpty(parentRelative) ? childName : $"{parentRelative}/{childName}";
    }
}
