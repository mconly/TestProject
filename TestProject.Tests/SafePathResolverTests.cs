using TestProject.Services;

namespace TestProject.Tests;

public sealed class SafePathResolverTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SafePathResolver _resolver;

    public SafePathResolverTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"fb-resolver-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _resolver = new SafePathResolver(_tempRoot);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_EmptyInput_ReturnsRoot(string? input)
    {
        var result = _resolver.Resolve(input);

        Assert.True(result.IsRoot);
        Assert.Equal(string.Empty, result.RelativePath);
        Assert.Equal(_resolver.RootFullPath, result.FullPath);
    }

    [Fact]
    public void Resolve_NestedPathWithMixedSeparators_NormalizesToPosixRelativePath()
    {
        var result = _resolver.Resolve(@"docs\2026/report.pdf");

        Assert.False(result.IsRoot);
        Assert.Equal("docs/2026/report.pdf", result.RelativePath);
        Assert.Equal(Path.Combine(_resolver.RootFullPath, "docs", "2026", "report.pdf"), result.FullPath);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../outside.txt")]
    [InlineData("docs/../../outside.txt")]
    [InlineData(@"docs\..\..\outside.txt")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData("C:relative.txt")]
    [InlineData("/etc/passwd")]
    [InlineData(@"\\server\share\file.txt")]
    [InlineData("//server/share/file.txt")]
    public void Resolve_TraversalOrAbsolutePath_ThrowsPathAccessDenied(string maliciousPath)
    {
        Assert.Throws<PathAccessDeniedException>(() => _resolver.Resolve(maliciousPath));
    }

    [Fact]
    public void Resolve_SiblingDirectoryPrefixCollision_ThrowsPathAccessDenied()
    {
        var rootName = Path.GetFileName(_resolver.RootFullPath);
        var siblingEscape = $"../{rootName}2/secret.txt";

        Assert.Throws<PathAccessDeniedException>(() => _resolver.Resolve(siblingEscape));
    }

    [Fact]
    public void Resolve_NullByteInPath_ThrowsInvalidPath()
    {
        Assert.Throws<InvalidPathException>(() => _resolver.Resolve("docs/file\0.txt"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("sub/name")]
    [InlineData(@"sub\name")]
    public void ValidateSingleName_InvalidName_ThrowsInvalidPath(string name)
    {
        Assert.Throws<InvalidPathException>(() => _resolver.ValidateSingleName(name));
    }

    [Fact]
    public void IsSameOrDescendant_MatchesSelfAndChildren_RejectsSiblingPrefix()
    {
        var dirA = Path.Combine(_resolver.RootFullPath, "alpha");
        var child = Path.Combine(dirA, "nested", "file.txt");
        var sibling = Path.Combine(_resolver.RootFullPath, "alpha2");

        Assert.True(_resolver.IsSameOrDescendant(dirA, dirA));
        Assert.True(_resolver.IsSameOrDescendant(child, dirA));
        Assert.False(_resolver.IsSameOrDescendant(sibling, dirA));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
