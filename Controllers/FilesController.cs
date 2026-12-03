using Microsoft.AspNetCore.Mvc;
using TestProject.Models;
using TestProject.Services;

namespace TestProject.Controllers;

/// <summary>JSON Web API for browsing, searching, transferring, and managing files and directories.</summary>
[ApiController]
[Route("api/files")]
public sealed class FilesController(IFileSystemService fileSystemService) : ControllerBase
{
    /// <summary>Browse the contents, counts, and total size of a directory.</summary>
    [HttpGet("browse")]
    [ProducesResponseType<BrowseResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BrowseResponse>> Browse(
        [FromQuery] string? path = null,
        [FromQuery] SortField sort = SortField.Name,
        [FromQuery] SortDirection dir = SortDirection.Asc,
        [FromQuery] int offset = 0,
        [FromQuery] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var result = await fileSystemService.BrowseAsync(path, sort, dir, offset, limit, cancellationToken);
        return Ok(result);
    }

    /// <summary>Recursively search files and folders within a directory scope.</summary>
    [HttpGet("search")]
    [ProducesResponseType<SearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SearchResponse>> Search(
        [FromQuery] string q,
        [FromQuery] string? path = null,
        [FromQuery] SortField sort = SortField.Name,
        [FromQuery] SortDirection dir = SortDirection.Asc,
        [FromQuery] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var result = await fileSystemService.SearchAsync(path, q, sort, dir, limit, cancellationToken);
        return Ok(result);
    }

    /// <summary>Stream a file download with range-request support.</summary>
    [HttpGet("download")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public IActionResult Download([FromQuery] string path)
    {
        var descriptor = fileSystemService.PrepareDownload(path);
        return PhysicalFile(
            descriptor.FullPath,
            descriptor.ContentType,
            descriptor.FileName,
            enableRangeProcessing: true);
    }

    /// <summary>Upload one or more files into the target directory.</summary>
    [HttpPost("upload")]
    [ProducesResponseType<UploadResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<UploadResponse>> Upload(
        [FromQuery] string? path,
        [FromForm] List<IFormFile> files,
        [FromQuery] bool overwrite = false,
        CancellationToken cancellationToken = default)
    {
        var result = await fileSystemService.UploadAsync(path, files, overwrite, cancellationToken);
        var location = Url.Action(nameof(Browse), new { path = result.TargetPath }) ?? "/api/files/browse";
        return Created(location, result);
    }

    /// <summary>Create a new folder inside the specified parent directory.</summary>
    [HttpPost("folder")]
    [ProducesResponseType<FileSystemEntryResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FileSystemEntryResponse>> CreateFolder(
        [FromBody] CreateFolderRequest request,
        CancellationToken cancellationToken = default)
    {
        var created = await fileSystemService.CreateFolderAsync(request, cancellationToken);
        var location = Url.Action(nameof(Browse), new { path = created.RelativePath }) ?? "/api/files/browse";
        return Created(location, created);
    }

    /// <summary>Move or rename an existing file or folder.</summary>
    [HttpPost("move")]
    [ProducesResponseType<FileSystemEntryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FileSystemEntryResponse>> Move(
        [FromBody] MoveItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var moved = await fileSystemService.MoveAsync(request, cancellationToken);
        return Ok(moved);
    }

    /// <summary>Copy an existing file or folder to a new destination.</summary>
    [HttpPost("copy")]
    [ProducesResponseType<FileSystemEntryResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FileSystemEntryResponse>> Copy(
        [FromBody] CopyItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var copied = await fileSystemService.CopyAsync(request, cancellationToken);
        var location = copied.IsDirectory
            ? Url.Action(nameof(Browse), new { path = copied.RelativePath }) ?? "/api/files/browse"
            : Url.Action(nameof(Download), new { path = copied.RelativePath }) ?? "/api/files/download";
        return Created(location, copied);
    }

    /// <summary>Delete a file or directory.</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        [FromQuery] string path,
        [FromQuery] bool recursive = true,
        CancellationToken cancellationToken = default)
    {
        await fileSystemService.DeleteAsync(path, recursive, cancellationToken);
        return NoContent();
    }
}
