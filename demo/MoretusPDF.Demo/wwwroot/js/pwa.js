// Offline support for MoretusPDF Studio, imported by js/boot.js once the app has started, so the first visit
// downloads exactly what it did without it. Registers the worker (service-worker.published.js says what it caches)
// and offers each new deploy with the update toast.
// The development server (localhost) gets none: it serves unpublished files that change on every build.

/**
 * Shows the update toast (index.html) when a new worker waits: a new deploy. Its Reload activates that worker, then
 * reloads the page once it controls it; Later hides the toast until the next deploy. Never activated silently: the
 * running page may still need files of its own build (a lazy assembly), which the new worker would no longer hold.
 */
function offerUpdates(registration) {
    const toast = document.getElementById('update-toast');
    let reloading = false;
    navigator.serviceWorker.addEventListener('controllerchange', () => {
        if (reloading) {
            location.reload();
        } else {
            // The first install taking over this page, or a kill switch (service-worker.published.js): nothing to offer.
            toast.hidden = true;
        }
    });
    const offer = worker => {
        if (!worker || !navigator.serviceWorker.controller) {
            return; // The first install: there is no older version to replace.
        }
        toast.querySelector('[data-action="reload"]').onclick = () => {
            reloading = true;
            worker.postMessage({ type: 'skip-waiting' });
        };
        toast.querySelector('[data-action="later"]').onclick = () => {
            toast.hidden = true;
        };
        toast.hidden = false;
    };
    offer(registration.waiting);
    registration.addEventListener('updatefound', () => {
        const worker = registration.installing;
        worker?.addEventListener('statechange', () => {
            if (worker.state === 'installed') {
                offer(worker);
            }
        });
    });
    // Browsers look for a new worker on each page load; a tab left open for hours looks every hour.
    setInterval(() => registration.update().catch(() => {}), 60 * 60 * 1000);
}

async function start() {
    if (!('serviceWorker' in navigator) || location.hostname === 'localhost') {
        return;
    }
    // Relative to <base href>, which is the site's own path: "/" locally, "/MoretusPDF/" on GitHub Pages. The browser
    // re-fetches the worker on every navigation, never from the HTTP cache: a new deploy is seen at once.
    const registration = await navigator.serviceWorker.register('service-worker.js', { scope: './', updateViaCache: 'none' });
    offerUpdates(registration);

    // The worker did not exist while this page loaded its fonts, modules and assemblies: hand it the list, so the
    // next visit finds them in the cache too. It skips what it already holds.
    const ready = await navigator.serviceWorker.ready;
    const urls = performance.getEntriesByType('resource').map(entry => entry.name).filter(url => url.startsWith(registration.scope));
    await new Promise(resolve => {
        const channel = new MessageChannel();
        channel.port1.onmessage = resolve;
        ready.active.postMessage({ type: 'cache-loaded', urls }, [channel.port2]);
    });
    document.documentElement.dataset.offline = 'ready';
}

start().catch(error => console.warn('Offline support is unavailable:', error));
