using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using TestProject.Controllers;
using TestProject.Middleware;
using TestProject.Models;
using TestProject.Options;
using TestProject.Services;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace TestProject.Tests;

public sealed class FilesControllerTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly FilesController _controller;

    public FilesControllerTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"fb-controller-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        File.WriteAllText(Path.Combine(_tempRoot, "sample.txt"), "download content");

        var resolver = new SafePathResolver(_tempRoot);
        var service = new FileSystemService(resolver, MsOptions.Create(new FileBrowserOptions { RootDirectory = _tempRoot }));
        _controller = new FilesController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            Url = new StubUrlHelper()
        };
    }

    [Fact]
    public async Task CreateCopyMoveDeleteDownload_ReturnExpectedHttpResults()
    {
        var createdResult = await _controller.CreateFolder(new CreateFolderRequest { ParentPath = "", Name = "Sub" });
        var created = Assert.IsType<CreatedResult>(createdResult.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.False(string.IsNullOrEmpty(created.Location));

        var copyResult = await _controller.Copy(new CopyItemRequest
        {
            SourcePath = "sample.txt",
            DestinationPath = "Sub/sample-copy.txt"
        });
        var copied = Assert.IsType<CreatedResult>(copyResult.Result);
        Assert.Equal(StatusCodes.Status201Created, copied.StatusCode);

        var downloadResult = _controller.Download("Sub/sample-copy.txt");
        var physical = Assert.IsType<PhysicalFileResult>(downloadResult);
        Assert.True(physical.EnableRangeProcessing);
        Assert.Equal("sample-copy.txt", physical.FileDownloadName);
        Assert.Equal("text/plain", physical.ContentType);

        var deleteResult = await _controller.Delete("Sub", recursive: true);
        Assert.IsType<NoContentResult>(deleteResult);
    }

    [Theory]
    [InlineData(typeof(InvalidPathException), StatusCodes.Status400BadRequest)]
    [InlineData(typeof(PathAccessDeniedException), StatusCodes.Status403Forbidden)]
    [InlineData(typeof(PathNotFoundException), StatusCodes.Status404NotFound)]
    [InlineData(typeof(PathAlreadyExistsException), StatusCodes.Status409Conflict)]
    [InlineData(typeof(PayloadTooLargeException), StatusCodes.Status413PayloadTooLarge)]
    public async Task ApiExceptionHandler_MapsDomainExceptionsToProblemDetails(Type exceptionType, int expectedStatus)
    {
        var handler = new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/files/browse";
        httpContext.Response.Body = new MemoryStream();

        var exception = (Exception)Activator.CreateInstance(exceptionType, "Test error detail")!;
        var handled = await handler.TryHandleAsync(httpContext, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(expectedStatus, httpContext.Response.StatusCode);

        httpContext.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(
            httpContext.Response.Body,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(problem);
        Assert.Equal(expectedStatus, problem.Status);
        Assert.Equal("Test error detail", problem.Detail);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private sealed class StubUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext => new();
        public string? Action(UrlActionContext actionContext) => $"/api/files/{actionContext.Action?.ToLowerInvariant()}";
        public string Content(string? contentPath) => contentPath ?? string.Empty;
        public bool IsLocalUrl(string? url) => true;
        public string? Link(string? routeName, object? values) => "/";
        public string? RouteUrl(UrlRouteContext routeContext) => "/";
    }
}
