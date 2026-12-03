namespace TestProject.Options;

/// <summary>Configuration options for the file and directory browser service.</summary>
public sealed class FileBrowserOptions
{
    public const string SectionName = "FileBrowser";

    /// <summary>
    /// Root directory exposed by the browser. Relative paths are resolved against the application content root.
    /// Defaults to "SampleData" when left empty.
    /// </summary>
    public string RootDirectory { get; set; } = "SampleData";

    /// <summary>Maximum allowed upload size in bytes (default: 100 MB).</summary>
    public long MaxUploadSizeBytes { get; set; } = 100 * 1024 * 1024;

    /// <summary>Default number of entries returned per browse request.</summary>
    public int DefaultPageSize { get; set; } = 200;

    /// <summary>Maximum number of entries allowed per browse request.</summary>
    public int MaxPageSize { get; set; } = 1000;

    /// <summary>Maximum number of matching entries returned by a search request.</summary>
    public int MaxSearchResults { get; set; } = 500;
}
