export type SortField = "name" | "type" | "size" | "modified";
export type SortDirection = "asc" | "desc";

export interface BreadcrumbItem {
    readonly name: string;
    readonly path: string;
}

export interface FileSystemEntry {
    readonly name: string;
    readonly relativePath: string;
    readonly isDirectory: boolean;
    readonly sizeBytes: number | null;
    readonly extension: string;
    readonly lastModifiedUtc: string;
}

export interface ViewStats {
    readonly folderCount: number;
    readonly fileCount: number;
    readonly totalSizeBytes: number;
}

export interface BrowseResponse {
    readonly currentPath: string;
    readonly parentPath: string | null;
    readonly breadcrumbs: readonly BreadcrumbItem[];
    readonly stats: ViewStats;
    readonly totalItems: number;
    readonly offset: number;
    readonly limit: number;
    readonly hasMore: boolean;
    readonly entries: readonly FileSystemEntry[];
}

export interface SearchResponse {
    readonly scopePath: string;
    readonly query: string;
    readonly stats: ViewStats;
    readonly truncated: boolean;
    readonly elapsedMs: number;
    readonly entries: readonly FileSystemEntry[];
}

export interface UploadResponse {
    readonly targetPath: string;
    readonly uploaded: readonly FileSystemEntry[];
}

export interface ProblemDetails {
    readonly title?: string;
    readonly detail?: string;
    readonly status?: number;
}

export interface BrowserUrlState {
    readonly open: boolean;
    readonly path: string;
    readonly query: string;
    readonly sort: SortField;
    readonly dir: SortDirection;
}
