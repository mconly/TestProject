using Microsoft.Extensions.Options;
using TestProject.Options;

namespace TestProject.Services;

/// <summary>
/// Canonicalizes relative paths and enforces strict containment within the configured home directory.
/// </summary>
public sealed class SafePathResolver : ISafePathResolver
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static readonly char[] InvalidPathChars = Path.GetInvalidPathChars();

    private readonly string _rootWithSeparator;

    public string RootFullPath { get; }

    public SafePathResolver(IOptions<FileBrowserOptions> options, IHostEnvironment environment)
        : this(ResolveConfiguredRoot(options.Value.RootDirectory, environment.ContentRootPath))
    {
    }

    public SafePathResolver(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Root directory cannot be empty.", nameof(rootDirectory));
        }

        var fullRoot = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(fullRoot);

        RootFullPath = TrimTrailingSeparators(fullRoot);
        _rootWithSeparator = RootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? RootFullPath
            : RootFullPath + Path.DirectorySeparatorChar;
    }

    public ResolvedPath Resolve(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return new ResolvedPath(RootFullPath, string.Empty, IsRoot: true);
        }

        var raw = relativePath.Trim();

        if (raw.IndexOf('\0') >= 0 || raw.IndexOfAny(InvalidPathChars) >= 0)
        {
            throw new InvalidPathException("The path contains invalid characters.");
        }

        // Reject rooted paths, UNC paths, and Windows drive-letter prefixes (e.g. C:\ or C:foo).
        if (Path.IsPathRooted(raw) || raw.StartsWith("\\\\", StringComparison.Ordinal) || raw.StartsWith("//", StringComparison.Ordinal))
        {
            throw new PathAccessDeniedException("Absolute paths are not allowed.");
        }

        if (raw.Length >= 2 && raw[1] == ':')
        {
            throw new PathAccessDeniedException("Drive-qualified paths are not allowed.");
        }

        var normalizedInput = raw
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        if (normalizedInput.Length == 0)
        {
            return new ResolvedPath(RootFullPath, string.Empty, IsRoot: true);
        }

        var combined = Path.Combine(RootFullPath, normalizedInput);
        string fullPath;
        try
        {
            fullPath = TrimTrailingSeparators(Path.GetFullPath(combined));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidPathException("The specified path is invalid.");
        }

        if (!IsWithinRoot(fullPath))
        {
            throw new PathAccessDeniedException("Access outside the configured home directory is not allowed.");
        }

        ValidateNoEscapingSymlinksInChain(fullPath);

        var isRoot = fullPath.Equals(RootFullPath, PathComparison);
        var rel = isRoot ? string.Empty : ToRelativePath(fullPath);
        return new ResolvedPath(fullPath, rel, isRoot);
    }

    public string ValidateSingleName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidPathException("Name is required.");
        }

        var trimmed = name.Trim();
        if (trimmed is "." or "..")
        {
            throw new InvalidPathException("Name cannot be '.' or '..'.");
        }

        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.IndexOfAny(InvalidFileNameChars) >= 0)
        {
            throw new InvalidPathException("Name contains invalid characters.");
        }

        return trimmed;
    }

    public string ToRelativePath(string fullPath)
    {
        var normalized = TrimTrailingSeparators(Path.GetFullPath(fullPath));
        if (normalized.Equals(RootFullPath, PathComparison))
        {
            return string.Empty;
        }

        if (!normalized.StartsWith(_rootWithSeparator, PathComparison))
        {
            throw new PathAccessDeniedException("Path is outside the configured home directory.");
        }

        var relative = normalized[_rootWithSeparator.Length..];
        return relative.Replace('\\', '/');
    }

    public bool IsEscapingSymlink(FileSystemInfo entry)
    {
        if (entry.LinkTarget is null)
        {
            return false;
        }

        try
        {
            var finalTarget = entry.ResolveLinkTarget(returnFinalTarget: true);
            if (finalTarget is null)
            {
                return true;
            }

            var targetFull = TrimTrailingSeparators(Path.GetFullPath(finalTarget.FullName));
            return !IsWithinRoot(targetFull);
        }
        catch
        {
            return true;
        }
    }

    public bool IsSameOrDescendant(string candidateFullPath, string ancestorFullPath)
    {
        var candidate = TrimTrailingSeparators(Path.GetFullPath(candidateFullPath));
        var ancestor = TrimTrailingSeparators(Path.GetFullPath(ancestorFullPath));

        if (candidate.Equals(ancestor, PathComparison))
        {
            return true;
        }

        var ancestorPrefix = ancestor.EndsWith(Path.DirectorySeparatorChar)
            ? ancestor
            : ancestor + Path.DirectorySeparatorChar;

        return candidate.StartsWith(ancestorPrefix, PathComparison);
    }

    private bool IsWithinRoot(string fullPath)
    {
        return fullPath.Equals(RootFullPath, PathComparison) ||
               fullPath.StartsWith(_rootWithSeparator, PathComparison);
    }

    private void ValidateNoEscapingSymlinksInChain(string fullPath)
    {
        // Walk existing segments from root downward to verify no intermediate or target symlink escapes root.
        if (fullPath.Equals(RootFullPath, PathComparison))
        {
            return;
        }

        var relative = fullPath[_rootWithSeparator.Length..];
        var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = RootFullPath;

        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            FileSystemInfo? info = Directory.Exists(current)
                ? new DirectoryInfo(current)
                : File.Exists(current)
                    ? new FileInfo(current)
                    : null;

            if (info is null)
            {
                break;
            }

            if (IsEscapingSymlink(info))
            {
                throw new PathAccessDeniedException("Symbolic links targeting outside the home directory are not allowed.");
            }
        }
    }

    private static string ResolveConfiguredRoot(string? configuredRoot, string contentRootPath)
    {
        var effective = string.IsNullOrWhiteSpace(configuredRoot) ? "SampleData" : configuredRoot.Trim();
        return Path.IsPathRooted(effective)
            ? effective
            : Path.Combine(contentRootPath, effective);
    }

    private static string TrimTrailingSeparators(string path)
    {
        var root = Path.GetPathRoot(path);
        if (root is not null && path.Equals(root, PathComparison))
        {
            return path;
        }

        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
