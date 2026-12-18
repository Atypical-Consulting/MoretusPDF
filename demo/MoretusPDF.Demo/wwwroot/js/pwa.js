// Offline support for MoretusPDF Studio, imported by js/boot.js once the app has started, so the first visit
// downloads exactly what it did without it. Registers the worker (service-worker.published.js says what it caches).
// The development server (localhost) gets none: it serves unpublished files that change on every build.

async function start() {
    if (!('serviceWorker' in navigator) || location.hostname === 'localhost') {
        return;
    }
    // Relative to <base href>, which is the site's own path: "/" locally, "/MoretusPDF/" on GitHub Pages. The browser
    // re-fetches the worker on every navigation, never from the HTTP cache: a new deploy is seen at once.
    const registration = await navigator.serviceWorker.register('service-worker.js', { scope: './', updateViaCache: 'none' });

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
