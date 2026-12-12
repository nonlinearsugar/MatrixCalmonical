# Third-Party Notices & Attributions

`MatrixCalmonical.scr` bundles and integrates the following open-source software components. All original copyright notices and license terms are preserved below.

---

## 1. Rezmason/matrix (Digital Rain Shader & Simulation Engine)
- **Author:** Jeremy Sachs (`Rezmason`)
- **Repository:** https://github.com/Rezmason/matrix
- **Pinned Upstream Commit:** `5ba90490453ceceb6812d6b1bc658a99a92411d0` (2024-10-31)
- **License:** MIT License
- **MatrixCalmonical Enhancements (MIT-permitted):** Pack-time shader & config additions adding `rainDensity` 2D duty-cycle sparsity, smooth `sin^2` organic `rippleIntensity` wave envelopes with radial distance attenuation, polar/MSDF `fwidth` zero-division guards, deferred script preloading / DOMContentLoaded startup, SwiftShader probe short-circuiting when warnings are suppressed, dynamic `regl` uniform hooks (`__mcUpdateLive`), GPU texture & shader text caching, deterministic FBO clearing & vec2 typed attribute buffers, background asset preloading (`preloadAssets`), live palette updates (`__mcUpdatePaletteFromQuery`), pause/resume controls (`__mcSetPaused`), per-pipeline tick reset, and in-place pipeline hot-swapping (`__mcHotSwap` / `__mcBeginHotSwap`).

```text
MIT License

Copyright (c) 2018 Rezmason

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 2. regl (Functional WebGL Wrapper)
- **Author:** Mikola Lysenko and contributors
- **Repository:** https://github.com/regl-project/regl
- **License:** MIT License

```text
The MIT License (MIT)

Copyright (c) 2016 Mikola Lysenko

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 3. gl-matrix (High-Performance Vector and Matrix Math, v3.4.0)
- **Authors:** Brandon Jones, Colin MacKenzie IV
- **Repository:** https://github.com/toji/gl-matrix
- **License:** MIT License

```text
Copyright (c) 2015-2021, Brandon Jones, Colin MacKenzie IV.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 4. Microsoft.Web.WebView2 SDK
- **Author:** Microsoft Corporation
- **Package:** `Microsoft.Web.WebView2`
- **License:** Microsoft WebView2 SDK License (redistributable `WebView2Loader.dll` and managed bindings; targets the system Microsoft Edge WebView2 Runtime).

---

## 5. NVorbis (Pure Managed Ogg Vorbis Decoder, v0.10.5)
- **Author:** Andrew Ward (`ioctlLR`)
- **Repository:** https://github.com/NVorbis/NVorbis
- **License:** MIT License

```text
The MIT License (MIT)

Copyright (c) 2020 Andrew Ward

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

---

## 6. MatrixCalmonical Bundled 5-Stem Original Synth & Breakbeat Suite (`CC0 1.0 Universal`)
- **Author:** `nonlinearsugar` (`scripts/Generate-Cc0AudioStems.py`)
- **Bundled Files:** `audio/cc0_lobby_breakbeat.ogg`, `audio/cc0_chateau_techno.ogg`, `audio/cc0_architect_orchestral.ogg`, `audio/cc0_animatrix_ambient.ogg`, `audio/cc0_detective_glitch.ogg`
- **License:** Creative Commons CC0 1.0 Universal (Public Domain Dedication) — https://creativecommons.org/publicdomain/zero/1.0/
- **Provenance:** 100% original mathematical DSP synthesis generated deterministically from `scripts/Generate-Cc0AudioStems.py` (contains zero third-party audio samples and zero copyrighted musical compositions). Dedicated to the public domain under CC0 1.0 Universal.
