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
