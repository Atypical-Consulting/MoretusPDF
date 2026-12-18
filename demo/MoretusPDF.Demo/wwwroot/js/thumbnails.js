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
    const pdf = await pdfjs.getDocument({ data: bytes.slice(), isEvalSupported: false }).promise;
    const id = nextId++;
    documents.set(id, { pdf, queue: [], active: 0, observer: null, closed: false });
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
 * Renders page `pageNumber` (1-based) into `img` once `img`'s box nears the viewport (200 px margin), at most three
 * pages at a time. Offscreen pages are not rendered until scrolled near.
 */
export function observe(id, img, pageNumber, width) {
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
            const job = entry.target.__thumbJob;
            if (job) {
                doc.queue.push(job);
                pump(doc);
            }
        }
    }, { rootMargin: "200px" });
    img.__thumbJob = () => renderPage(doc, pageNumber, width, img).catch(() => { img.dataset.failed = "true"; });
    doc.observer.observe(img);
}

/** Stops watching `img` (its page was deleted). */
export function unobserve(id, img) {
    documents.get(id)?.observer?.unobserve(img);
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
    await doc.pdf.destroy();
}
