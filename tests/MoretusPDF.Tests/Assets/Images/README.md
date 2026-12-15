# Test images

All `png-*` and `jpeg-*` files were generated for this repository by `generate_images.py` (in this folder) and are released under the same MIT licence as MoretusPDF. They contain synthetic pixels only.

```bash
python -I generate_images.py <output-dir>   # needs Pillow; a tool only, never a test dependency
```

| Files | Made with | Exercises |
|---|---|---|
| `png-{gray,rgb,palette,grayalpha,rgba}-{depth}.png` | the script's own PNG encoder | every legal colour type and bit depth (1, 2, 4, 8, 16), 13 x 11 px, one filter type per row (None, Sub, Up, Average, Paeth in turn) |
| `png-…-adam7.png` | same | the same pixels, Adam7 interlaced |
| `png-gray-16-trns-adam7.png`, `png-rgb-8-trns.png` | same | tRNS colour key (the colour of pixel 0,0) |
| `png-rgb-8-1x1-adam7.png` | same | an interlaced image where only the first pass has pixels |
| `jpeg-rgb-baseline.jpg`, `jpeg-rgb-progressive.jpg` | Pillow 13 (libjpeg), quality 95 | SOF0 and SOF2, YCbCr, 48 x 32 px, six 16 x 16 colour blocks |
| `jpeg-gray.jpg`, `jpeg-gray-progressive.jpg` | same | 1-component JPEG, baseline and progressive |
| `jpeg-cmyk-adobe.jpg` | same | 4-component JPEG with an Adobe APP14 marker and inverted CMYK values |

Pixel values follow a formula shared with the tests (`PngAssets.Value` in `ImagesSupport.cs`):
`((x*1031 + y*7919 + c*104729 + x*y*31) mod 2^32) mod 2^depth`. Palette entry `i` is `(67i, 151i, 13i) mod 256`, and the first half of the palette has alpha `97i mod 256`.
After writing them, the script decodes every PNG back with Pillow (an independent decoder) and checks it against that formula.

`logo-rgba.png` (64 x 32 RGBA) and `palette-2bit.png` (8 x 8, 2-bit palette) were added with the initial commit; they are not produced by this script.
