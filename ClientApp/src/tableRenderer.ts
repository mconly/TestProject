import { formatBytes, formatDate, getParentPath } from "./formatters.js";
import type { FileSystemEntry } from "./types.js";

export interface TableRenderOptions {
    entries: readonly FileSystemEntry[];
    isSearchMode: boolean;
    append: boolean;
    getDownloadUrl: (relativePath: string) => string;
}

export function renderEntriesTable(tbody: HTMLTableSectionElement, options: TableRenderOptions): void {
    const { entries, isSearchMode, append, getDownloadUrl } = options;

    if (!append && entries.length === 0) {
        const emptyRow = document.createElement("tr");
        emptyRow.className = "fb-empty-row";
        const cell = document.createElement("td");
        cell.colSpan = 5;
        cell.textContent = isSearchMode
            ? "No files or folders match your search."
            : "This folder is empty. Upload files or create a new folder to get started.";
        emptyRow.appendChild(cell);
        tbody.replaceChildren(emptyRow);
        return;
    }

    const fragment = document.createDocumentFragment();
    for (const entry of entries) {
        fragment.appendChild(createEntryRow(entry, isSearchMode, getDownloadUrl));
    }

    if (append) {
        tbody.appendChild(fragment);
    } else {
        tbody.replaceChildren(fragment);
    }
}

function createEntryRow(
    entry: FileSystemEntry,
    isSearchMode: boolean,
    getDownloadUrl: (relativePath: string) => string
): HTMLTableRowElement {
    const tr = document.createElement("tr");
    tr.className = entry.isDirectory ? "fb-row fb-row--dir" : "fb-row fb-row--file";
    tr.dataset.path = entry.relativePath;
    tr.dataset.isDirectory = entry.isDirectory ? "1" : "0";

    // Name column
    const nameTd = document.createElement("td");
    nameTd.className = "fb-cell-name";

    const nameWrap = document.createElement("div");
    nameWrap.className = "fb-name-wrap";

    const badge = document.createElement("span");
    badge.className = entry.isDirectory ? "fb-icon fb-icon--dir" : "fb-icon fb-icon--file";
    badge.setAttribute("aria-hidden", "true");
    badge.textContent = entry.isDirectory ? "DIR" : (entry.extension.slice(0, 4).toUpperCase() || "FILE");

    const nameStack = document.createElement("div");
    nameStack.className = "fb-name-stack";

    if (entry.isDirectory) {
        const openBtn = document.createElement("button");
        openBtn.type = "button";
        openBtn.className = "fb-link-btn";
        openBtn.dataset.action = "open-dir";
        openBtn.dataset.path = entry.relativePath;
        openBtn.textContent = entry.name;
        nameStack.appendChild(openBtn);
    } else {
        const nameText = document.createElement("span");
        nameText.className = "fb-file-name";
        nameText.textContent = entry.name;
        nameStack.appendChild(nameText);
    }

    if (isSearchMode) {
        const parent = getParentPath(entry.relativePath);
        const locationSpan = document.createElement("span");
        locationSpan.className = "fb-entry-location";
        locationSpan.textContent = parent ? `/${parent}` : "/";
        nameStack.appendChild(locationSpan);
    }

    nameWrap.append(badge, nameStack);
    nameTd.appendChild(nameWrap);

    // Type column
    const typeTd = document.createElement("td");
    typeTd.className = "fb-cell-type";
    typeTd.textContent = entry.isDirectory
        ? "Folder"
        : entry.extension
            ? entry.extension.toUpperCase()
            : "File";

    // Size column
    const sizeTd = document.createElement("td");
    sizeTd.className = "fb-cell-size";
    sizeTd.textContent = entry.isDirectory ? "—" : formatBytes(entry.sizeBytes);

    // Modified column
    const modTd = document.createElement("td");
    modTd.className = "fb-cell-modified";
    modTd.textContent = formatDate(entry.lastModifiedUtc);

    // Actions column
    const actionsTd = document.createElement("td");
    actionsTd.className = "fb-cell-actions";

    const actionsWrap = document.createElement("div");
    actionsWrap.className = "fb-row-actions";

    if (!entry.isDirectory) {
        const downloadLink = document.createElement("a");
        downloadLink.className = "fb-btn fb-btn--sm";
        downloadLink.href = getDownloadUrl(entry.relativePath);
        downloadLink.download = entry.name;
        downloadLink.textContent = "Download";
        actionsWrap.appendChild(downloadLink);
    } else if (isSearchMode) {
        const goBtn = createActionButton("Open", "open-dir", entry.relativePath);
        actionsWrap.appendChild(goBtn);
    }

    actionsWrap.append(
        createActionButton("Copy", "copy", entry.relativePath),
        createActionButton("Move", "move", entry.relativePath),
        createActionButton("Delete", "delete", entry.relativePath, "fb-btn--danger")
    );

    actionsTd.appendChild(actionsWrap);
    tr.append(nameTd, typeTd, sizeTd, modTd, actionsTd);
    return tr;
}

function createActionButton(
    label: string,
    action: string,
    path: string,
    extraClass?: string
): HTMLButtonElement {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = extraClass ? `fb-btn fb-btn--sm ${extraClass}` : "fb-btn fb-btn--sm";
    btn.dataset.action = action;
    btn.dataset.path = path;
    btn.textContent = label;
    return btn;
}
