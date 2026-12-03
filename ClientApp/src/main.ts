import { FileBrowserDialog } from "./fileBrowserDialog.js";

function bootstrap(): void {
    const trigger = document.getElementById("open-file-browser-btn");
    if (!trigger) {
        return;
    }

    new FileBrowserDialog({
        trigger,
        mountPoint: document.body,
        apiBaseUrl: "/api/files"
    });
}

if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", bootstrap, { once: true });
} else {
    bootstrap();
}
