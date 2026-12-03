const BYTE_UNITS = ["B", "KB", "MB", "GB", "TB"] as const;

export function formatBytes(bytes: number | null): string {
    if (bytes === null || bytes < 0) {
        return "—";
    }
    if (bytes === 0) {
        return "0 B";
    }

    let value = bytes;
    let unitIndex = 0;
    while (value >= 1024 && unitIndex < BYTE_UNITS.length - 1) {
        value /= 1024;
        unitIndex++;
    }

    const decimals = unitIndex === 0 ? 0 : value >= 100 ? 0 : value >= 10 ? 1 : 2;
    return `${value.toFixed(decimals)} ${BYTE_UNITS[unitIndex]}`;
}

export function formatDate(isoUtc: string): string {
    const date = new Date(isoUtc);
    if (Number.isNaN(date.getTime())) {
        return "—";
    }

    return date.toLocaleString(undefined, {
        year: "numeric",
        month: "short",
        day: "2-digit",
        hour: "2-digit",
        minute: "2-digit"
    });
}

export function getParentPath(relativePath: string): string {
    const idx = relativePath.lastIndexOf("/");
    return idx < 0 ? "" : relativePath.slice(0, idx);
}

export function getBaseName(relativePath: string): string {
    const idx = relativePath.lastIndexOf("/");
    return idx < 0 ? relativePath : relativePath.slice(idx + 1);
}

export function joinRelativePath(folder: string, name: string): string {
    const cleanFolder = folder.replace(/^\/+|\/+$/g, "");
    const cleanName = name.replace(/^\/+|\/+$/g, "");
    return cleanFolder ? `${cleanFolder}/${cleanName}` : cleanName;
}
