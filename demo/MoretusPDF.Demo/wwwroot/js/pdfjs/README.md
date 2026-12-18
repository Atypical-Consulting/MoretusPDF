# pdf.js (vendored)

Mozilla pdf.js, used only to rasterise page thumbnails (`../thumbnails.js`). Loaded on demand by a dynamic
`import()`: nothing here is referenced from `index.html` or `boot.js`, so no other page downloads it.

- Package: `pdfjs-dist` **6.5.438** (npm), licence Apache-2.0 (`LICENSE.txt`, unchanged).
- Files, copied unmodified from `package/build/`:

| File | SHA-256 |
| --- | --- |
| `pdf.min.mjs` | `3a88402882cfa3e7e72c2c9b5149f52f0f88baf1c5b62aa11a41abdbc2072440` |
| `pdf.worker.min.mjs` | `1e64c8240e54735ec5913b37acd5134747799cb8c6bb3777c70adbc01232d2aa` |
| `LICENSE.txt` (`package/LICENSE`) | `0d542e0c8804e39aa7f37eb00da5a762149dc682d7829451287e11b938e94594` |

Tarball `pdfjs-dist-6.5.438.tgz`: SHA-256 `7461aefcd27c4ef0dd76f9ca5760f09466eb6b3f934432670c12132e7b3d6faa`.

The worker is same-origin (`GlobalWorkerOptions.workerSrc`). The optional `cmaps/`, `standard_fonts/` and
`wasm/` folders are not shipped: PDFs written by MoretusPDF embed their fonts; a PDF that relies on them falls
back to system fonts, and JPEG 2000 / JBIG2 images are not drawn in thumbnails.

## Updating

1. `npm pack pdfjs-dist@<version>` and extract it.
2. Copy `build/pdf.min.mjs`, `build/pdf.worker.min.mjs` and `LICENSE` here (rename `LICENSE` to `LICENSE.txt`).
3. Update the version and the checksums above (`shasum -a 256`), then run `demo/docs/verify/verify.js`.
