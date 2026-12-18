// Page thumbnails for MoretusPDF Studio, imported on demand by Components/PageThumbnails.razor as "./js/thumbnails.js".
// pdf.js (vendored under ./pdfjs/, see its README) is imported only when the first document is opened, so no other
// page downloads it. Everything runs in the browser: the PDF never leaves the page.

const MAX_CONCURRENT_RENDERS = 3;

let pdfjsPromise = null;
const documents = new Map();
let nextId = 1;

function loadPdfjs() {
    pdfjsPromise ??= import("./pdfjs/pdf.min.mjs").then(pdfjs => {
        pdfjs.GlobalWorkerOptions.workerSrc = new URL("./pdfjs/pdf.worker.min.mjs", import.meta.url).href;
        return pdfjs;
    });
    return pdfjsPromise;
}

/** Opens a PDF from its bytes. Returns { id, pageCount }; release it with close(id). */
export async function open(bytes) {
    const pdfjs = await loadPdfjs();
    // pdf.js transfers the buffer to its worker: hand it a copy so the caller's bytes stay usable.
    const task = pdfjs.getDocument({ data: bytes.slice(), isEvalSupported: false });
    const pdf = await task.promise;
    const id = nextId++;
    documents.set(id, { pdf, task, queue: [], active: 0, observer: null, closed: false });
    return { id, pageCount: pdf.numPages };
}

function pump(doc) {
    while (doc.active < MAX_CONCURRENT_RENDERS && doc.queue.length > 0 && !doc.closed) {
        const job = doc.queue.shift();
        doc.active++;
        job().finally(() => { doc.active--; pump(doc); });
    }
}

async function renderPage(doc, pageNumber, width, img) {
    const page = await doc.pdf.getPage(pageNumber);
    try {
        const base = page.getViewport({ scale: 1 });
        const ratio = window.devicePixelRatio || 1;
        const viewport = page.getViewport({ scale: (width * ratio) / base.width });
        const canvas = document.createElement("canvas");
        canvas.width = Math.ceil(viewport.width);
        canvas.height = Math.ceil(viewport.height);
        await page.render({ canvasContext: canvas.getContext("2d"), viewport, background: "white" }).promise;
        if (!doc.closed && img.isConnected) {
            img.src = canvas.toDataURL("image/png");
            img.dataset.rendered = "true";
        }
        canvas.width = canvas.height = 0;
    } finally {
        page.cleanup();
    }
}

/**
 * Watches every `img[data-source-page]` under `container` that is not watched yet and renders its page (the 1-based
 * number in the attribute) once the image's box comes within 200 px of the viewport, at most three pages at a time.
 * Offscreen pages are not rendered until scrolled near. Safe to call after every render: watched images are skipped.
 */
export function attach(id, container, width) {
    const doc = documents.get(id);
    if (!doc) {
        return;
    }

    doc.observer ??= new IntersectionObserver(entries => {
        for (const entry of entries) {
            if (!entry.isIntersecting) {
                continue;
            }

            doc.observer.unobserve(entry.target);
            doc.queue.push(entry.target.__thumbJob);
            pump(doc);
        }
    }, { rootMargin: "200px" });
    for (const img of container.querySelectorAll("img[data-source-page]")) {
        if (!img.__thumbJob) {
            const pageNumber = Number(img.dataset.sourcePage);
            img.__thumbJob = () => renderPage(doc, pageNumber, width, img).catch(() => {
                // Marked, and watched again by the next attach() so a transient failure gets another try.
                img.dataset.failed = "true";
                delete img.__thumbJob;
            });
            doc.observer.observe(img);
        }
    }
}

const KEYS = new Set([" ", "ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown", "Home", "End", "Delete"]);

/**
 * One-time wiring of the page grid. Blazor cannot cancel a key's default action per event, so it is done here: the
 * keys the grid handles never scroll the page, and Ctrl/Cmd+A selects pages rather than the whole document. Firefox
 * only starts a drag when the drag carries data, which Blazor cannot set.
 */
export function wire(container) {
    if (container.__wired) {
        return;
    }

    container.__wired = true;
    container.addEventListener("keydown", e => {
        if (e.target.tagName === "BUTTON" || !e.target.closest("[role='option']")) {
            return;
        }

        if (KEYS.has(e.key) || ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "a")) {
            e.preventDefault();
        }
    });
    container.addEventListener("dragstart", e => {
        e.dataTransfer?.setData("text/plain", "page");
    });
}

/** Releases the document and its worker. */
export async function close(id) {
    const doc = documents.get(id);
    if (!doc) {
        return;
    }

    doc.closed = true;
    doc.observer?.disconnect();
    doc.queue.length = 0;
    documents.delete(id);
    await doc.task.destroy();
}
