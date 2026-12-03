import type { BrowserUrlState, SortDirection, SortField } from "./types.js";

const VALID_SORTS: readonly SortField[] = ["name", "type", "size", "modified"];
const VALID_DIRS: readonly SortDirection[] = ["asc", "desc"];

export function readUrlState(search: string = window.location.search): BrowserUrlState {
    const params = new URLSearchParams(search);
    const path = normalizeRelativePath(params.get("path") ?? "");
    const query = (params.get("q") ?? "").trim();

    const rawSort = (params.get("sort") ?? "name").toLowerCase() as SortField;
    const sort: SortField = VALID_SORTS.includes(rawSort) ? rawSort : "name";

    const rawDir = (params.get("dir") ?? "asc").toLowerCase() as SortDirection;
    const dir: SortDirection = VALID_DIRS.includes(rawDir) ? rawDir : "asc";

    const openParam = params.get("open");
    // Auto-open the dialog when deep-linking directly to a path or search query.
    const open = openParam === "1" || openParam === "true" || (openParam !== "0" && (path.length > 0 || query.length > 0));

    return { open, path, query, sort, dir };
}

export function buildUrl(state: BrowserUrlState): string {
    const params = new URLSearchParams();

    if (state.open) {
        params.set("open", "1");
    }
    if (state.path.length > 0) {
        params.set("path", state.path);
    }
    if (state.query.length > 0) {
        params.set("q", state.query);
    }
    if (state.sort !== "name") {
        params.set("sort", state.sort);
    }
    if (state.dir !== "asc") {
        params.set("dir", state.dir);
    }

    const qs = params.toString();
    const base = window.location.pathname || "/";
    return qs ? `${base}?${qs}` : base;
}

export function writeUrlState(state: BrowserUrlState, mode: "push" | "replace" = "push"): void {
    const nextUrl = buildUrl(state);
    const currentUrl = `${window.location.pathname}${window.location.search}`;
    if (nextUrl === currentUrl) {
        return;
    }

    if (mode === "push") {
        window.history.pushState(state, "", nextUrl);
    } else {
        window.history.replaceState(state, "", nextUrl);
    }
}

export function subscribeUrlState(onChange: (state: BrowserUrlState) => void): () => void {
    const handler = (): void => {
        onChange(readUrlState());
    };
    window.addEventListener("popstate", handler);
    return () => window.removeEventListener("popstate", handler);
}

function normalizeRelativePath(value: string): string {
    return value.replace(/\\/g, "/").replace(/^\/+|\/+$/g, "");
}
