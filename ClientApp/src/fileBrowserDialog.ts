import { ApiClient, ApiError } from "./apiClient.js";
import { formatBytes, getBaseName, getParentPath, joinRelativePath } from "./formatters.js";
import { renderEntriesTable } from "./tableRenderer.js";
import type {
    BreadcrumbItem,
    BrowserUrlState,
    BrowseResponse,
    SearchResponse,
    SortDirection,
    SortField,
    ViewStats
} from "./types.js";
import { readUrlState, subscribeUrlState, writeUrlState } from "./urlState.js";

export interface FileBrowserDialogOptions {
    trigger: HTMLElement;
    mountPoint?: HTMLElement;
    apiBaseUrl?: string;
    searchDebounceMs?: number;
}

type InlineActionMode =
    | { kind: "new-folder" }
    | { kind: "move"; sourcePath: string }
    | { kind: "copy"; sourcePath: string }
    | { kind: "delete"; targetPath: string };

/**
 * Self-contained, framework-free File & Directory Browser encapsulated in a native <dialog>.
 * Synchronizes dialog open state, folder path, search query, and sorting with the browser URL.
 */
export class FileBrowserDialog {
    private readonly api: ApiClient;
    private readonly trigger: HTMLElement;
    private readonly searchDebounceMs: number;

    private readonly dialog: HTMLDialogElement;
    private readonly modeBadge: HTMLSpanElement;
    private readonly breadcrumbsNav: HTMLElement;
    private readonly upBtn: HTMLButtonElement;
    private readonly searchInput: HTMLInputElement;
    private readonly clearSearchBtn: HTMLButtonElement;
    private readonly fileInput: HTMLInputElement;
    private readonly overwriteUploadCheckbox: HTMLInputElement;
    private readonly actionPanel: HTMLFormElement;
    private readonly actionTitle: HTMLSpanElement;
    private readonly actionInputWrap: HTMLDivElement;
    private readonly actionInput: HTMLInputElement;
    private readonly actionOverwriteWrap: HTMLLabelElement;
    private readonly actionOverwriteCheckbox: HTMLInputElement;
    private readonly actionConfirmBtn: HTMLButtonElement;
    private readonly feedbackBar: HTMLDivElement;
    private readonly progressWrap: HTMLDivElement;
    private readonly progressBar: HTMLProgressElement;
    private readonly progressLabel: HTMLSpanElement;
    private readonly dropOverlay: HTMLDivElement;
    private readonly tableHead: HTMLTableSectionElement;
    private readonly tableBody: HTMLTableSectionElement;
    private readonly loadMoreWrap: HTMLDivElement;
    private readonly loadMoreBtn: HTMLButtonElement;
    private readonly statsText: HTMLSpanElement;
    private readonly metaText: HTMLSpanElement;

    private state: BrowserUrlState;
    private currentOffset = 0;
    private loadedCount = 0;
    private totalItems = 0;
    private currentAbortController: AbortController | null = null;
    private searchDebounceTimer: number | null = null;
    private activeInlineAction: InlineActionMode | null = null;
    private dragCounter = 0;
    private readonly unsubscribePopstate: () => void;

    public constructor(options: FileBrowserDialogOptions) {
        this.api = new ApiClient(options.apiBaseUrl);
        this.trigger = options.trigger;
        this.searchDebounceMs = options.searchDebounceMs ?? 200;
        this.state = readUrlState();

        this.dialog = document.createElement("dialog");
        this.dialog.className = "fb-dialog";
        this.dialog.setAttribute("aria-label", "File and Directory Browser");

        // Header
        const header = document.createElement("header");
        header.className = "fb-header";

        const titleGroup = document.createElement("div");
        titleGroup.className = "fb-title-group";
        const heading = document.createElement("h2");
        heading.className = "fb-title";
        heading.textContent = "File & Directory Browser";
        this.modeBadge = document.createElement("span");
        this.modeBadge.className = "fb-badge";
        this.modeBadge.textContent = "Browse";
        titleGroup.append(heading, this.modeBadge);

        const headerActions = document.createElement("div");
        headerActions.className = "fb-header-actions";

        const copyLinkBtn = document.createElement("button");
        copyLinkBtn.type = "button";
        copyLinkBtn.className = "fb-btn fb-btn--ghost";
        copyLinkBtn.textContent = "Copy Link";
        copyLinkBtn.addEventListener("click", () => void this.copyCurrentLink());

        const closeBtn = document.createElement("button");
        closeBtn.type = "button";
        closeBtn.className = "fb-btn fb-btn--ghost fb-close-btn";
        closeBtn.setAttribute("aria-label", "Close file browser");
        closeBtn.textContent = "Close";
        closeBtn.addEventListener("click", () => this.close());

        headerActions.append(copyLinkBtn, closeBtn);
        header.append(titleGroup, headerActions);

        // Toolbar row 1: Breadcrumbs + Up
        const navBar = document.createElement("div");
        navBar.className = "fb-navbar";

        this.upBtn = document.createElement("button");
        this.upBtn.type = "button";
        this.upBtn.className = "fb-btn fb-btn--sm";
        this.upBtn.textContent = "Up";
        this.upBtn.addEventListener("click", () => this.navigateUp());

        this.breadcrumbsNav = document.createElement("nav");
        this.breadcrumbsNav.className = "fb-breadcrumbs";
        this.breadcrumbsNav.setAttribute("aria-label", "Directory path");

        navBar.append(this.upBtn, this.breadcrumbsNav);

        // Toolbar row 2: Search + File operations
        const toolbar = document.createElement("div");
        toolbar.className = "fb-toolbar";

        const searchWrap = document.createElement("div");
        searchWrap.className = "fb-search-wrap";

        this.searchInput = document.createElement("input");
        this.searchInput.type = "search";
        this.searchInput.className = "fb-input fb-search-input";
        this.searchInput.placeholder = "Search files and folders in current directory...";
        this.searchInput.setAttribute("aria-label", "Search files and folders");

        this.clearSearchBtn = document.createElement("button");
        this.clearSearchBtn.type = "button";
        this.clearSearchBtn.className = "fb-btn fb-btn--sm";
        this.clearSearchBtn.textContent = "Clear";
        this.clearSearchBtn.hidden = true;
        this.clearSearchBtn.addEventListener("click", () => this.clearSearch());

        searchWrap.append(this.searchInput, this.clearSearchBtn);

        const actionsBar = document.createElement("div");
        actionsBar.className = "fb-toolbar-actions";

        this.fileInput = document.createElement("input");
        this.fileInput.type = "file";
        this.fileInput.multiple = true;
        this.fileInput.hidden = true;
        this.fileInput.addEventListener("change", () => {
            if (this.fileInput.files && this.fileInput.files.length > 0) {
                void this.handleUpload(this.fileInput.files);
                this.fileInput.value = "";
            }
        });

        const uploadBtn = document.createElement("button");
        uploadBtn.type = "button";
        uploadBtn.className = "fb-btn fb-btn--primary";
        uploadBtn.textContent = "Upload";
        uploadBtn.addEventListener("click", () => this.fileInput.click());

        const overwriteLabel = document.createElement("label");
        overwriteLabel.className = "fb-checkbox-label";
        this.overwriteUploadCheckbox = document.createElement("input");
        this.overwriteUploadCheckbox.type = "checkbox";
        const overwriteSpan = document.createElement("span");
        overwriteSpan.textContent = "Overwrite";
        overwriteLabel.append(this.overwriteUploadCheckbox, overwriteSpan);

        const newFolderBtn = document.createElement("button");
        newFolderBtn.type = "button";
        newFolderBtn.className = "fb-btn";
        newFolderBtn.textContent = "New Folder";
        newFolderBtn.addEventListener("click", () => this.openInlineAction({ kind: "new-folder" }));

        const refreshBtn = document.createElement("button");
        refreshBtn.type = "button";
        refreshBtn.className = "fb-btn";
        refreshBtn.textContent = "Refresh";
        refreshBtn.addEventListener("click", () => void this.loadCurrentView(false));

        actionsBar.append(this.fileInput, uploadBtn, overwriteLabel, newFolderBtn, refreshBtn);
        toolbar.append(searchWrap, actionsBar);

        // Inline action panel (New Folder / Move / Copy / Delete)
        this.actionPanel = document.createElement("form");
        this.actionPanel.className = "fb-action-panel";
        this.actionPanel.hidden = true;

        this.actionTitle = document.createElement("span");
        this.actionTitle.className = "fb-action-title";

        this.actionInputWrap = document.createElement("div");
        this.actionInputWrap.className = "fb-action-input-wrap";
        this.actionInput = document.createElement("input");
        this.actionInput.type = "text";
        this.actionInput.className = "fb-input";
        this.actionInputWrap.appendChild(this.actionInput);

        this.actionOverwriteWrap = document.createElement("label");
        this.actionOverwriteWrap.className = "fb-checkbox-label";
        this.actionOverwriteCheckbox = document.createElement("input");
        this.actionOverwriteCheckbox.type = "checkbox";
        const actionOverwriteText = document.createElement("span");
        actionOverwriteText.textContent = "Overwrite existing";
        this.actionOverwriteWrap.append(this.actionOverwriteCheckbox, actionOverwriteText);

        this.actionConfirmBtn = document.createElement("button");
        this.actionConfirmBtn.type = "submit";
        this.actionConfirmBtn.className = "fb-btn fb-btn--primary fb-btn--sm";
        this.actionConfirmBtn.textContent = "Confirm";

        const actionCancelBtn = document.createElement("button");
        actionCancelBtn.type = "button";
        actionCancelBtn.className = "fb-btn fb-btn--sm";
        actionCancelBtn.textContent = "Cancel";
        actionCancelBtn.addEventListener("click", () => this.closeInlineAction());

        this.actionPanel.append(
            this.actionTitle,
            this.actionInputWrap,
            this.actionOverwriteWrap,
            this.actionConfirmBtn,
            actionCancelBtn
        );
        this.actionPanel.addEventListener("submit", (evt) => {
            evt.preventDefault();
            void this.submitInlineAction();
        });

        // Feedback & Upload progress bars
        this.feedbackBar = document.createElement("div");
        this.feedbackBar.className = "fb-feedback";
        this.feedbackBar.setAttribute("role", "status");
        this.feedbackBar.hidden = true;

        this.progressWrap = document.createElement("div");
        this.progressWrap.className = "fb-progress-wrap";
        this.progressWrap.hidden = true;
        this.progressBar = document.createElement("progress");
        this.progressBar.max = 100;
        this.progressBar.value = 0;
        this.progressLabel = document.createElement("span");
        this.progressLabel.className = "fb-progress-label";
        this.progressWrap.append(this.progressBar, this.progressLabel);

        // Main table container
        const bodyWrap = document.createElement("div");
        bodyWrap.className = "fb-body";

        this.dropOverlay = document.createElement("div");
        this.dropOverlay.className = "fb-drop-overlay";
        this.dropOverlay.hidden = true;
        this.dropOverlay.textContent = "Drop files here to upload to the current folder";

        const table = document.createElement("table");
        table.className = "fb-table";

        this.tableHead = document.createElement("thead");
        this.tableHead.appendChild(this.buildTableHeaderRow());

        this.tableBody = document.createElement("tbody");
        table.append(this.tableHead, this.tableBody);

        this.loadMoreWrap = document.createElement("div");
        this.loadMoreWrap.className = "fb-load-more";
        this.loadMoreWrap.hidden = true;
        this.loadMoreBtn = document.createElement("button");
        this.loadMoreBtn.type = "button";
        this.loadMoreBtn.className = "fb-btn";
        this.loadMoreBtn.textContent = "Load more items";
        this.loadMoreBtn.addEventListener("click", () => void this.loadNextPage());
        this.loadMoreWrap.appendChild(this.loadMoreBtn);

        bodyWrap.append(this.dropOverlay, table, this.loadMoreWrap);

        // Footer status bar
        const footer = document.createElement("footer");
        footer.className = "fb-footer";
        this.statsText = document.createElement("span");
        this.statsText.className = "fb-stats";
        this.metaText = document.createElement("span");
        this.metaText.className = "fb-meta";
        footer.append(this.statsText, this.metaText);

        this.dialog.append(
            header,
            navBar,
            toolbar,
            this.actionPanel,
            this.feedbackBar,
            this.progressWrap,
            bodyWrap,
            footer
        );

        const mountPoint = options.mountPoint ?? document.body;
        mountPoint.appendChild(this.dialog);

        this.bindEvents(bodyWrap);
        this.unsubscribePopstate = subscribeUrlState((nextState) => this.applyExternalState(nextState));

        // Synchronize initial deep-linked URL state on startup
        this.syncControlsFromState();
        if (this.state.open) {
            this.showDialogElement();
            void this.loadCurrentView(false);
        }
    }

    public open(): void {
        if (!this.state.open) {
            this.updateState({ ...this.state, open: true }, "push");
        }
        this.showDialogElement();
        void this.loadCurrentView(false);
    }

    public close(): void {
        this.closeInlineAction();
        this.abortInFlight();
        if (this.dialog.open) {
            this.dialog.close();
        }
        if (this.state.open) {
            this.updateState({ ...this.state, open: false }, "push");
        }
    }

    public destroy(): void {
        this.abortInFlight();
        this.unsubscribePopstate();
        this.dialog.remove();
    }

    private bindEvents(dropTarget: HTMLElement): void {
        this.trigger.addEventListener("click", () => this.open());

        // Native Escape key closes <dialog>; keep URL state in sync
        this.dialog.addEventListener("cancel", (evt) => {
            evt.preventDefault();
            this.close();
        });

        // Clicking backdrop outside dialog box closes it
        this.dialog.addEventListener("click", (evt) => {
            if (evt.target === this.dialog) {
                this.close();
            }
        });

        // Delegated breadcrumb clicks
        this.breadcrumbsNav.addEventListener("click", (evt) => {
            const target = (evt.target as HTMLElement).closest<HTMLButtonElement>("button[data-path]");
            if (!target) return;
            const path = target.dataset.path ?? "";
            this.navigateToPath(path);
        });

        // Delegated sort header clicks
        this.tableHead.addEventListener("click", (evt) => {
            const target = (evt.target as HTMLElement).closest<HTMLButtonElement>("button[data-sort]");
            if (!target) return;
            const field = target.dataset.sort as SortField;
            const nextDir: SortDirection =
                this.state.sort === field && this.state.dir === "asc" ? "desc" : "asc";
            this.updateState({ ...this.state, sort: field, dir: nextDir }, "replace");
            void this.loadCurrentView(false);
        });

        // Delegated row action clicks
        this.tableBody.addEventListener("click", (evt) => {
            const target = (evt.target as HTMLElement).closest<HTMLButtonElement>("button[data-action]");
            if (!target) return;

            const action = target.dataset.action;
            const path = target.dataset.path ?? "";

            switch (action) {
                case "open-dir":
                    this.navigateToPath(path);
                    break;
                case "copy":
                    this.openInlineAction({ kind: "copy", sourcePath: path });
                    break;
                case "move":
                    this.openInlineAction({ kind: "move", sourcePath: path });
                    break;
                case "delete":
                    this.openInlineAction({ kind: "delete", targetPath: path });
                    break;
            }
        });

        // Debounced search input
        this.searchInput.addEventListener("input", () => {
            const nextQuery = this.searchInput.value.trim();
            this.clearSearchBtn.hidden = nextQuery.length === 0;

            if (this.searchDebounceTimer !== null) {
                window.clearTimeout(this.searchDebounceTimer);
            }

            this.searchDebounceTimer = window.setTimeout(() => {
                this.searchDebounceTimer = null;
                if (nextQuery !== this.state.query) {
                    this.updateState({ ...this.state, query: nextQuery }, "replace");
                    void this.loadCurrentView(false);
                }
            }, this.searchDebounceMs);
        });

        this.searchInput.addEventListener("keydown", (evt) => {
            if (evt.key === "Enter") {
                evt.preventDefault();
                if (this.searchDebounceTimer !== null) {
                    window.clearTimeout(this.searchDebounceTimer);
                    this.searchDebounceTimer = null;
                }
                const nextQuery = this.searchInput.value.trim();
                this.updateState({ ...this.state, query: nextQuery }, "push");
                void this.loadCurrentView(false);
            }
        });

        // Drag-and-drop file upload
        dropTarget.addEventListener("dragenter", (evt) => {
            if (!evt.dataTransfer?.types.includes("Files")) return;
            evt.preventDefault();
            this.dragCounter++;
            this.dropOverlay.hidden = false;
        });

        dropTarget.addEventListener("dragover", (evt) => {
            if (!evt.dataTransfer?.types.includes("Files")) return;
            evt.preventDefault();
            evt.dataTransfer.dropEffect = "copy";
        });

        dropTarget.addEventListener("dragleave", (evt) => {
            if (!evt.dataTransfer?.types.includes("Files")) return;
            evt.preventDefault();
            this.dragCounter = Math.max(0, this.dragCounter - 1);
            if (this.dragCounter === 0) {
                this.dropOverlay.hidden = true;
            }
        });

        dropTarget.addEventListener("drop", (evt) => {
            evt.preventDefault();
            this.dragCounter = 0;
            this.dropOverlay.hidden = true;
            const droppedFiles = evt.dataTransfer?.files;
            if (droppedFiles && droppedFiles.length > 0) {
                void this.handleUpload(droppedFiles);
            }
        });
    }

    private buildTableHeaderRow(): HTMLTableRowElement {
        const tr = document.createElement("tr");
        const columns: ReadonlyArray<{ field: SortField | null; label: string; className: string }> = [
            { field: "name", label: "Name", className: "fb-col-name" },
            { field: "type", label: "Type", className: "fb-col-type" },
            { field: "size", label: "Size", className: "fb-col-size" },
            { field: "modified", label: "Modified", className: "fb-col-modified" },
            { field: null, label: "Actions", className: "fb-col-actions" }
        ];

        for (const col of columns) {
            const th = document.createElement("th");
            th.scope = "col";
            th.className = col.className;

            if (col.field) {
                const btn = document.createElement("button");
                btn.type = "button";
                btn.className = "fb-sort-btn";
                btn.dataset.sort = col.field;
                btn.textContent = col.label;
                th.appendChild(btn);
            } else {
                th.textContent = col.label;
            }

            tr.appendChild(th);
        }

        return tr;
    }

    private showDialogElement(): void {
        if (!this.dialog.open) {
            this.dialog.showModal();
        }
    }

    private updateState(next: BrowserUrlState, historyMode: "push" | "replace"): void {
        this.state = next;
        writeUrlState(next, historyMode);
        this.syncControlsFromState();
    }

    private applyExternalState(next: BrowserUrlState): void {
        this.state = next;
        this.syncControlsFromState();

        if (next.open) {
            this.showDialogElement();
            void this.loadCurrentView(false);
        } else if (this.dialog.open) {
            this.abortInFlight();
            this.dialog.close();
        }
    }

    private syncControlsFromState(): void {
        if (this.searchInput.value !== this.state.query) {
            this.searchInput.value = this.state.query;
        }
        this.clearSearchBtn.hidden = this.state.query.length === 0;
        this.modeBadge.textContent = this.state.query.length > 0 ? "Search" : "Browse";
        this.modeBadge.className = this.state.query.length > 0 ? "fb-badge fb-badge--search" : "fb-badge";
        this.upBtn.disabled = this.state.path.length === 0 && this.state.query.length === 0;

        // Update sort header indicators
        const buttons = this.tableHead.querySelectorAll<HTMLButtonElement>("button[data-sort]");
        for (const btn of buttons) {
            const field = btn.dataset.sort as SortField;
            const isActive = field === this.state.sort;
            btn.classList.toggle("fb-sort-btn--active", isActive);
            btn.dataset.dir = isActive ? this.state.dir : "";
            const baseLabel = field.charAt(0).toUpperCase() + field.slice(1);
            btn.textContent = isActive
                ? `${baseLabel} ${this.state.dir === "asc" ? "▲" : "▼"}`
                : baseLabel;
        }
    }

    private navigateToPath(path: string): void {
        this.closeInlineAction();
        this.updateState({ ...this.state, path, query: "" }, "push");
        void this.loadCurrentView(false);
    }

    private navigateUp(): void {
        if (this.state.query.length > 0) {
            this.clearSearch();
            return;
        }
        if (this.state.path.length === 0) {
            return;
        }
        this.navigateToPath(getParentPath(this.state.path));
    }

    private clearSearch(): void {
        if (this.searchDebounceTimer !== null) {
            window.clearTimeout(this.searchDebounceTimer);
            this.searchDebounceTimer = null;
        }
        this.updateState({ ...this.state, query: "" }, "push");
        void this.loadCurrentView(false);
    }

    private abortInFlight(): void {
        if (this.currentAbortController) {
            this.currentAbortController.abort();
            this.currentAbortController = null;
        }
    }

    private async loadCurrentView(append: boolean): Promise<void> {
        this.abortInFlight();
        const controller = new AbortController();
        this.currentAbortController = controller;

        if (!append) {
            this.currentOffset = 0;
            this.loadedCount = 0;
            this.clearFeedback();
            this.metaText.textContent = "Loading...";
        }

        try {
            if (this.state.query.length > 0) {
                const result = await this.api.search(
                    {
                        path: this.state.path,
                        query: this.state.query,
                        sort: this.state.sort,
                        dir: this.state.dir
                    },
                    controller.signal
                );
                this.renderSearchResponse(result);
            } else {
                const result = await this.api.browse(
                    {
                        path: this.state.path,
                        sort: this.state.sort,
                        dir: this.state.dir,
                        offset: append ? this.currentOffset : 0
                    },
                    controller.signal
                );
                this.renderBrowseResponse(result, append);
            }
        } catch (err) {
            if (err instanceof DOMException && err.name === "AbortError") {
                return;
            }
            this.showError(err);
            this.metaText.textContent = "";
        } finally {
            if (this.currentAbortController === controller) {
                this.currentAbortController = null;
            }
        }
    }

    private async loadNextPage(): Promise<void> {
        this.loadMoreBtn.disabled = true;
        try {
            await this.loadCurrentView(true);
        } finally {
            this.loadMoreBtn.disabled = false;
        }
    }

    private renderBrowseResponse(response: BrowseResponse, append: boolean): void {
        this.renderBreadcrumbs(response.breadcrumbs);
        this.upBtn.disabled = response.parentPath === null;

        renderEntriesTable(this.tableBody, {
            entries: response.entries,
            isSearchMode: false,
            append,
            getDownloadUrl: (p) => this.api.getDownloadUrl(p)
        });

        this.loadedCount = append ? this.loadedCount + response.entries.length : response.entries.length;
        this.currentOffset = response.offset + response.entries.length;
        this.totalItems = response.totalItems;

        this.loadMoreWrap.hidden = !response.hasMore;
        if (response.hasMore) {
            const remaining = Math.max(0, response.totalItems - this.loadedCount);
            this.loadMoreBtn.textContent = `Load more (${remaining} remaining)`;
        }

        this.renderStats(response.stats);
        this.metaText.textContent =
            this.totalItems > this.loadedCount
                ? `Showing ${this.loadedCount} of ${this.totalItems} items`
                : response.currentPath
                    ? `/${response.currentPath}`
                    : "/ (Home)";
    }

    private renderSearchResponse(response: SearchResponse): void {
        this.renderBreadcrumbs(buildLocalBreadcrumbs(response.scopePath));
        this.upBtn.disabled = false;

        renderEntriesTable(this.tableBody, {
            entries: response.entries,
            isSearchMode: true,
            append: false,
            getDownloadUrl: (p) => this.api.getDownloadUrl(p)
        });

        this.loadMoreWrap.hidden = true;
        this.renderStats(response.stats);

        const scopeLabel = response.scopePath ? `/${response.scopePath}` : "Home";
        const truncatedNote = response.truncated ? " (result limit reached)" : "";
        this.metaText.textContent = `Search "${response.query}" in ${scopeLabel} — ${response.elapsedMs} ms${truncatedNote}`;
    }

    private renderBreadcrumbs(items: readonly BreadcrumbItem[]): void {
        const fragment = document.createDocumentFragment();
        items.forEach((item, index) => {
            if (index > 0) {
                const sep = document.createElement("span");
                sep.className = "fb-crumb-sep";
                sep.setAttribute("aria-hidden", "true");
                sep.textContent = "/";
                fragment.appendChild(sep);
            }

            const btn = document.createElement("button");
            btn.type = "button";
            btn.className =
                index === items.length - 1 ? "fb-crumb fb-crumb--current" : "fb-crumb";
            btn.dataset.path = item.path;
            btn.textContent = item.name;
            fragment.appendChild(btn);
        });

        this.breadcrumbsNav.replaceChildren(fragment);
    }

    private renderStats(stats: ViewStats): void {
        const folderLabel = stats.folderCount === 1 ? "folder" : "folders";
        const fileLabel = stats.fileCount === 1 ? "file" : "files";
        this.statsText.textContent =
            `${stats.folderCount} ${folderLabel} • ${stats.fileCount} ${fileLabel} • ${formatBytes(stats.totalSizeBytes)}`;
    }

    private async handleUpload(files: FileList): Promise<void> {
        const targetPath = this.state.path;
        const overwrite = this.overwriteUploadCheckbox.checked;

        this.clearFeedback();
        this.progressWrap.hidden = false;
        this.progressBar.value = 0;
        this.progressLabel.textContent = `Uploading ${files.length} file(s)... 0%`;

        const { promise } = this.api.upload(targetPath, files, overwrite, (percent) => {
            this.progressBar.value = percent;
            this.progressLabel.textContent = `Uploading ${files.length} file(s)... ${percent}%`;
        });

        try {
            const response = await promise;
            this.showSuccess(`Uploaded ${response.uploaded.length} file(s) to ${targetPath || "Home"}.`);
            await this.loadCurrentView(false);
        } catch (err) {
            this.showError(err);
        } finally {
            this.progressWrap.hidden = true;
        }
    }

    private openInlineAction(mode: InlineActionMode): void {
        this.activeInlineAction = mode;
        this.actionPanel.hidden = false;
        this.actionOverwriteCheckbox.checked = false;

        switch (mode.kind) {
            case "new-folder":
                this.actionTitle.textContent = `New folder in ${this.state.path || "Home"}:`;
                this.actionInputWrap.hidden = false;
                this.actionOverwriteWrap.hidden = true;
                this.actionInput.placeholder = "Folder name";
                this.actionInput.value = "";
                this.actionConfirmBtn.textContent = "Create";
                this.actionConfirmBtn.className = "fb-btn fb-btn--primary fb-btn--sm";
                this.actionInput.focus();
                break;

            case "move":
                this.actionTitle.textContent = `Move / rename "${mode.sourcePath}" to:`;
                this.actionInputWrap.hidden = false;
                this.actionOverwriteWrap.hidden = false;
                this.actionInput.placeholder = "Destination relative path (e.g. Documents/new-name.txt)";
                this.actionInput.value = mode.sourcePath;
                this.actionConfirmBtn.textContent = "Move";
                this.actionConfirmBtn.className = "fb-btn fb-btn--primary fb-btn--sm";
                this.actionInput.focus();
                this.actionInput.select();
                break;

            case "copy": {
                const parent = getParentPath(mode.sourcePath);
                const base = getBaseName(mode.sourcePath);
                const suggested = joinRelativePath(parent, suggestCopyName(base));
                this.actionTitle.textContent = `Copy "${mode.sourcePath}" to:`;
                this.actionInputWrap.hidden = false;
                this.actionOverwriteWrap.hidden = false;
                this.actionInput.placeholder = "Destination relative path";
                this.actionInput.value = suggested;
                this.actionConfirmBtn.textContent = "Copy";
                this.actionConfirmBtn.className = "fb-btn fb-btn--primary fb-btn--sm";
                this.actionInput.focus();
                this.actionInput.select();
                break;
            }

            case "delete":
                this.actionTitle.textContent = `Permanently delete "${mode.targetPath}"?`;
                this.actionInputWrap.hidden = true;
                this.actionOverwriteWrap.hidden = true;
                this.actionConfirmBtn.textContent = "Delete";
                this.actionConfirmBtn.className = "fb-btn fb-btn--danger fb-btn--sm";
                this.actionConfirmBtn.focus();
                break;
        }
    }

    private closeInlineAction(): void {
        this.activeInlineAction = null;
        this.actionPanel.hidden = true;
        this.actionInput.value = "";
    }

    private async submitInlineAction(): Promise<void> {
        const mode = this.activeInlineAction;
        if (!mode) return;

        this.actionConfirmBtn.disabled = true;
        try {
            switch (mode.kind) {
                case "new-folder": {
                    const name = this.actionInput.value.trim();
                    if (!name) {
                        this.showError(new Error("Please enter a folder name."));
                        return;
                    }
                    const created = await this.api.createFolder(this.state.path, name);
                    this.closeInlineAction();
                    this.showSuccess(`Created folder "${created.name}".`);
                    await this.loadCurrentView(false);
                    break;
                }

                case "move": {
                    const dest = this.actionInput.value.trim();
                    if (!dest) {
                        this.showError(new Error("Please enter a destination path."));
                        return;
                    }
                    const moved = await this.api.move(mode.sourcePath, dest, this.actionOverwriteCheckbox.checked);
                    this.closeInlineAction();
                    this.showSuccess(`Moved to "${moved.relativePath}".`);
                    await this.loadCurrentView(false);
                    break;
                }

                case "copy": {
                    const dest = this.actionInput.value.trim();
                    if (!dest) {
                        this.showError(new Error("Please enter a destination path."));
                        return;
                    }
                    const copied = await this.api.copy(mode.sourcePath, dest, this.actionOverwriteCheckbox.checked);
                    this.closeInlineAction();
                    this.showSuccess(`Copied to "${copied.relativePath}".`);
                    await this.loadCurrentView(false);
                    break;
                }

                case "delete": {
                    await this.api.deleteItem(mode.targetPath, true);
                    this.closeInlineAction();
                    this.showSuccess(`Deleted "${mode.targetPath}".`);
                    await this.loadCurrentView(false);
                    break;
                }
            }
        } catch (err) {
            this.showError(err);
        } finally {
            this.actionConfirmBtn.disabled = false;
        }
    }

    private async copyCurrentLink(): Promise<void> {
        try {
            await navigator.clipboard.writeText(window.location.href);
            this.showSuccess("Deep link copied to clipboard.");
        } catch {
            this.showSuccess(`Current URL: ${window.location.href}`);
        }
    }

    private showSuccess(message: string): void {
        this.feedbackBar.className = "fb-feedback fb-feedback--success";
        this.feedbackBar.textContent = message;
        this.feedbackBar.hidden = false;
    }

    private showError(err: unknown): void {
        const message =
            err instanceof ApiError
                ? `${err.title}: ${err.message}`
                : err instanceof Error
                    ? err.message
                    : "An unexpected error occurred.";
        this.feedbackBar.className = "fb-feedback fb-feedback--error";
        this.feedbackBar.textContent = message;
        this.feedbackBar.hidden = false;
    }

    private clearFeedback(): void {
        this.feedbackBar.hidden = true;
        this.feedbackBar.textContent = "";
    }
}

function buildLocalBreadcrumbs(relativePath: string): BreadcrumbItem[] {
    const items: BreadcrumbItem[] = [{ name: "Home", path: "" }];
    if (!relativePath) {
        return items;
    }

    const parts = relativePath.split("/").filter(Boolean);
    let current = "";
    for (const part of parts) {
        current = current ? `${current}/${part}` : part;
        items.push({ name: part, path: current });
    }
    return items;
}

function suggestCopyName(name: string): string {
    const dot = name.lastIndexOf(".");
    if (dot <= 0) {
        return `${name}-copy`;
    }
    return `${name.slice(0, dot)}-copy${name.slice(dot)}`;
}
