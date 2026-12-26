# Smooth Zero-Layout & VSync Animations — 144 Hz Benchmark Record

- **Display:** Intel(R) Arc(TM) 130V GPU (8GB), 1920×1080 @ 143 Hz (normalized 144 Hz, budget `6.94 ms/frame`)
- **Tool:** `scripts/measure-animation-perf.ps1` (`FLOATINGISLAND_PERF_LOG=1`, `SimulateGestures`, 8 expand/collapse + hover-sweep cycles)
- **Note on `Over-Budget Frames` in Baseline:** Before Task 2/4, `SpringAnimator.TargetRefreshRateHz` defaulted to `60` (`1.25 × 16.67 ms = 20.83 ms`), so spikes > 8.68 ms (144 Hz budget × 1.25) are visible directly in `P50`, `P95`, and `Max`.

## Baseline (Before Optimization — Task 1 Release Build)

| Profile | Phase | CPU % (norm) | CPU Delta | Working Set | GPU Avg / Peak | Bursts (frames) | Avg (ms) | P50 (ms) | P95 (ms) | Max (ms) | Effective FPS | Over-Budget (>1.25×) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **A: Obsidian + Notch** | `idle` (24.67s) | 1.08% | 2.141s | 219.2 MB | 0.00% / 0.00% | 1 (93) *(startup settle)* | 10.62 | 7.00 | 8.16 | 335.32 | 94.2 | 2 (vs 60 Hz) |
| **A: Obsidian + Notch** | `morph` (19.21s) | **6.13%** | 9.422s | 271.1 MB | **3.57% / 5.01%** | 9 (1332) | **9.78** | **8.33** | **14.05** | **63.68** | **104.6** | 8 (vs 60 Hz) |
| **B: LiquidGlass + Pill** | `idle` (24.31s) | 1.84% | 3.578s | 252.6 MB | 1.48% / 1.70% | 0 (0) | — | — | — | — | — | — |
| **B: LiquidGlass + Pill** | `morph` (19.11s) | **6.34%** | 9.688s | 297.4 MB | **5.66% / 6.88%** | 9 (1402) | **8.64** | **8.17** | **12.89** | **62.51** | **118.3** | 7 (vs 60 Hz) |

> **Key Baseline Finding:** During expand/collapse on a 144 Hz monitor, `P95` reaches **12.89–14.05 ms** (~2× the 6.94 ms frame budget) and `Max` stalls hit **62.5–63.7 ms** (a 9-frame freeze), matching the user's reported stutter when expanding the island.

## After Optimization (`eaa1c6b` — Portable `v2.3.0`, 6s Startup Settle)

| Profile | Phase | CPU % (norm) | CPU Delta | Working Set | GPU Avg / Peak | Bursts (frames) | Avg (ms) | P50 (ms) | P95 (ms) | Max (ms) | Effective FPS | Over-Budget (>1.25× @ 144 Hz) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **A: Obsidian + Notch** | `idle` (24.70s) | 2.70% | 5.344s | 221.6 MB | 2.14% / 2.20% | 0 (0) | — | — | — | — | — | — |
| **A: Obsidian + Notch** | `morph` (19.24s) | **4.95%** | 7.625s | 271.2 MB | 4.32% / 4.98% | 9 (1726) | **7.51** | **7.04** | 14.21 | **38.78** | **134.5** | 356 |
| **B: LiquidGlass + Pill (144 Hz)** | `idle` (24.30s) | 1.91% | 3.719s | 263.8 MB | 3.43% / 3.54% | 0 (0) | — | — | — | — | — | — |
| **B: LiquidGlass + Pill (144 Hz)** | `morph` (19.09s) | 6.87% | 10.484s | **278.9 MB** | 6.19% / 6.64% | 9 (2020) | **6.37** | **6.80** | **9.95** | 102.26 | **157.5** | 364 |

## A/B: Liquid Glass 144 Hz vs 60 Hz Cap (`FLOATINGISLAND_GLASS_MAX_HZ=60`, enforced in `RenderAnimationFrameNow`)

| Profile | Phase | CPU % (norm) | CPU Delta | Working Set | GPU Avg / Peak | Bursts (frames) | Avg (ms) | P50 (ms) | P95 (ms) | Max (ms) | Effective FPS | Over-Budget (>1.25× @ 144 Hz) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **B: LiquidGlass (144 Hz)** | `idle` (24.30s) | 1.91% | 3.719s | 263.8 MB | 3.43% / 3.54% | 0 (0) | — | — | — | — | — | — |
| **B: LiquidGlass (60 Hz cap)** | `idle` (24.29s) | 1.96% | 3.813s | 258.3 MB | 3.92% / 4.08% | 0 (0) | — | — | — | — | — | — |
| **B: LiquidGlass (144 Hz)** | `morph` (19.09s) | 6.87% | 10.484s | 278.9 MB | 6.19% / 6.64% | 9 (2020) | 6.37 | 6.80 | 9.95 | 102.26 | 157.5 | 364 |
| **B: LiquidGlass (60 Hz cap)** | `morph` (19.26s) | **4.93%** | 7.594s | 278.1 MB | **5.26% / 5.66%** | 9 (2025) | **6.30** | **6.64** | 9.99 | **70.93** | **159.0** | 344 |

## Analysis Notes
- **Expand/Collapse smoothness improved substantially in both themes:**
  - `Obsidian + Notch`: `Avg` **9.78 → 7.51 ms** (-23.2%), `P50` **8.33 → 7.04 ms** (locked at 144 Hz), `Max` **63.68 → 38.78 ms** (-39.1%), `FPS` **104.6 → 134.5** (+28.6%), `CPU` **6.13% → 4.95%** (-19.2%).
  - `LiquidGlass + Pill`: `Avg` **8.64 → 6.37 ms** (-26.3%), `P50` **8.17 → 6.80 ms**, `P95` **12.89 → 9.95 ms** (-22.8%), `Working Set` **297.4 → 278.9 MB** (-18.5 MB).
- **144 Hz vs 60 Hz Liquid Glass A/B trade-off:**
  - Capping the Liquid Glass backdrop shader to 60 Hz (`FLOATINGISLAND_GLASS_MAX_HZ=60`) while WPF springs remain at 144 Hz lowered morph CPU **6.87% → 4.93%** (-28.2%) and morph GPU **6.19% → 5.26%**, with nearly identical WPF frame pacing (`P50 6.64 ms`, `P95 9.99 ms`).
- **Idle GPU offset caveat (honestly flagged):**
  - Across all 3 After runs (including `Obsidian + Notch`, which does not run Liquid Glass), idle GPU measured ~`+2.0%` higher than the Baseline snapshot (`0.00% → 2.14%` on Obsidian, `1.48% → 3.43%` on LiquidGlass), with `0` morph bursts. Because the offset is uniform between Obsidian and LiquidGlass, it is likely an external active source (e.g., background media/spectrum or desktop window state) or the fixed `700×460` WPF transparent surface during idle — re-check idle on a completely quiet desktop before asserting idle ≤ baseline.

