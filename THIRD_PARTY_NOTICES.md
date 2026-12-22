# Third-Party Notices & Asset Attribution

WARNerd itself is licensed under the **WARNerd Source-Available License** (see [LICENSE](LICENSE)), which is **not** an OSI-approved Open Source license.  
The third-party components bundled in this repository remain governed by their respective upstream licenses listed below.

---

## 1. Open-Source Fonts (`assets/fonts/`)

The following five font families are bundled for offline desktop and web rendering under the **SIL Open Font License 1.1 (OFL-1.1)**. They are included unmodified and retain their original upstream copyright and license texts:

| Font Family | Bundled Files | Upstream Copyright Notice | Full License Text |
|---|---|---|---|
| **IBM Plex Mono** | `assets/fonts/ibm-plex-mono-*.woff2`, `assets/fonts/ttf/IBMPlexMono-{Regular,Bold}.ttf` | Copyright © 2017 IBM Corp. with Reserved Font Name "Plex" | [IBM-Plex-OFL.txt](assets/fonts/licenses/IBM-Plex-OFL.txt) |
| **IBM Plex Sans SC** | `assets/fonts/plex-sc/IBMPlexSansSC-Regular-*.woff2`, `assets/fonts/ttf/IBMPlexSansSC-{Regular,Bold}.ttf` | Copyright © 2017–2018 IBM Corp. with Reserved Font Name "Plex" | [IBM-Plex-OFL.txt](assets/fonts/licenses/IBM-Plex-OFL.txt) |
| **Space Grotesk** | `assets/fonts/space-grotesk-*.woff2`, `assets/fonts/ttf/SpaceGrotesk-{Regular,Bold}.ttf` | Copyright 2020 The Space Grotesk Project Authors (`https://github.com/floriankarsten/space-grotesk`) | [Space-Grotesk-OFL.txt](assets/fonts/licenses/Space-Grotesk-OFL.txt) |
| **Archivo** | `assets/fonts/archivo-*.woff2` | Copyright 2020 The Archivo Project Authors (`https://github.com/Omnibus-Type/Archivo`) | [Archivo-OFL.txt](assets/fonts/licenses/Archivo-OFL.txt) |
| **Share Tech Mono** | `assets/fonts/share-tech-mono-*.woff2`, `assets/fonts/ttf/ShareTechMono-Regular.ttf` | Copyright (c) 2012, Carrois Type Design, Ralph du Carrois with Reserved Font Name "Share" | [Share-Tech-Mono-OFL.txt](assets/fonts/licenses/Share-Tech-Mono-OFL.txt) |

---

## 2. Microsoft Edge WebView2 SDK (`dev/dependencies/WebView2-1.0.2535.41/`)

- **Package**: `Microsoft.Web.WebView2` `1.0.2535.41` (Microsoft Corporation)
- **Bundled Binaries** (verified byte-identical against the official NuGet `1.0.2535.41` package):
  - `Microsoft.Web.WebView2.Core.dll`
  - `Microsoft.Web.WebView2.WinForms.dll`
  - `WebView2Loader-x64.dll`
  - `WebView2Loader-x86.dll`
- **License**: Microsoft BSD-3-Clause-style redistribution license; full text preserved at [dev/dependencies/WebView2-1.0.2535.41/LICENSE.txt](dev/dependencies/WebView2-1.0.2535.41/LICENSE.txt).

---

## 3. Project Original Visual Assets

The following custom visual assets bundled in this repository are original project assets belonging to **WARNerd / FliegerRgt63** and are covered by [LICENSE](LICENSE) (not open-source):

- `assets/splash-logo.png` — WARNerd splash wordmark
- `assets/unit-thumbnails/*.png` (12 tactical silhouette placeholders)

---

## 4. Excluded Game & Third-Party Assets Disclaimer

To respect copyright and repository size limits, the following assets are **excluded** from this Git repository:

- *WARNO* game data snapshots (`cache/`), unit card icons (`unit-icons/`), and game localization files — intellectual property of **Eugen Systems**.
- Custom desktop home wallpapers (`background/`).

WARNerd is an unofficial, fan-made community tool and is not affiliated with, endorsed by, or sponsored by Eugen Systems.
