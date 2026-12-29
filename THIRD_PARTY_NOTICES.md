# Third-Party Notices

## Wireless-Device-Battery-Monitor (BatteryHub)

- **Repository:** https://github.com/krisgfx9/Wireless-Device-Battery-Monitor
- **License:** GNU General Public License v3.0 (GPL-3.0) — see [LICENSE](./LICENSE)
- **Usage in FloatingIsland:** The GUI-free device polling core and hardware battery drivers are isolated under `src/FloatingIsland.BatteryHelper/upstream/` and compiled into the standalone headless helper executable `FloatingIsland.BatteryHelper.exe`.
- Original copyright headers in upstream source files are preserved intact.
- Because `FloatingIsland` incorporates GPL-3.0 licensed components, distributed builds of `FloatingIsland` are licensed under GNU GPL-3.0.

## Bundled Fonts (`src/FloatingIsland.App/Assets/Fonts/`)

Each font family is bundled as static `.ttf` weights in its own isolated subfolder alongside its official license text file, which is also copied to the output directory.

| Family | Folder | Weights | Copyright | License | Upstream Source |
| :--- | :--- | :--- | :--- | :--- | :--- |
| Inter (`4.001`) | `Inter/` | 300, 400, 500, 600, 700 | Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter) | SIL OFL 1.1 (`OFL.txt`) | https://github.com/rsms/inter/releases/tag/v4.1 |
| Nunito (`v32`) | `Nunito/` | 400, 600, 700, 800, 900 | Copyright 2014 The Nunito Project Authors (https://github.com/googlefonts/nunito) | SIL OFL 1.1 (`OFL.txt`) | Google Fonts static TTFs (`fonts.gstatic.com/s/nunito/v32/`) & `google/fonts/ofl/nunito` |
| Big Shoulders Stencil (`v4`) | `BigShouldersStencil/` | 400, 500, 600, 700, 800 | Copyright 2019 The Big Shoulders Project Authors (https://github.com/xotypeco/big_shoulders) | SIL OFL 1.1 (`OFL.txt`) | Google Fonts static TTFs (`fonts.gstatic.com/s/bigshouldersstencil/v4/`) & `google/fonts/ofl/bigshouldersstencil` |
| Source Serif 4 18pt (`v15`) | `SourceSerif4/` | 400, 500, 600, 700, 800 | Copyright 2014 The Source Serif 4 Project Authors (https://github.com/adobe-fonts/source-serif) | SIL OFL 1.1 (`OFL.txt`) | Google Fonts static TTFs (`opsz=18`, `fonts.gstatic.com/s/sourceserif4/v15/`) & `google/fonts/ofl/sourceserif4` |
| Roboto Slab | `RobotoSlab/` | 400, 500, 600, 700, 800 | Copyright 2018 The Roboto Slab Project Authors (https://github.com/googlefonts/robotoslab) | Apache 2.0 (`LICENSE-APACHE.txt`) | https://github.com/googlefonts/robotoslab/tree/main/fonts/ttf |
| JetBrains Mono (`v2.304`) | `JetBrainsMono/` | 300, 400, 500, 600, 700 | Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono) | SIL OFL 1.1 (`OFL.txt`) | https://github.com/JetBrains/JetBrainsMono/releases/tag/v2.304 |
| Barlow Condensed | `BarlowCondensed/` | 400, 500, 600, 700, 800 | Copyright 2017 The Barlow Project Authors (https://github.com/jpt/barlow) | SIL OFL 1.1 (`OFL.txt`) | https://github.com/google/fonts/tree/main/ofl/barlowcondensed |
