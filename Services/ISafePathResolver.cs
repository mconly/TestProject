namespace TestProject.Services;

/// <summary>Represents a validated path guaranteed to reside inside the configured root directory.</summary>
public sealed record ResolvedPath(
    string FullPath,
    string RelativePath,
    bool IsRoot);

/// <summary>Resolves and validates user-supplied relative paths against the configured home directory.</summary>
public interface ISafePathResolver
{
    /// <summary>Canonical absolute path of the configured home directory.</summary>
    string RootFullPath { get; }

    /// <summary>Resolves a client-supplied relative path and enforces containment inside the root directory.</summary>
    ResolvedPath Resolve(string? relativePath);

    /// <summary>Validates a single file or directory name (must not contain path separators or traversal segments).</summary>
    string ValidateSingleName(string? name);

    /// <summary>Converts an already-trusted absolute path inside root into a POSIX-style relative path.</summary>
    string ToRelativePath(string fullPath);

    /// <summary>Returns true if a filesystem entry is a symlink whose target escapes the root directory.</summary>
    bool IsEscapingSymlink(FileSystemInfo entry);

    /// <summary>Returns true if candidatePath is identical to or nested inside ancestorPath.</summary>
    bool IsSameOrDescendant(string candidateFullPath, string ancestorFullPath);
}
