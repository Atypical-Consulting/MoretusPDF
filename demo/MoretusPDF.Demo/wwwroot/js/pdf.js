// Browser helpers for MoretusPDF Studio, imported by Services/PdfInterop.cs as "./js/pdf.js".
// Byte arrays arrive from .NET as Uint8Array.

/** Wraps bytes in a Blob and returns an object URL (for an <iframe> preview or a link). Revoke it when done. */
export function createObjectUrl(bytes, mime) {
    const blob = new Blob([bytes], { type: mime || "application/pdf" });
    return URL.createObjectURL(blob);
}

/** Alias of createObjectUrl, named after its main use. */
export const setPreview = createObjectUrl;

/** Releases a URL made by createObjectUrl. */
export function revokeObjectUrl(url) {
    if (url) {
        URL.revokeObjectURL(url);
    }
}

/** Saves bytes as a file through a temporary <a download> link. */
export function downloadBytes(fileName, bytes, mime) {
    const url = createObjectUrl(bytes, mime || "application/octet-stream");
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    link.rel = "noopener";
    link.style.display = "none";
    document.body.appendChild(link);
    link.click();
    link.remove();
    // Give the browser time to start the download before the URL goes away.
    setTimeout(() => URL.revokeObjectURL(url), 10000);
}

/** Copies text to the clipboard; returns false when the browser refuses. */
export async function copyText(text) {
    try {
        await navigator.clipboard.writeText(text);
        return true;
    } catch {
        return false;
    }
}

/** localStorage access that never throws (private mode, storage disabled): null when unavailable. */
export function storageGet(key) {
    try {
        return window.localStorage.getItem(key);
    } catch {
        return null;
    }
}

/** Returns false when the value could not be stored (quota, storage disabled). */
export function storageSet(key, value) {
    try {
        window.localStorage.setItem(key, value);
        return true;
    } catch {
        return false;
    }
}

export function storageRemove(key) {
    try {
        window.localStorage.removeItem(key);
    } catch {
        // Storage unavailable: nothing to remove.
    }
}

/** Moves keyboard focus to the element with this id (after a re-render). Returns false when it is not in the page. */
export function focusById(id, preventScroll) {
    const element = document.getElementById(id);
    if (!element) {
        return false;
    }
    element.focus({ preventScroll: !!preventScroll });
    return true;
}

/** Scrolls the element with this id into view when it is outside the viewport (small screens). */
export function revealById(id) {
    const element = document.getElementById(id);
    if (!element) {
        return;
    }
    const box = element.getBoundingClientRect();
    if (box.top < 0 || box.top > window.innerHeight - 80) {
        const smooth = !window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        element.scrollIntoView({ behavior: smooth ? "smooth" : "auto", block: "start" });
    }
}
