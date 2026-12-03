# File & Directory Browser — Architecture & Design

## 1. Overview & Design Goals

This project implements a full-stack **File & Directory Browser** consisting of an **ASP.NET Core 8 JSON Web API** and a **framework-free TypeScript Single Page App (SPA)** encapsulated inside a reusable dialog widget.

### Guiding Principles
- **End-to-end working flow with minimal boilerplate:** Clean, original C# and TypeScript classes with unused template files removed.
- **Zero-friction builds across IDEs:** Compiles and runs directly in Visual Studio 2022+, JetBrains Rider, VS Code, or `dotnet` CLI with no external frontend build pipeline required on the reviewer's machine.
- **Security by construction:** All filesystem access is strictly sandboxed inside a configurable root directory; all DOM rendering is XSS-safe.
- **Performance first:** Streaming I/O, lazy filesystem enumeration, end-to-end request cancellation, and batched DOM rendering keep browsing and searching responsive even on large directory trees.

---

## 2. High-Level Architecture

```text
+-------------------------------------------------------------------------+
| Browser (Thin index.html + Native ES Modules compiled from TypeScript)  |
|                                                                         |
|  [ Host Page ]                                                          |
|    └── Trigger Button ("Browse Files")                                  |
|          └── FileBrowserDialog (<dialog> widget)                        |
|                ├── UrlStateRouter   (URLSearchParams <-> pushState)     |
|                ├── ApiClient        (fetch + AbortController + XHR)     |
|                ├── TableRenderer    (DocumentFragment + event deleg.)   |
|                └── Formatters       (bytes, timestamps, breadcrumbs)    |
+------------------------------------+------------------------------------+
                                     | JSON REST + Streamed Upload/Download
                                     v
+-------------------------------------------------------------------------+
| ASP.NET Core 8 Web API (TestProject)                                    |
|                                                                         |
|  StaticFiles (wwwroot/index.html, wwwroot/js/*.js, wwwroot/css/*.css)   |
|  FilesController (/api/files/*)  — thin HTTP layer + ProblemDetails     |
|        │                                                                |
|        v                                                                |
|  IFileSystemService (FileSystemService)                                 |
|        ├── Browse, Search (cancellable), Stats                          |
|        ├── Streamed Upload & Download                                   |
|        ├── Create Folder, Move, Copy, Delete                            |
|        └── ISafePathResolver (SafePathResolver)                         |
|              └── Canonicalization, Root Sandboxing, Symlink Guard       |
+------------------------------------+------------------------------------+
                                     |
                                     v
                        [ Configured Root Directory ]
```

---

## 3. Planned Project Structure

```text
TestProject.sln
├── TestProject.csproj                  # ASP.NET Core 8 Web API + Microsoft.TypeScript.MSBuild
├── Program.cs                          # Minimal DI registration, static files, error handling
├── appsettings.json                    # FileBrowser configuration section
├── Options/
│   └── FileBrowserOptions.cs           # Strongly-typed config (RootDirectory, limits)
├── Models/
│   ├── FileSystemEntryDto.cs           # File/directory metadata record
│   ├── ViewStatsDto.cs                 # FileCount, FolderCount, TotalSizeBytes
│   ├── BrowseResponseDto.cs            # Path, breadcrumbs, entries, stats, paging info
│   ├── SearchResponseDto.cs            # Query, scope path, matches, stats, truncated flag
│   └── FileOperationRequests.cs        # CreateFolder, Move, Copy request records
├── Services/
│   ├── ISafePathResolver.cs
│   ├── SafePathResolver.cs             # Path normalization & traversal defense
│   ├── IFileSystemService.cs
│   ├── FileSystemService.cs            # Core filesystem & search operations
│   └── FileSystemExceptions.cs         # Typed domain exceptions mapped to HTTP status codes
├── Controllers/
│   └── FilesController.cs              # Thin REST controller (replaces starter TestController)
├── ClientApp/
│   ├── tsconfig.json                   # Strict TypeScript -> emits ES modules to wwwroot/js
│   └── src/
│       ├── types.ts                    # Shared API DTO & UI state interfaces
│       ├── apiClient.ts                # Typed fetch wrapper, AbortController, upload progress
│       ├── urlState.ts                 # Deep-link serialization & popstate synchronization
│       ├── formatters.ts               # Byte size, date, and breadcrumb utilities
│       ├── tableRenderer.ts            # Fast XSS-safe DOM rendering (DocumentFragment)
│       ├── fileBrowserDialog.ts        # Self-contained <dialog> widget component
│       └── main.ts                     # Host page wiring (trigger button + initial deep link)
├── wwwroot/
│   ├── index.html                      # Minimal SPA shell with dialog trigger button
│   ├── css/
│   │   └── app.css                     # Clean, lightweight layout styling
│   └── js/                             # Compiled ES module output from ClientApp/src
└── TestProject.Tests/
    ├── TestProject.Tests.csproj        # xUnit test project
    ├── SafePathResolverTests.cs        # Path traversal & edge-case tests
    ├── FileSystemServiceTests.cs       # Browse, search, stats, upload, move/copy/delete tests
    └── FilesControllerTests.cs         # HTTP contract & error mapping tests
```

### TypeScript Build Strategy (Cross-IDE Compatibility)
- Add **`Microsoft.TypeScript.MSBuild`** to [TestProject.csproj](./TestProject.csproj) pointing at `ClientApp/tsconfig.json` (`target: "ES2022"`, `module: "ES2022"`, `strict: true`, `outDir: "../wwwroot/js"`).
- **Why:** TypeScript compiles automatically during `dotnet build` in Visual Studio 2022+, Rider, VS Code, or CLI — reviewers do **not** need Node.js, npm, Vite, or Webpack installed to build or run the solution.
- Browsers load `wwwroot/js/main.js` directly via `<script type="module" src="/js/main.js"></script>`.

---

## 4. Configuration

The server-side home directory is configurable via `FileBrowserOptions` in [appsettings.json](./appsettings.json) and can be overridden via environment variables or command-line arguments:

```json
{
  "FileBrowser": {
    "RootDirectory": "",
    "MaxUploadSizeBytes": 104857600,
    "DefaultPageSize": 200,
    "MaxSearchResults": 500
  }
}
```

- **Override via environment variable:** `FileBrowser__RootDirectory=C:\Some\Folder` (or `FILEBROWSER_ROOT` alias if desired).
- **Safe default when empty:** Defaults to a dedicated `SampleData` folder (or the application's content root) so the app runs out-of-the-box without configuration errors while still keeping the home directory explicitly configurable.
- `RootDirectory` is resolved once via `Path.GetFullPath(...)` at startup and validated to exist.

---

## 5. Security Model

### 5.1 Path Traversal Protection (`SafePathResolver`)
Every user-supplied relative path passes through `SafePathResolver.Resolve(string? relativePath)`:
1. Reject null bytes (`\0`) and invalid path characters.
2. Normalize `/` and `\` and strip leading slashes so relative input cannot be treated as a drive-relative or UNC path (`\\server\share`, `C:\Windows`).
3. Combine with the canonical root directory and normalize with `Path.GetFullPath(...)`.
4. Verify containment using a **trailing directory separator** on the root path:
   - `fullPath.Equals(rootPath, comparison)` OR `fullPath.StartsWith(rootPathWithSeparator, comparison)`
   - Uses `StringComparison.OrdinalIgnoreCase` on Windows and `StringComparison.Ordinal` on Unix.
   - Prevents sibling-directory prefix bypasses (e.g., `C:\DataRoot2` falsely matching `C:\DataRoot`).
5. **Symlink / reparse point defense:** If the resolved path (or an intermediate directory) is a symbolic link/junction whose real target resolves outside `RootDirectory`, reject the request with `403 Forbidden`.
6. Return both the canonical absolute path (server-internal only — **never leaked to the client**) and a normalized POSIX-style relative path (`folder/sub/file.txt`) for API responses.

### 5.2 Operation Safety Guards
- Reject deleting, moving, or overwriting the root directory itself.
- Reject moving or copying a directory into itself or any of its own subdirectories.
- Sanitize uploaded filenames (`Path.GetFileName`) to strip any client-supplied path segments.

### 5.3 Client-Side XSS Prevention
- Never build HTML strings containing unsanitized filenames or paths with `innerHTML`.
- Populate filenames, breadcrumbs, search queries, and error messages strictly through DOM APIs (`document.createElement`, `textContent`, `dataset`) and encode query parameters via `encodeURIComponent` / `URLSearchParams`.

---

## 6. REST API Contract

All API endpoints live under `/api/files` and return JSON (except `download`, which streams binary content).

| Method & Endpoint | Purpose | Query / Body | Response |
|---|---|---|---|
| `GET /api/files/browse` | List contents of a folder | `path` (default `""`), `sort` (`name\|type\|size\|modified`), `dir` (`asc\|desc`), `offset` (default `0`), `limit` (default `200`) | `200 OK` — `BrowseResponseDto` |
| `GET /api/files/search` | Search files & folders recursively | `q` (required), `path` (scope folder, default `""`), `sort`, `dir`, `limit` (default `500`) | `200 OK` — `SearchResponseDto` |
| `GET /api/files/download` | Download a file | `path` (required) | `200 OK` — streamed file (`Content-Disposition: attachment`, range support) |
| `POST /api/files/upload` | Upload one or more files | Query: `path`, `overwrite` (`false`); Body: `multipart/form-data` | `201 Created` — uploaded entry list + warnings/conflicts |
| `POST /api/files/folder` | Create a new directory | JSON: `{ parentPath, name }` | `201 Created` — `FileSystemEntryDto` |
| `POST /api/files/move` | Move or rename file/folder | JSON: `{ sourcePath, destinationPath, overwrite }` | `200 OK` — updated `FileSystemEntryDto` |
| `POST /api/files/copy` | Copy file or folder | JSON: `{ sourcePath, destinationPath, overwrite }` | `201 Created` — copied `FileSystemEntryDto` |
| `DELETE /api/files` | Delete file or folder | Query: `path` (required), `recursive` (`true`) | `204 No Content` |

### Core JSON Response Shapes

```json
// GET /api/files/browse?path=docs/2026&sort=name&dir=asc
{
  "currentPath": "docs/2026",
  "parentPath": "docs",
  "breadcrumbs": [
    { "name": "Home", "path": "" },
    { "name": "docs", "path": "docs" },
    { "name": "2026", "path": "docs/2026" }
  ],
  "stats": {
    "folderCount": 2,
    "fileCount": 14,
    "totalSizeBytes": 4829104
  },
  "totalItems": 16,
  "offset": 0,
  "limit": 200,
  "hasMore": false,
  "entries": [
    {
      "name": "reports",
      "relativePath": "docs/2026/reports",
      "isDirectory": true,
      "sizeBytes": null,
      "lastModifiedUtc": "2026-11-30T15:35:00Z"
    },
    {
      "name": "summary.pdf",
      "relativePath": "docs/2026/summary.pdf",
      "isDirectory": false,
      "sizeBytes": 245760,
      "lastModifiedUtc": "2026-11-30T15:40:00Z"
    }
  ]
}
```

```json
// GET /api/files/search?path=docs&q=summary
{
  "scopePath": "docs",
  "query": "summary",
  "stats": {
    "folderCount": 0,
    "fileCount": 3,
    "totalSizeBytes": 712400
  },
  "truncated": false,
  "elapsedMs": 14,
  "entries": [
    {
      "name": "summary.pdf",
      "relativePath": "docs/2026/summary.pdf",
      "isDirectory": false,
      "sizeBytes": 245760,
      "lastModifiedUtc": "2026-11-30T15:40:00Z"
    }
  ]
}
```

### Error Handling
Domain exceptions map centrally in middleware / exception handler to RFC 7807 `ProblemDetails`:
- `PathAccessDeniedException` → `403 Forbidden`
- `FileNotFoundException` / `DirectoryNotFoundException` → `404 Not Found`
- `InvalidPathException` / validation failure → `400 Bad Request`
- `PathAlreadyExistsException` → `409 Conflict`
- Payload too large → `413 Payload Too Large`
- Client cancelled request (`OperationCanceledException`) → `499` / silent abort without noisy error logs

---

## 7. Frontend Architecture (Framework-Free TypeScript SPA)

### 7.1 Self-Contained Dialog Widget (`FileBrowserDialog`)
- The host page ([wwwroot/index.html](./wwwroot/index.html)) renders a minimal page with a **trigger button** (e.g., `Open File Browser`).
- `FileBrowserDialog` encapsulates the entire browser inside a native HTML `<dialog>` element:
  - Supports `open()`, `close()`, backdrop click, and `Escape` key handling.
  - Manages all internal state, keyboard shortcuts, and toolbar controls (breadcrumbs, search input, upload picker + drag-and-drop zone, new folder, copy/move/delete actions, and status bar showing folder count, file count, and total size).
  - Clean component lifecycle so it could be mounted on any page with a single trigger element.

### 7.2 Deep-Linkable URL Pattern (`urlState.ts`)
UI state is stored in query parameters on the SPA root URL:

```text
/?open=1&path=docs%2F2026&q=report&sort=size&dir=desc
```

| Parameter | Meaning | Default (omitted when default) |
|---|---|---|
| `open` | Whether the dialog widget is open (`1`) | Closed (unless `path` or `q` is present, which auto-opens the dialog on deep link) |
| `path` | Current relative folder path | `""` (home directory) |
| `q` | Active search query | `""` (browse mode) |
| `sort` | Sort column (`name`, `type`, `size`, `modified`) | `name` |
| `dir` | Sort direction (`asc`, `desc`) | `asc` |

- Folder navigation and search submissions call `history.pushState(...)`; typing/sorting updates can use `replaceState` to avoid polluting Back history.
- Listening to `window.addEventListener("popstate", ...)` restores the exact dialog/folder/search state on browser Back, Forward, page reload, or pasted links.
- Query-string state avoids collisions between client routes and `/api/files/*` or static assets without needing complex server-side rewrite rules.

### 7.3 Client Module Responsibilities
- **`apiClient.ts`:** Typed wrappers for every endpoint; attaches an `AbortSignal` to browse/search requests so rapid clicks or keystrokes cancel stale in-flight requests; uses `XMLHttpRequest` for uploads to expose real-time upload percentage progress.
- **`tableRenderer.ts`:** Builds rows into a `DocumentFragment` and swaps once to prevent layout thrashing; uses a single delegated click handler on `<tbody>` instead of binding listeners per row; supports "Load more" / windowed rendering for large directories.
- **`fileBrowserDialog.ts`:** Coordinates state transitions, debounces search input (`200ms`), manages drag-and-drop uploads, and renders lightweight inline confirmation/destination prompts for Move, Copy, Delete, and New Folder.

---

## 8. Performance Architecture

Performance is explicitly highlighted in the requirements; the design addresses it at every layer:

1. **Lazy Filesystem Enumeration (Backend):**
   - Use `DirectoryInfo.EnumerateFileSystemInfos("*", EnumerationOptions)` with `IgnoreInaccessible = true` and `AttributesToSkip = FileAttributes.ReparsePoint` (or explicit symlink validation) instead of `GetFiles`/`GetDirectories`.
   - Avoids allocating full arrays upfront and gracefully skips permission-denied subdirectories during recursive search.
2. **End-to-End Cancellation:**
   - Every browse/search endpoint accepts `CancellationToken` from ASP.NET Core (`HttpContext.RequestAborted`).
   - Combined with client-side `200ms` debounce and `AbortController`, typing in the search box immediately aborts superseded server-side directory walks.
3. **Bounded Search & Paged Browse:**
   - Browse computes exact `folderCount`, `fileCount`, and `totalSizeBytes` for the directory in a single pass while paging the returned `entries` slice (`offset`/`limit`) so a 50,000-file folder doesn't freeze JSON serialization or the browser DOM.
   - Recursive search uses an explicit iterative `Queue<DirectoryInfo>` (BFS, avoids stack overflow on deep trees) and stops cleanly at `MaxSearchResults` with `truncated: true` and `elapsedMs` telemetry.
4. **Fast View Sizing Trade-Off:**
   - In browse view, `totalSizeBytes` sums the files in the current view in **O(N immediate entries)** rather than recursively walking every subfolder on every click (which could take seconds on deep trees).
   - Folders display `—` for size by default (with an optional on-demand size action if desired), keeping browse latency sub-10ms on typical folders.
5. **Streamed File Transfers:**
   - Downloads use `PhysicalFile(fullPath, contentType, fileName, enableRangeProcessing: true)` so Kestrel streams directly from disk with HTTP range support and constant memory usage.
   - Uploads stream straight to a temporary/target `FileStream` (`useAsync: true`, 64 KB buffer) and clean up partial files if cancelled.
6. **Minimal DOM Reflows (Frontend):**
   - Single `DocumentFragment` insertion per render + event delegation on table container + debounced search.

---

## 9. Testing Strategy (`TestProject.Tests`)

Add an xUnit test project (`TestProject.Tests`) linked to [TestProject.sln](./TestProject.sln) so `dotnet test` verifies core guarantees:

- **`SafePathResolverTests`**
  - Resolves root, nested relative paths, and normalized `/` vs `\` separators.
  - Blocks `../` traversal, URL-encoded/mixed-slash traversal, rooted paths (`C:\Windows`, `/etc/passwd`), UNC paths, null bytes, and sibling-prefix collisions (`root2` vs `root`).
- **`FileSystemServiceTests`** (using an isolated per-test temp directory)
  - Browse returns accurate `folderCount`, `fileCount`, `totalSizeBytes`, sorting, and pagination.
  - Search matches files & folders case-insensitively across nested directories, respects `MaxSearchResults` (`truncated`), and honors `CancellationToken`.
  - Upload writes streamed content and respects `overwrite: false` (`409 Conflict`).
  - Move/copy/delete work for both files and non-empty directories, and reject moving/copying a directory into itself or deleting root.
- **`FilesControllerTests`**
  - Verifies HTTP status codes (`200`, `201`, `204`, `400`, `403`, `404`, `409`) and `Download` response headers.

---

## 10. Key Trade-Offs (Code Review Discussion Points)

| Decision | Chosen Approach | Alternative Considered | Rationale |
|---|---|---|---|
| **Deep-link URL format** | Query params (`/?open=1&path=...&q=...`) | Path-based SPA routes (`/browse/docs/2026`) | Zero conflict with `/api/*` or static files; works identically with `UseStaticFiles()` and requires no fragile catch-all fallback routing. |
| **TypeScript compilation** | `Microsoft.TypeScript.MSBuild` | `package.json` + Vite / webpack | Keeps the repo lightweight and guarantees `dotnet build` / Visual Studio / Rider work with zero Node.js dependency. |
| **Directory size calculation** | Immediate view file sum (O(N) immediate entries) | Recursive size on every browse | Guarantees consistently fast browse latency even when pointing `RootDirectory` at a large drive or deep workspace. |
| **Search algorithm** | Iterative BFS with `EnumerationOptions` + `CancellationToken` + result cap | Background full-disk search index | Always reflects live filesystem changes (including external edits) with minimal memory and clean, reviewable code; easy to extend with an index later via `IFileSystemService`. |
| **Dialog implementation** | Native HTML `<dialog>` encapsulated in a TypeScript class | Custom `<div>` overlay or Web Component Shadow DOM | Native accessibility (focus trapping, `Esc`, `::backdrop`), zero dependencies, and simple styling without Shadow DOM CSS duplication. |
