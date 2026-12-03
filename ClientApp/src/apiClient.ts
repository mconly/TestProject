import type {
    BrowseResponse,
    FileSystemEntry,
    ProblemDetails,
    SearchResponse,
    SortDirection,
    SortField,
    UploadResponse
} from "./types.js";

export class ApiError extends Error {
    public readonly status: number;
    public readonly title: string;

    public constructor(status: number, title: string, detail: string) {
        super(detail);
        this.name = "ApiError";
        this.status = status;
        this.title = title;
    }
}

export interface BrowseParams {
    path: string;
    sort: SortField;
    dir: SortDirection;
    offset?: number;
    limit?: number;
}

export interface SearchParams {
    path: string;
    query: string;
    sort: SortField;
    dir: SortDirection;
    limit?: number;
}

export class ApiClient {
    private readonly baseUrl: string;

    public constructor(baseUrl: string = "/api/files") {
        this.baseUrl = baseUrl.replace(/\/+$/, "");
    }

    public async browse(params: BrowseParams, signal?: AbortSignal): Promise<BrowseResponse> {
        const qs = new URLSearchParams();
        if (params.path) qs.set("path", params.path);
        qs.set("sort", params.sort);
        qs.set("dir", params.dir);
        if (params.offset !== undefined && params.offset > 0) qs.set("offset", String(params.offset));
        if (params.limit !== undefined) qs.set("limit", String(params.limit));

        return this.requestJson<BrowseResponse>(`${this.baseUrl}/browse?${qs.toString()}`, { signal });
    }

    public async search(params: SearchParams, signal?: AbortSignal): Promise<SearchResponse> {
        const qs = new URLSearchParams();
        qs.set("q", params.query);
        if (params.path) qs.set("path", params.path);
        qs.set("sort", params.sort);
        qs.set("dir", params.dir);
        if (params.limit !== undefined) qs.set("limit", String(params.limit));

        return this.requestJson<SearchResponse>(`${this.baseUrl}/search?${qs.toString()}`, { signal });
    }

    public getDownloadUrl(relativePath: string): string {
        const qs = new URLSearchParams({ path: relativePath });
        return `${this.baseUrl}/download?${qs.toString()}`;
    }

    public upload(
        targetPath: string,
        files: FileList | File[],
        overwrite: boolean,
        onProgress?: (percent: number) => void
    ): { promise: Promise<UploadResponse>; abort: () => void } {
        const formData = new FormData();
        const fileArray = Array.from(files);
        for (const file of fileArray) {
            formData.append("files", file, file.name);
        }

        const qs = new URLSearchParams();
        if (targetPath) qs.set("path", targetPath);
        if (overwrite) qs.set("overwrite", "true");

        const xhr = new XMLHttpRequest();
        const promise = new Promise<UploadResponse>((resolve, reject) => {
            xhr.open("POST", `${this.baseUrl}/upload?${qs.toString()}`);
            xhr.setRequestHeader("Accept", "application/json");

            xhr.upload.addEventListener("progress", (evt) => {
                if (evt.lengthComputable && onProgress) {
                    onProgress(Math.round((evt.loaded / evt.total) * 100));
                }
            });

            xhr.addEventListener("load", () => {
                if (xhr.status >= 200 && xhr.status < 300) {
                    try {
                        resolve(JSON.parse(xhr.responseText) as UploadResponse);
                    } catch {
                        reject(new ApiError(xhr.status, "Invalid Response", "Server returned malformed JSON."));
                    }
                    return;
                }

                reject(parseXhrError(xhr));
            });

            xhr.addEventListener("error", () => {
                reject(new ApiError(0, "Network Error", "Upload failed due to a network error."));
            });

            xhr.addEventListener("abort", () => {
                reject(new DOMException("Upload aborted", "AbortError"));
            });

            xhr.send(formData);
        });

        return { promise, abort: () => xhr.abort() };
    }

    public async createFolder(parentPath: string, name: string): Promise<FileSystemEntry> {
        return this.requestJson<FileSystemEntry>(`${this.baseUrl}/folder`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ parentPath, name })
        });
    }

    public async move(sourcePath: string, destinationPath: string, overwrite: boolean): Promise<FileSystemEntry> {
        return this.requestJson<FileSystemEntry>(`${this.baseUrl}/move`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ sourcePath, destinationPath, overwrite })
        });
    }

    public async copy(sourcePath: string, destinationPath: string, overwrite: boolean): Promise<FileSystemEntry> {
        return this.requestJson<FileSystemEntry>(`${this.baseUrl}/copy`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ sourcePath, destinationPath, overwrite })
        });
    }

    public async deleteItem(relativePath: string, recursive: boolean = true): Promise<void> {
        const qs = new URLSearchParams({ path: relativePath, recursive: String(recursive) });
        const response = await fetch(`${this.baseUrl}?${qs.toString()}`, {
            method: "DELETE",
            headers: { Accept: "application/json" }
        });

        if (!response.ok) {
            throw await parseFetchError(response);
        }
    }

    private async requestJson<T>(url: string, init?: RequestInit): Promise<T> {
        const response = await fetch(url, {
            ...init,
            headers: {
                Accept: "application/json",
                ...(init?.headers ?? {})
            }
        });

        if (!response.ok) {
            throw await parseFetchError(response);
        }

        return (await response.json()) as T;
    }
}

async function parseFetchError(response: Response): Promise<ApiError> {
    try {
        const problem = (await response.json()) as ProblemDetails;
        const title = problem.title ?? response.statusText ?? "Request Failed";
        const detail = problem.detail ?? title;
        return new ApiError(response.status, title, detail);
    } catch {
        return new ApiError(response.status, response.statusText || "Request Failed", `HTTP ${response.status}`);
    }
}

function parseXhrError(xhr: XMLHttpRequest): ApiError {
    try {
        const problem = JSON.parse(xhr.responseText) as ProblemDetails;
        const title = problem.title ?? xhr.statusText ?? "Upload Failed";
        const detail = problem.detail ?? title;
        return new ApiError(xhr.status, title, detail);
    } catch {
        return new ApiError(xhr.status, xhr.statusText || "Upload Failed", `HTTP ${xhr.status}`);
    }
}
