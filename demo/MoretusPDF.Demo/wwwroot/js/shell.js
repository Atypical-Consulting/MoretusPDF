// Browser helpers for the Studio shell, imported by Layout/CommandPalette.razor as "./js/shell.js": the Ctrl+K /
// Cmd+K shortcut, which Blazor cannot hear when the focus is outside the app, and the native modal <dialog>, which
// traps the focus, closes on Escape and gives the focus back to where it was.

// One listener per palette: the router can render a new layout (and palette) before the old one is disposed.
const listeners = new Map();
let nextListener = 0;

/** Ctrl+K (Cmd+K on Apple devices) opens the dialog through .NET, or closes it when open. Returns a handle for stopListening. */
export function listenForShortcut(dotnet, dialogId) {
    const listener = event => {
        if ((event.ctrlKey || event.metaKey) && !event.altKey && !event.shiftKey && event.key.toLowerCase() === "k") {
            event.preventDefault();
            const dialog = document.getElementById(dialogId);
            if (dialog?.open) {
                dialog.close();
            } else {
                dotnet.invokeMethodAsync("OpenFromShortcut");
            }
        }
    };
    const handle = ++nextListener;
    listeners.set(handle, listener);
    document.addEventListener("keydown", listener);
    return handle;
}

export function stopListening(handle) {
    const listener = listeners.get(handle);
    if (listener) {
        document.removeEventListener("keydown", listener);
        listeners.delete(handle);
    }
}

/** True on Apple devices, where the shortcut is Cmd+K. */
export function isApple() {
    return /Mac|iPhone|iPad/.test(navigator.userAgentData?.platform ?? navigator.platform ?? "");
}

/** Opens the <dialog> with this id as a modal (the rest of the page becomes inert). */
export function showModal(id) {
    const dialog = document.getElementById(id);
    if (dialog && !dialog.open) {
        dialog.showModal();
    }
}

export function close(id) {
    document.getElementById(id)?.close();
}

/** Keeps the option with this id visible in its scrolling list. */
export function scrollIntoView(id) {
    document.getElementById(id)?.scrollIntoView({ block: "nearest" });
}
