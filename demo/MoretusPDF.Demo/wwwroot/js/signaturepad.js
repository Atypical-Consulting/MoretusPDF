// The signature pad of MoretusPDF Studio, imported on demand by Pages/Watermark.razor as "./js/signaturepad.js", so no
// other page downloads it. A canvas you draw on with a mouse, a pen or a finger (pointer events, touch-action: none);
// the drawing is returned as a PNG, cropped to the ink, with a transparent background. Nothing leaves the page.

const INK = "#1a237e";
const LINE_WIDTH = 2.4; // CSS pixels

/** Starts a pad on a canvas. `notify` (optional) is called with the number of strokes after every change. Returns a handle. */
export function create(canvas, notify) {
    const context = canvas.getContext("2d");
    const strokes = []; // each: an array of { x, y } in CSS pixels
    let current = null;
    let activePointer = null;

    function size() {
        const ratio = window.devicePixelRatio || 1;
        const width = Math.max(1, Math.round(canvas.clientWidth));
        const height = Math.max(1, Math.round(canvas.clientHeight));
        if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
            canvas.width = Math.round(width * ratio);
            canvas.height = Math.round(height * ratio);
        }
        context.setTransform(ratio, 0, 0, ratio, 0, 0);
        return { width, height };
    }

    function drawStroke(target, stroke, offsetX = 0, offsetY = 0) {
        if (stroke.length === 0) {
            return;
        }
        target.beginPath();
        if (stroke.length === 1) {
            // A tap: a dot.
            target.arc(stroke[0].x - offsetX, stroke[0].y - offsetY, LINE_WIDTH / 2, 0, Math.PI * 2);
            target.fillStyle = INK;
            target.fill();
            return;
        }
        target.moveTo(stroke[0].x - offsetX, stroke[0].y - offsetY);
        for (let i = 1; i < stroke.length - 1; i++) {
            const midX = (stroke[i].x + stroke[i + 1].x) / 2 - offsetX;
            const midY = (stroke[i].y + stroke[i + 1].y) / 2 - offsetY;
            target.quadraticCurveTo(stroke[i].x - offsetX, stroke[i].y - offsetY, midX, midY);
        }
        const last = stroke[stroke.length - 1];
        target.lineTo(last.x - offsetX, last.y - offsetY);
        target.strokeStyle = INK;
        target.lineWidth = LINE_WIDTH;
        target.lineCap = "round";
        target.lineJoin = "round";
        target.stroke();
    }

    function redraw() {
        const { width, height } = size();
        context.clearRect(0, 0, width, height);
        for (const stroke of strokes) {
            drawStroke(context, stroke);
        }
        if (current) {
            drawStroke(context, current);
        }
    }

    function changed() {
        redraw();
        canvas.dataset.strokes = String(strokes.length);
        if (notify) {
            notify.invokeMethodAsync("OnPadChanged", strokes.length);
        }
    }

    function point(event) {
        const rect = canvas.getBoundingClientRect();
        return { x: event.clientX - rect.left, y: event.clientY - rect.top };
    }

    const onDown = event => {
        if (activePointer !== null || (event.pointerType === "mouse" && event.button !== 0)) {
            return;
        }
        activePointer = event.pointerId;
        canvas.setPointerCapture(event.pointerId);
        current = [point(event)];
        redraw();
        event.preventDefault();
    };
    const onMove = event => {
        if (event.pointerId !== activePointer || !current) {
            return;
        }
        // Coalesced events keep a fast stroke smooth.
        const events = event.getCoalescedEvents ? event.getCoalescedEvents() : [event];
        for (const e of events.length > 0 ? events : [event]) {
            current.push(point(e));
        }
        redraw();
        event.preventDefault();
    };
    const onUp = event => {
        if (event.pointerId !== activePointer) {
            return;
        }
        activePointer = null;
        if (current) {
            strokes.push(current);
            current = null;
        }
        changed();
    };

    canvas.style.touchAction = "none";
    canvas.addEventListener("pointerdown", onDown);
    canvas.addEventListener("pointermove", onMove);
    canvas.addEventListener("pointerup", onUp);
    canvas.addEventListener("pointercancel", onUp);
    const observer = new ResizeObserver(() => redraw());
    observer.observe(canvas);
    redraw();
    canvas.dataset.strokes = "0";

    return {
        /** Removes the last stroke. */
        undo() {
            strokes.pop();
            changed();
        },
        /** Removes every stroke. */
        clear() {
            strokes.length = 0;
            changed();
        },
        /** The number of strokes. */
        count: () => strokes.length,
        /** The drawing as PNG bytes, cropped to the ink with a small margin; null when the pad is empty. */
        async toPng() {
            if (strokes.length === 0) {
                return null;
            }
            let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
            for (const stroke of strokes) {
                for (const p of stroke) {
                    minX = Math.min(minX, p.x); minY = Math.min(minY, p.y);
                    maxX = Math.max(maxX, p.x); maxY = Math.max(maxY, p.y);
                }
            }
            const pad = LINE_WIDTH * 2;
            minX -= pad; minY -= pad; maxX += pad; maxY += pad;
            const scale = 3; // sharp when printed
            const out = document.createElement("canvas");
            out.width = Math.max(1, Math.ceil((maxX - minX) * scale));
            out.height = Math.max(1, Math.ceil((maxY - minY) * scale));
            const target = out.getContext("2d");
            target.scale(scale, scale);
            for (const stroke of strokes) {
                drawStroke(target, stroke, minX, minY);
            }
            const blob = await new Promise(resolve => out.toBlob(resolve, "image/png"));
            return new Uint8Array(await blob.arrayBuffer());
        },
        /** Detaches the listeners. */
        dispose() {
            canvas.removeEventListener("pointerdown", onDown);
            canvas.removeEventListener("pointermove", onMove);
            canvas.removeEventListener("pointerup", onUp);
            canvas.removeEventListener("pointercancel", onUp);
            observer.disconnect();
        },
    };
}
