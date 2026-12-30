# Hold-to-Hide Island Implementation Plan

**Goal:** Add an on-demand, cursor-scoped hold-to-hide shortcut (default `Z`, configurable in Settings → General) that smoothly fades FloatingIsland (including satellite and LiquidGlass DirectComposition backdrop) to `0%` opacity and makes the entire island immediately click-through while held.

**Spec:** [2026-12-29-hold-to-hide-island-design.md](../specs/2026-12-29-hold-to-hide-island-design.md)

## Steps
1. **Core settings & pure policy (`FloatingIsland.Core`):**
   - Add `HoldToHideKey`, `HoldToHideSettingsClamp`, `HoldToHideEnabled` (default `true`), and `HoldToHideKey` (default `Z`) in `AppSettings.cs` and normalize in `SettingsStore.cs`.
   - Create `HoldToHidePolicy.cs` (`HoldToHideModifierFlags`, `HoldKeyDecision`, `GetVirtualKeyCode`, `ShouldSwallowKeyEvents`, `HasDisallowedModifiers`, `ShouldArmHook`, `EvaluateKeyEvent`).
   - Add `"general.holdtohide"` search entry in `SettingsSearchIndex.cs`.
   - Unit tests in `HoldToHidePolicyTests.cs`.
2. **Platform keyboard hook guard (`FloatingIsland.Platform`):**
   - Create `HoldToHideKeyboardGuard.cs` with testable `IHoldToHideHookBackend` and `Win32HoldToHideHookBackend` (`WH_KEYBOARD_LL`, ignores injected keys, keeps delegate rooted, reconciles stuck hold via `GetAsyncKeyState`).
   - Unit tests in `HoldToHideKeyboardGuardTests.cs`.
3. **Soft peek-hide in `NotchWindow` (`FloatingIsland.App`):**
   - Register `"PeekHideOpacity"` spring channel driving `RootGrid.Opacity` and multiplying `MainOpacity`/`SatOpacity`/`ShadowOpacity` in `BuildLiquidGlassFrameInput()`.
   - Return `HTTRANSPARENT` immediately in `WM_NCHITTEST` when `_isPeekHidden`.
   - Arm/disarm hook in `OnPointerTick`, reconcile physical key state while hidden, transition asynchronously via `Dispatcher.BeginInvoke(DispatcherPriority.Send, ...)`.
   - Reset cleanly on `Hidden` state, `RefreshSettings()`, and `OnClosed()`.
4. **Settings UI (`SettingsViewModel.cs` & `SettingsWindow.xaml`):**
   - Add toggle + key dropdown in General section right after `HideOnExclusiveFullscreen`.
   - Verify load/save round-trip in unit tests.
5. **Verification & Release Build:**
   - Run `dotnet test` in Release mode.
   - Run `scripts\build-release.ps1 -Version 2.4.1` per `AGENTS.md`.
