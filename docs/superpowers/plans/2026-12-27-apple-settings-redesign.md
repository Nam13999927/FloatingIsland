# Apple macOS Tahoe 26 Settings Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rebuild `SettingsWindow` to match Apple's macOS Tahoe 26 System Settings architecture — unified titlebar, floating inset sidebar with muted squircle badges and instant Vietnamese search, 3×3 symmetrical categories, 5 drill-down sub-pages, toggleable State Restoration, and macOS typography/concentric corners — while preserving 100% of existing settings, bindings, save semantics, and deep-links.

**Architecture:** Extract all pure navigation, legacy migration, State Restoration, and Vietnamese diacritic-insensitive search logic into `FloatingIsland.Core/UI/` so `FloatingIsland.Tests` exercises it directly. Keep `SettingsViewModel` as the single navigation/search coordinator with backward-compatible deep-link mapping for `App.xaml.cs`, then refactor `SettingsWindow.xaml(.cs)` into a static 2-layer Unified Titlebar shell hosting a centered `MaxWidth="620"` inset grouped form column.

**Tech Stack:** WPF `.NET 8` (`net8.0-windows10.0.19041.0`, `x64`), CommunityToolkit.Mvvm `8.3.2`, xUnit (`FloatingIsland.Tests`), Inno Setup 6 (`scripts/build-release.ps1`).

**Spec:** [2026-12-27-apple-settings-redesign-design.md](file:///g:/FloatingIsland/docs/superpowers/specs/2026-12-27-apple-settings-redesign-design.md)

## Global Constraints

- **0% GPU / No glass-on-glass:** `SettingsWindow` uses static `DynamicResource` brushes (`SettingsBgBrush`, `SettingsSidebarBrush`, `SettingsCardBrush`, `HairlineBrush`); no live D3D/DirectComposition backdrop capture.
- **Window geometry:** Default `Width="880"`, `Height="640"`, `MinWidth="820"`, `MinHeight="540"`; content column `MaxWidth="620"`, `Margin="24,8,24,24"`.
- **Unified Titlebar & `WindowChrome`:** Two full-height columns (`244px` floating sidebar + `*` content column with integrated `40px` caption band). Every interactive element overlapping the top `40px` (`SearchTextBox`, search Clear `×`, `‹ Quay lại`, `BtnMinimize`, `BtnMaximize`, `BtnClose`) MUST set `WindowChrome.IsHitTestVisibleInChrome="True"`; empty header space remains draggable.
- **Typography (scoped to `SettingsWindow` only; never alter `NotchWindow` `15/12/11`):** Page title `18px Bold`; group header `12px SemiBold` **Sentence case** (no ALL-CAPS); row label & sidebar item `13px Regular` (active sidebar row `13px SemiBold`); caption / footnote / breadcrumb `11px Regular`.
- **Concentric Corners:** Floating sidebar `CornerRadius="16"`, `Padding="8"`; search bar & footer exit button pill `CornerRadius="16"` (`Height="32"`); active sidebar row `CornerRadius="8"` (`16 − 8`); content cards `CornerRadius="12"`; squircle badges `22×22`, `CornerRadius="6"`, glyph `13×13` `#FFFFFFFF`.
- **Accessibility & Themes:** Windows High Contrast disables hardcoded squircle gradients and top-left specular rim brush; all controls keep Vietnamese `AutomationProperties.Name` and keyboard focus styles; zero unstyled `<Slider>`, `<ComboBox>`, or `<CheckBox>`.
- **Zero lost behavior:** Preserve all ~47 existing settings, bindings, commands, event handlers (`TelegramTokenBox_PasswordChanged`, `ClearTokenBoxRequested`, `HotkeyBox_PreviewKeyDown`, `BatteryRuleIcon_Loaded`, `ImportCustomBatteryDriver_Click`), exact save semantics (live `Auto` vs. manual `Save`), and `App.xaml.cs` deep-links (`SettingsSection.About`, `SettingsSection.Battery`).
- **Localization:** Plain Vietnamese for all labels, placeholders, headers, captions, and tooltips; keep English proper names (`FloatingIsland`, `LocalSend`, `Clipboard`, `AI Agents`, `Telegram`, `Obsidian`, `Midnight Glass`, `Adaptive Tint`, `Liquid Glass`, `Crystal`, `Smoky`, `Notch`, `Pill`).
- **Test boundary:** `FloatingIsland.Tests` references `FloatingIsland.Core` and `FloatingIsland.Platform` (not `FloatingIsland.App` runtime UI).
- **Packaging (`AGENTS.md`):** Build ready-to-install `Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt` via `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>` without killing any running `FloatingIsland.exe`.

## Review Focus

1. **Legacy `settings.json` migration:** Existing config files lack `rememberLastSettingsSection` / `lastSettingsSection` or may contain old names (`"DynamicIsland"`, `"SystemFlyouts"`, `"Telegram"`, `"About"`, invalid strings) → must default `RememberLastSettingsSection = true` and migrate cleanly without throwing or showing a blank pane (pinned by Task 1 tests).
2. **Vietnamese diacritic-insensitive search & secret safety:** Searching with or without diacritics, `đ`/`Đ`, multi-token queries, extra spaces, or special characters must match accurately and rank title-prefix matches first, with zero `TelegramBotToken` / secret exposure (pinned by Task 2 tests).
3. **Deep-link vs. State Restoration precedence:** Opening via `SettingsSection.About` or `SettingsSection.Battery` always lands on `(General, AboutUpdate)` or `(Battery, None)` and must NOT overwrite `LastSettingsSection`; toggling `RememberLastSettingsSection` off keeps the user on their current page and opens `General` next launch (pinned by Task 1 tests + Task 3 verification).
4. **Unified Titlebar hit-testing (`WindowChrome`):** Interactive controls inside the top `40px` band (`SearchTextBox`, Clear `×`, `‹ <ParentTitle>`, window caption buttons) must accept clicks/focus instead of triggering window drag (`HTCAPTION`), while empty space stays draggable (pinned by Task 4 checklist & review).
5. **`Esc` precedence during active input:** Pressing `Esc` while a `ComboBox` dropdown is open or focus is inside `HotkeyBox` must NOT clear `SearchQuery` or pop back from a sub-page; otherwise priority is (1) clear non-empty `SearchQuery`, (2) `NavigateBackCommand` from sub-page, (3) do nothing (never close window) (pinned by Task 4 logic & manual check).

---

## File Structure

- **Modify:** `src/FloatingIsland.Core/Config/AppSettings.cs` — add `RememberLastSettingsSection` (`bool`, default `true`) and `LastSettingsSection` (`string?`).
- **Create:** `src/FloatingIsland.Core/UI/SettingsNavigation.cs` — `SettingsSectionId`, `SettingsSubPageId`, `SettingsDestination`, `SettingsNavigationRouter`.
- **Create:** `src/FloatingIsland.Core/UI/SettingsSearchIndex.cs` — `SettingsSearchEntry`, `SettingsSearchIndex` (~48 indexed settings, diacritic folding, ranked token search).
- **Test:** `src/FloatingIsland.Tests/UI/SettingsNavigationTests.cs` — unit tests for router, legacy mapping, State Restoration, deep-link precedence, display titles.
- **Test:** `src/FloatingIsland.Tests/UI/SettingsSearchIndexTests.cs` — unit tests for index integrity, Vietnamese folding (`đ/Đ`), multi-token, ranking, relocated settings.
- **Modify:** `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs` — default & round-trip assertions for `RememberLastSettingsSection` and `LastSettingsSection`.
- **Modify:** `src/FloatingIsland.App/Theme/LucideIcons.xaml` — add `IconChevronLeft`.
- **Modify:** `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs` — navigation/sub-page state, search state & commands, State Restoration persistence, dynamic window/header titles, drill-down summaries, backward-compatible `ApplyDeepLink(SettingsSection)`.
- **Modify:** `src/FloatingIsland.App/App.xaml.cs` — route `OpenSettingsAt(targetSection)` through `ApplyDeepLink` when non-null.
- **Modify:** `src/FloatingIsland.App/Views/SettingsWindow.xaml` — complete Tahoe 26 Unified Titlebar, floating sidebar with squircle badges, search overlay, scoped macOS typography/styles, 9 root pages, 5 drill-down sub-pages, `DarkSliderStyle`/`DarkComboBoxStyle` cleanup in `Battery`.
- **Modify:** `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs` — `Ctrl+F` and guarded `Esc` handling, `NavigationChanged` → `ContentScrollViewer.ScrollToTop()`, preserve `WndProc`, `TelegramTokenBox`, `HotkeyBox_PreviewKeyDown`, `BatteryRuleIcon_Loaded`, `ImportCustomBatteryDriver_Click`.

---

### Task 1: Core State Restoration Settings & Navigation Router

**Files:**
- Modify: `src/FloatingIsland.Core/Config/AppSettings.cs:155-167`
- Create: `src/FloatingIsland.Core/UI/SettingsNavigation.cs`
- Test: `src/FloatingIsland.Tests/UI/SettingsNavigationTests.cs`
- Test: `src/FloatingIsland.Tests/Config/SettingsStoreTests.cs:18-60`

**Interfaces:**
- Consumes: `FloatingIsland.Core.Config.AppSettings`, `SettingsStore`.
- Produces:
  - `AppSettings.RememberLastSettingsSection` (`bool`, default `true`)
  - `AppSettings.LastSettingsSection` (`string?`, default `null`)
  - `public enum SettingsSectionId { General, Appearance, MediaClock, IndicatorsPrivacy, Battery, Capture, Clipboard, LocalSend, AiAgents }`
  - `public enum SettingsSubPageId { None, AboutUpdate, LyricsOffsets, BatteryAdvanced, LocalSendDevices, TelegramBot }`
  - `public readonly record struct SettingsDestination(SettingsSectionId Section, SettingsSubPageId SubPage)`
  - `public static class SettingsNavigationRouter`:
    - `bool TryParseSectionId(string? raw, out SettingsSectionId section)`
    - `SettingsDestination ResolveDeepLink(string? legacyOrNewName)`
    - `SettingsDestination ResolveInitialDestination(bool rememberLast, string? lastSectionRaw, string? deepLinkName)`
    - `SettingsSectionId GetParentSection(SettingsSubPageId subPage)`
    - `string GetSectionTitle(SettingsSectionId section)`
    - `string GetDisplayTitle(SettingsSectionId section, SettingsSubPageId subPage)`
    - `string GetWindowTitle(SettingsSectionId section, SettingsSubPageId subPage)`

- [ ] **Step 1: Write failing tests in `SettingsStoreTests.cs` and `SettingsNavigationTests.cs`**

Add to `SettingsStoreTests.Load_WhenFileDoesNotExist_ReturnsSpecDefaults()`:
```csharp
Assert.True(settings.RememberLastSettingsSection);
Assert.Null(settings.LastSettingsSection);
```
Add a new test `Load_WhenLegacyJsonOmitsStateRestorationFields_DefaultsRememberTrue()` writing `{}` to `_settingsPath` and asserting `RememberLastSettingsSection == true` and `LastSettingsSection == null`.
Round-trip `RememberLastSettingsSection = false` and `LastSettingsSection = "Capture"` in `SaveAndLoad_RoundTripsAllProperties()`.

Create `src/FloatingIsland.Tests/UI/SettingsNavigationTests.cs` with tests:
```csharp
[Theory]
[InlineData("DynamicIsland", SettingsSectionId.Appearance)]
[InlineData("SystemFlyouts", SettingsSectionId.IndicatorsPrivacy)]
[InlineData("Telegram", SettingsSectionId.AiAgents)]
[InlineData("About", SettingsSectionId.General)]
[InlineData("battery", SettingsSectionId.Battery)]
[InlineData("MediaClock", SettingsSectionId.MediaClock)]
public void TryParseSectionId_HandlesCurrentAndLegacyNames(string raw, SettingsSectionId expected)
{
    Assert.True(SettingsNavigationRouter.TryParseSectionId(raw, out var actual));
    Assert.Equal(expected, actual);
}

[Theory]
[InlineData(null)]
[InlineData("")]
[InlineData("   ")]
[InlineData("UnknownSection")]
public void TryParseSectionId_RejectsInvalidValues(string? raw)
{
    Assert.False(SettingsNavigationRouter.TryParseSectionId(raw, out _));
}

[Fact]
public void ResolveInitialDestination_DeepLinkOverridesRememberedSection()
{
    var about = SettingsNavigationRouter.ResolveInitialDestination(true, "Capture", "About");
    Assert.Equal(new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.AboutUpdate), about);

    var battery = SettingsNavigationRouter.ResolveInitialDestination(false, "Clipboard", "Battery");
    Assert.Equal(new SettingsDestination(SettingsSectionId.Battery, SettingsSubPageId.None), battery);

    var telegram = SettingsNavigationRouter.ResolveInitialDestination(true, "General", "Telegram");
    Assert.Equal(new SettingsDestination(SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot), telegram);
}

[Fact]
public void ResolveInitialDestination_RestoresOnlyWhenEnabledAndValid()
{
    Assert.Equal(
        new SettingsDestination(SettingsSectionId.LocalSend, SettingsSubPageId.None),
        SettingsNavigationRouter.ResolveInitialDestination(true, "LocalSend", null));
    Assert.Equal(
        new SettingsDestination(SettingsSectionId.Appearance, SettingsSubPageId.None),
        SettingsNavigationRouter.ResolveInitialDestination(true, "DynamicIsland", null));
    Assert.Equal(
        new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None),
        SettingsNavigationRouter.ResolveInitialDestination(false, "LocalSend", null));
    Assert.Equal(
        new SettingsDestination(SettingsSectionId.General, SettingsSubPageId.None),
        SettingsNavigationRouter.ResolveInitialDestination(true, "CorruptValue", null));
}

[Theory]
[InlineData(SettingsSubPageId.AboutUpdate, SettingsSectionId.General)]
[InlineData(SettingsSubPageId.LyricsOffsets, SettingsSectionId.MediaClock)]
[InlineData(SettingsSubPageId.BatteryAdvanced, SettingsSectionId.Battery)]
[InlineData(SettingsSubPageId.LocalSendDevices, SettingsSectionId.LocalSend)]
[InlineData(SettingsSubPageId.TelegramBot, SettingsSectionId.AiAgents)]
public void GetParentSection_ReturnsExpectedParent(SettingsSubPageId subPage, SettingsSectionId expected)
{
    Assert.Equal(expected, SettingsNavigationRouter.GetParentSection(subPage));
}

[Fact]
public void GetWindowTitle_ReflectsRootOrSubPage()
{
    Assert.Equal("Cài đặt FloatingIsland — Giao diện & Đảo",
        SettingsNavigationRouter.GetWindowTitle(SettingsSectionId.Appearance, SettingsSubPageId.None));
    Assert.Equal("Cài đặt FloatingIsland — Giới thiệu & Cập nhật",
        SettingsNavigationRouter.GetWindowTitle(SettingsSectionId.General, SettingsSubPageId.AboutUpdate));
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsNavigationTests|FullyQualifiedName~SettingsStoreTests" -v minimal`
Expected: FAIL (missing `RememberLastSettingsSection`, `LastSettingsSection`, and `SettingsNavigationRouter`).

- [ ] **Step 3: Implement `AppSettings` properties and `src/FloatingIsland.Core/UI/SettingsNavigation.cs`**

- Add `public bool RememberLastSettingsSection { get; set; } = true;` and `public string? LastSettingsSection { get; set; }` to `AppSettings.cs`.
- Implement `SettingsNavigation.cs` in namespace `FloatingIsland.Core.UI` with exact Vietnamese section/sub-page titles from spec §5.2 & §5.4:
  - Root titles: `General` = `"Cài đặt chung"`, `Appearance` = `"Giao diện & Đảo"`, `MediaClock` = `"Nhạc & Đồng hồ"`, `IndicatorsPrivacy` = `"Chỉ báo & Riêng tư"`, `Battery` = `"Pin thiết bị"`, `Capture` = `"Quay & Chụp"`, `Clipboard` = `"Clipboard"`, `LocalSend` = `"LocalSend (LAN)"`, `AiAgents` = `"AI Agents"`.
  - Sub-page titles: `AboutUpdate` = `"Giới thiệu & Cập nhật"`, `LyricsOffsets` = `"Tinh chỉnh độ lệch lời bài hát"`, `BatteryAdvanced` = `"Thiết bị tùy chỉnh & Chẩn đoán"`, `LocalSendDevices` = `"Thiết bị của tôi & Thiết bị tin cậy"`, `TelegramBot` = `"Telegram Bot (1 chiều)"`.
  - Legacy deep-link mapping: `"About"` → `(General, AboutUpdate)`, `"Telegram"` → `(AiAgents, TelegramBot)`, `"DynamicIsland"` → `(Appearance, None)`, `"SystemFlyouts"` → `(IndicatorsPrivacy, None)`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsNavigationTests|FullyQualifiedName~SettingsStoreTests" -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/Config/AppSettings.cs src/FloatingIsland.Core/UI/SettingsNavigation.cs src/FloatingIsland.Tests/UI/SettingsNavigationTests.cs src/FloatingIsland.Tests/Config/SettingsStoreTests.cs
git commit -m "feat(settings): add navigation router, legacy mapping, and state restoration settings"
```

---

### Task 2: Core Vietnamese Diacritic-Insensitive Settings Search Index

**Files:**
- Create: `src/FloatingIsland.Core/UI/SettingsSearchIndex.cs`
- Test: `src/FloatingIsland.Tests/UI/SettingsSearchIndexTests.cs`

**Interfaces:**
- Consumes: `SettingsSectionId`, `SettingsSubPageId`, `SettingsNavigationRouter` from Task 1.
- Produces:
  - `public sealed record SettingsSearchEntry(string Id, SettingsSectionId Section, SettingsSubPageId SubPage, string Title, string Breadcrumb, string Keywords)`
  - `public static class SettingsSearchIndex`:
    - `IReadOnlyList<SettingsSearchEntry> AllEntries { get; }`
    - `string NormalizeVietnamese(string input)`
    - `IReadOnlyList<SettingsSearchEntry> Search(string? query)`

- [ ] **Step 1: Write failing tests in `src/FloatingIsland.Tests/UI/SettingsSearchIndexTests.cs`**

Cover:
```csharp
[Theory]
[InlineData("phim tat", SettingsSectionId.Capture, SettingsSubPageId.None)]
[InlineData("kinh long", SettingsSectionId.Appearance, SettingsSubPageId.None)]
[InlineData("telegram", SettingsSectionId.AiAgents, SettingsSubPageId.TelegramBot)]
[InlineData("loi bai hat", SettingsSectionId.MediaClock, SettingsSubPageId.None)]
[InlineData("do lech", SettingsSectionId.MediaClock, SettingsSubPageId.LyricsOffsets)]
[InlineData("da sao chep", SettingsSectionId.Clipboard, SettingsSubPageId.None)]
[InlineData("nho muc", SettingsSectionId.General, SettingsSubPageId.None)]
[InlineData("driver json", SettingsSectionId.Battery, SettingsSubPageId.BatteryAdvanced)]
[InlineData("thiet bi tin cay", SettingsSectionId.LocalSend, SettingsSubPageId.LocalSendDevices)]
[InlineData("cap nhat", SettingsSectionId.General, SettingsSubPageId.AboutUpdate)]
public void Search_MatchesVietnameseWithoutDiacriticsAndRelocatedItems(
    string query, SettingsSectionId expectedSection, SettingsSubPageId expectedSubPage)
{
    var results = SettingsSearchIndex.Search(query);
    Assert.Contains(results, r => r.Section == expectedSection && r.SubPage == expectedSubPage);
}

[Fact]
public void NormalizeVietnamese_FoldsDiacriticsAndDStroke()
{
    Assert.Equal("do lech loi bai hat", SettingsSearchIndex.NormalizeVietnamese("  Độ lệch   lời bài hát "));
    Assert.Equal("dong ho 24 gio", SettingsSearchIndex.NormalizeVietnamese("Đồng hồ 24 giờ"));
}

[Fact]
public void Search_EmptyOrWhitespace_ReturnsEmpty()
{
    Assert.Empty(SettingsSearchIndex.Search(null));
    Assert.Empty(SettingsSearchIndex.Search("   "));
}

[Fact]
public void Search_RanksTitlePrefixAboveKeywordMatch()
{
    var results = SettingsSearchIndex.Search("clipboard");
    Assert.NotEmpty(results);
    Assert.StartsWith("Clipboard", results[0].Title, StringComparison.OrdinalIgnoreCase);
}

[Fact]
public void AllEntries_HaveUniqueIdsValidParentsAndCoverEveryRootAndSubPage()
{
    var ids = SettingsSearchIndex.AllEntries.Select(e => e.Id).ToList();
    Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    foreach (SettingsSectionId sec in Enum.GetValues<SettingsSectionId>())
        Assert.Contains(SettingsSearchIndex.AllEntries, e => e.Section == sec);
    foreach (SettingsSubPageId sub in Enum.GetValues<SettingsSubPageId>())
    {
        if (sub == SettingsSubPageId.None) continue;
        var parent = SettingsNavigationRouter.GetParentSection(sub);
        Assert.Contains(SettingsSearchIndex.AllEntries, e => e.SubPage == sub && e.Section == parent);
    }
    Assert.All(SettingsSearchIndex.AllEntries, e =>
    {
        Assert.DoesNotContain("bot_token", e.Keywords, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(e.Title));
        Assert.False(string.IsNullOrWhiteSpace(e.Breadcrumb));
    });
}
```

- [ ] **Step 2: Run tests to verify failure**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsSearchIndexTests" -v minimal`
Expected: FAIL (`SettingsSearchIndex` does not exist).

- [ ] **Step 3: Implement `src/FloatingIsland.Core/UI/SettingsSearchIndex.cs`**

- Index all 9 root categories, all 5 sub-pages, and every individual setting row listed in spec §5.4 (~48 entries) with concise Vietnamese `Title`, `Breadcrumb` (`"<Section>"` or `"<Section> › <SubPage>"`), and bilingual Vietnamese+English `Keywords` (including `startup`, `game mode`, `fullscreen`, `lyrics`, `hotkey`, `mic`, `camera`, `battery`, `pipe`, `update`, `lan`, `trust`, `claude`, `codex`, `antigravity`). Never include any live secret values.
- Implement `NormalizeVietnamese` using `NormalizationForm.FormD`, stripping `UnicodeCategory.NonSpacingMark`, mapping `'đ'`/`'Đ'` to `'d'`, lowercasing with `CultureInfo.InvariantCulture`, and collapsing whitespace.
- Implement `Search(string? query)`: split normalized query by space; keep entries where every token appears in normalized `Title + " " + Breadcrumb + " " + Keywords`; rank: `Title` starts with query (`0`) < `Title` contains query (`1`) < `Breadcrumb` contains query (`2`) < keyword match (`3`), then stable alphabetical `Title`.

- [ ] **Step 4: Run tests to verify pass**

Run: `dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj --filter "FullyQualifiedName~SettingsSearchIndexTests" -v minimal`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/FloatingIsland.Core/UI/SettingsSearchIndex.cs src/FloatingIsland.Tests/UI/SettingsSearchIndexTests.cs
git commit -m "feat(settings): add Vietnamese diacritic-insensitive search index"
```

---

### Task 3: ViewModel Navigation, State Restoration, Search & App Deep-Link Wiring

**Files:**
- Modify: `src/FloatingIsland.App/Theme/LucideIcons.xaml`
- Modify: `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`
- Modify: `src/FloatingIsland.App/App.xaml.cs:467-510`

**Interfaces:**
- Consumes: `SettingsSectionId`, `SettingsSubPageId`, `SettingsNavigationRouter`, `SettingsSearchIndex`, `SettingsSearchEntry`, `AppSettings.RememberLastSettingsSection`, `AppSettings.LastSettingsSection`.
- Produces on `SettingsViewModel`:
  - `SettingsSectionId ActiveSection { get; set; }` (replaces enum type while keeping legacy `SettingsSection` enum intact for `App.xaml.cs`)
  - `SettingsSubPageId ActiveSubPage { get; set; }`
  - `bool IsAtRootPage { get; }` / `bool IsInSubPage { get; }`
  - `string WindowTitle { get; }` / `string ActivePageTitle { get; }` / `string ActiveParentTitle { get; }`
  - `string SearchQuery { get; set; }`
  - `ObservableCollection<SettingsSearchEntry> SearchResults { get; }`
  - `bool HasSearchQuery { get; }` / `bool HasNoSearchResults { get; }`
  - `bool RememberLastSettingsSection { get; set; }` (live auto-save; toggling off does NOT jump pages)
  - `string LocalSendDevicesSummaryText { get; }` (e.g., `"2 thiết bị"` or `"Chưa có"`)
  - `string TelegramStatusSummaryText { get; }` (`"Đang bật"` or `"Tắt"`)
  - `string CustomDriversSummaryText { get; }` (e.g., `"2 driver"` or `string.Empty` when `0`)
  - `event Action? NavigationChanged;`
  - `void ApplyDeepLink(SettingsSection legacySection)` (routes via `SettingsNavigationRouter.ResolveDeepLink(legacySection.ToString())` and does **NOT** overwrite `LastSettingsSection`)
  - `[RelayCommand] void SelectSection(SettingsSectionId section)` (clears sub-page, persists `LastSettingsSection` if `RememberLastSettingsSection == true`, raises `NavigationChanged`)
  - `[RelayCommand] void OpenSubPage(SettingsSubPageId subPage)` (sets parent `ActiveSection` + `ActiveSubPage`, raises `NavigationChanged`)
  - `[RelayCommand] void NavigateBack()` (sets `ActiveSubPage = SettingsSubPageId.None`, raises `NavigationChanged`)
  - `[RelayCommand] void SelectSearchResult(SettingsSearchEntry? entry)` (navigates to `(entry.Section, entry.SubPage)`, persists `LastSettingsSection` if enabled, clears `SearchQuery`, raises `NavigationChanged`)
  - `[RelayCommand] void ClearSearch()` (clears `SearchQuery`)

- [ ] **Step 1: Add `IconChevronLeft` to `src/FloatingIsland.App/Theme/LucideIcons.xaml`**

Add right next to `IconChevronRight`:
```xml
<StreamGeometry x:Key="IconChevronLeft">M15 18l-6-6l6-6</StreamGeometry>
```

- [ ] **Step 2: Update `src/FloatingIsland.App/ViewModels/SettingsViewModel.cs`**

- Import `FloatingIsland.Core.UI`.
- Replace `[ObservableProperty] private SettingsSection _activeSection = SettingsSection.DynamicIsland;` with `SettingsSectionId _activeSection = SettingsSectionId.General;` and `[ObservableProperty] private SettingsSubPageId _activeSubPage = SettingsSubPageId.None;`.
- In constructor (before `_isLoading = false`), load `_rememberLastSettingsSection = _settings.RememberLastSettingsSection;` and apply `var initial = SettingsNavigationRouter.ResolveInitialDestination(_settings.RememberLastSettingsSection, _settings.LastSettingsSection, null);` to set `_activeSection` and `_activeSubPage`.
- Raise dependent notifications (`IsAtRootPage`, `IsInSubPage`, `WindowTitle`, `ActivePageTitle`, `ActiveParentTitle`) and `NavigationChanged?.Invoke()` whenever `ActiveSection` or `ActiveSubPage` changes.
- In `OnRememberLastSettingsSectionChanged(bool value)`: if `!_isLoading`, set `_settings.RememberLastSettingsSection = value;` and call `_settingsStore.Save(_settings);` (keep current page visible).
- In `OnSearchQueryChanged(string value)`: rebuild `SearchResults` from `SettingsSearchIndex.Search(value)` and notify `HasSearchQuery`, `HasNoSearchResults`.
- Wire `LocalSendDevicesSummaryText` on `MyDevices`/`TrustedDevices` updates, `TelegramStatusSummaryText` on `OnTelegramEnabledChanged` (and initial load), and `CustomDriversSummaryText` on `CustomBatteryDrivers` changes.
- Implement `ApplyDeepLink(SettingsSection legacySection)`, `SelectSection`, `OpenSubPage`, `NavigateBack`, `SelectSearchResult`, `ClearSearch`.
- Keep `SaveAndApplyAsync()` preserving `_settings.RememberLastSettingsSection` and never clearing `_settings.LastSettingsSection`.

- [ ] **Step 3: Update `OpenSettingsAt` in `src/FloatingIsland.App/App.xaml.cs`**

In both the existing-window path and new-window path inside `OpenSettingsAt(SettingsSection? targetSection)`:
replace `settingsVm.ActiveSection = targetSection.Value;` with `settingsVm.ApplyDeepLink(targetSection.Value);`.

- [ ] **Step 4: Build solution and run all tests**

Run: `dotnet build FloatingIsland.sln -c Debug --no-restore; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -v minimal`
Expected: `SettingsViewModel` / `App.xaml.cs` compile cleanly (only XAML references in `SettingsWindow.xaml` will be updated in Task 4/5 — if XAML fails to compile strictly due to `SettingsSection.` references in `SettingsWindow.xaml`, verify `FloatingIsland.Core` + `SettingsViewModel` types match before proceeding directly to Task 4).

- [ ] **Step 5: Stage Task 3 files** (defer commit until Task 4 updates `SettingsWindow.xaml` references so every commit compiles cleanly; or update commit after Task 4).

---

### Task 4: macOS Tahoe 26 Unified Titlebar Shell, Floating Sidebar, Styles & Keyboard/Scroll UX

**Files:**
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml:1-478`
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`

**Interfaces:**
- Consumes: Task 3 `SettingsViewModel` properties/commands (`WindowTitle`, `ActiveSection`, `ActiveSubPage`, `IsInSubPage`, `ActiveParentTitle`, `SearchQuery`, `SearchResults`, `HasSearchQuery`, `HasNoSearchResults`, `HasUpdateBadge`, `SelectSectionCommand`, `SelectSearchResultCommand`, `ClearSearchCommand`, `NavigateBackCommand`, `ExitApplicationCommand`, `NavigationChanged`) and `IconChevronLeft` / `IconSearch`.
- Produces: Complete Unified Titlebar shell, floating inset sidebar, reusable `SettingsWindow.Resources` styles (`SettingsPageTitleStyle`, `SettingsGroupHeaderStyle`, `SettingsGroupFootnoteStyle`, `SettingsRowLabelStyle`, `SettingsRowCaptionStyle`, `SettingsInsetCardStyle`, `SettingsDrillDownRowStyle`, `SidebarNavButtonStyle`, `SidebarSquircleBadgeStyle`), and named elements `ContentScrollViewer`, `SearchTextBox`.

- [ ] **Step 1: Add scoped `Window.Resources` styles in `SettingsWindow.xaml`**

Define styles scoped exclusively to `SettingsWindow` (do **not** modify `Styles.xaml` global `15/12/11` tokens used by `NotchWindow`):
- `SettingsPageTitleStyle`: `FontSize="18"`, `FontWeight="Bold"`, `Foreground="{DynamicResource TextPrimaryBrush}"`.
- `SettingsGroupHeaderStyle`: `FontSize="12"`, `FontWeight="SemiBold"`, `Foreground="{DynamicResource TextSecondaryBrush}"`, `Margin="12,0,0,6"` (Sentence case text in XAML).
- `SettingsGroupFootnoteStyle`: `FontSize="11"`, `Foreground="{DynamicResource TextMutedBrush}"`, `TextWrapping="Wrap"`, `Margin="12,6,12,0"`.
- `SettingsRowLabelStyle`: `FontSize="13"`, `FontWeight="Regular"`, `Foreground="{DynamicResource TextPrimaryBrush}"`.
- `SettingsRowCaptionStyle`: `FontSize="11"`, `Foreground="{DynamicResource TextSecondaryBrush}"`, `TextWrapping="Wrap"`, `Margin="0,2,0,0"`.
- `SettingsInsetCardStyle`: `Background="{DynamicResource SettingsCardBrush}"`, `CornerRadius="12"`, `BorderBrush="{DynamicResource HairlineBrush}"`, `BorderThickness="1"`, `Padding="16,4"`.
- `SettingsDrillDownRowStyle`: full-row `Button` (`MinHeight="40"`, hover `CardHoverBgBrush`, `CornerRadius="8"`, `Padding="4,8"`, `HorizontalContentAlignment="Stretch"`, `FocusVisualStyle="{StaticResource RoundedFocusVisualStyle}"`).
- `SidebarNavButtonStyle`: `CornerRadius="8"` (concentric: `16 − 8`), `MinHeight="34"`, `Margin="0,1"`, hover `CardHoverBgBrush`, active `CardSelectedBgBrush` + `SelectionFgBrush` + `FontWeight="SemiBold"`, inactive `13px Regular` `TextPrimaryBrush`.
- `SidebarSpecularBorderBrush`: `LinearGradientBrush` (`#22FFFFFF` → `#0DFFFFFF` → `#08FFFFFF`); High Contrast trigger (`SystemParameters.HighContrast == true`) overrides sidebar rim to `{DynamicResource HairlineBrush}` and disables colored squircle badge gradients.

- [ ] **Step 2: Replace window shell & left sidebar in `SettingsWindow.xaml`**

- Update `<Window>` to `Width="880" Height="640" MinWidth="820" MinHeight="540" Title="{Binding WindowTitle}"`.
- Remove the old top full-width `RowDefinition Height="40"` titlebar + bottom hairline border.
- Change `WindowRootGrid` to **2 full-height columns**: `ColumnDefinition Width="244"` + `ColumnDefinition Width="*"`.
- **Column 0 (Floating Sidebar):** `<Border Margin="8" CornerRadius="16" Padding="8" Background="{DynamicResource SettingsSidebarBrush}">` with 3 rows:
  1. Pill Search Bar (`Height="32"`, `CornerRadius="16"`, `Margin="0,0,0,8"`, `Background="{DynamicResource InputBgBrush}"`, `WindowChrome.IsHitTestVisibleInChrome="True"`), `IconSearch` `14×14`, `<TextBox x:Name="SearchTextBox" Text="{Binding SearchQuery, UpdateSourceTrigger=PropertyChanged}" WindowChrome.IsHitTestVisibleInChrome="True" AutomationProperties.Name="Tìm cài đặt" />` with placeholder `"Tìm cài đặt…"`, and clear `×` button (`ClearSearchCommand`, `WindowChrome.IsHitTestVisibleInChrome="True"`).
  2. `ScrollViewer` (`VerticalScrollBarVisibility="Auto"`):
     - Default nav list (`Visibility` visible when `HasSearchQuery == false`): **3 clusters × 3 items** separated by `Separator` (`HairlineBrush`, `Margin="8,6"`), each with its exact `22×22` `CornerRadius="6"` muted gradient squircle badge from spec §5.2 (`General` `#636978→#484D59` + update dot `#4F7CFF`, `Appearance` `#5470F2→#3D55C4`, `MediaClock` `#DF4F6E→#B53653`, `IndicatorsPrivacy` `#3A8BF0→#2568C2`, `Battery` `#30B35A→#218842` with white `BatteryStatusGlyph`, `Capture` `#E2822E→#BA611A`, `Clipboard` `#28A5A5→#1B7D80`, `LocalSend` `#3E7EF5→#295EC7`, `AiAgents` `#8A5CF0→#6A3FD1`).
     - Search results list (`Visibility` visible when `HasSearchQuery == true`): `ItemsControl` bound to `SearchResults` with clickable row buttons invoking `SelectSearchResultCommand` displaying `Title` (`13px`) + `Breadcrumb` (`11px`, `TextMutedBrush`), plus empty state `"Không tìm thấy cài đặt phù hợp."` when `HasNoSearchResults == true`.
  3. Pinned bottom footer: pill `Thoát FloatingIsland` (`CornerRadius="16"`, `ExitApplicationCommand`) + `"Đóng cửa sổ vẫn chạy dưới khay hệ thống."`.
- **Column 1 (Content Column):** 2 rows:
  - Row 0 (`Height="40"`): Transparent drag band housing `‹ <ActiveParentTitle>` button on the left (visible only when `IsInSubPage == true`, `NavigateBackCommand`, `WindowChrome.IsHitTestVisibleInChrome="True"`, `AutomationProperties.Name="Quay lại"`) and existing `BtnMinimize`, `BtnMaximize`, `BtnClose` on the right (`WindowChrome.IsHitTestVisibleInChrome="True"`).
  - Row 1 (`*`): `<ScrollViewer x:Name="ContentScrollViewer" VerticalScrollBarVisibility="Auto">` wrapping `<Grid MaxWidth="620" Margin="24,8,24,24" HorizontalAlignment="Stretch">`.

- [ ] **Step 3: Update `src/FloatingIsland.App/Views/SettingsWindow.xaml.cs`**

- Subscribe `_viewModel.NavigationChanged += OnNavigationChanged;` in constructor and unsubscribe in `OnClosed`; `OnNavigationChanged` calls `ContentScrollViewer?.ScrollToTop();`.
- Override `OnPreviewKeyDown(KeyEventArgs e)`:
  - `Ctrl+F` → `SearchTextBox.Focus(); SearchTextBox.SelectAll(); e.Handled = true;`.
  - `Esc`:
    - If `Keyboard.FocusedElement` is inside an open `ComboBox` (`cb.IsDropDownOpen == true`) or a `TextBox` with `Tag` `"Screenshot"`/`"Record"` → return (let control handle).
    - Else if `!string.IsNullOrEmpty(_viewModel.SearchQuery)` → `_viewModel.ClearSearchCommand.Execute(null); e.Handled = true;`.
    - Else if `_viewModel.IsInSubPage` → `_viewModel.NavigateBackCommand.Execute(null); e.Handled = true;`.
- Preserve `WndProc`, `UpdateWindowStateVisuals`, `OnClearTokenBoxRequested`, `TelegramTokenBox_PasswordChanged`, `HotkeyBox_PreviewKeyDown`, `BatteryRuleIcon_Loaded`, and `ImportCustomBatteryDriver_Click` untouched.

- [ ] **Step 4: Keep Task 4 paired with Task 5 for full XAML build check** (or update `DataTrigger` values in Task 5 right away before committing Tasks 3–5 together).

---

### Task 5: Rebuild All 9 Root Pages & 5 Drill-Down Sub-Pages inside Inset Form Column

**Files:**
- Modify: `src/FloatingIsland.App/Views/SettingsWindow.xaml` (content area inside `ContentScrollViewer`)

**Interfaces:**
- Consumes: Task 3 `SettingsViewModel` bindings/commands and Task 4 scoped styles.
- Produces: Complete 9 root pages (`General`, `Appearance`, `MediaClock`, `IndicatorsPrivacy`, `Battery`, `Capture`, `Clipboard`, `LocalSend`, `AiAgents`) and 5 sub-pages (`AboutUpdate`, `LyricsOffsets`, `BatteryAdvanced`, `LocalSendDevices`, `TelegramBot`) with every single control, binding, handler, and sentence-case group header specified in spec §5.4.

- [ ] **Step 1: Rebuild all 9 root pages & 5 sub-pages using `SettingsGroupHeaderStyle`, `SettingsInsetCardStyle`, `SettingsRowLabelStyle`, `SettingsRowCaptionStyle`, `SettingsGroupFootnoteStyle`, and `SettingsDrillDownRowStyle`**

Key visibility pattern:
- Root page panel: visible iff `ActiveSection == <SectionId>` AND `ActiveSubPage == SettingsSubPageId.None`.
- Sub-page panel: visible iff `ActiveSubPage == <SubPageId>`.

Key layout fixes required by spec §5.4:
1. **`General` + `AboutUpdate`:** `StartWithWindows`, `GameModeManualEnabled`, `HideOnExclusiveFullscreen` (`Hệ thống`); `RememberLastSettingsSection` + footnote (`Cửa sổ cài đặt`); drill-down `Giới thiệu & Cập nhật` showing `CurrentVersionDisplay` + `#4F7CFF` dot (`Phần mềm`). Inside `AboutUpdate`: single `40×40` logo (remove duplicate `48×48` hero) + full Update card + `Cam kết cục bộ`.
2. **`Appearance`:** Live Preview Card; `Hình thái & Chất liệu` (`SelectedIslandShape`, `SelectedTheme` with responsive `SegmentedControl HorizontalAlignment="Stretch" MaxWidth="460"`, conditional Liquid Glass panel, `LiquidGlassButtonsEnabled`); `Hiển thị & Chuyển động` (`SelectedDisplayMode`, `SelectedScaleMode` + `IslandScale`, `SelectedMonitorDeviceName`, `AnimationSpeed`).
3. **`MediaClock` + `LyricsOffsets`:** `Âm nhạc & Lời bài hát` (`EnableMusicSpectrum`, `LyricsSyncEnabled`, `ShowLyricsOnPill`, `EnableEstimatedWordSweep`, drill-down `Tinh chỉnh độ lệch lời bài hát`); `Đồng hồ` (`Use24HourClock`, `ShowClockSeconds`, `ShowClockDateOnPill`). Inside `LyricsOffsets`: all 3 steppers (`Device`, `App`, `Track` + toggle) + footnote.
4. **`IndicatorsPrivacy`:** `Chỉ báo hệ thống` (`EnableVolumeFlyout`, `EnableBrightnessFlyout`); `Quyền riêng tư` (`EnableMicPrivacyIndicator`, `EnableCameraPrivacyIndicator`, `MaskSensitivePreviewsByDefault`).
5. **`Battery` + `BatteryAdvanced`:** `Theo dõi` (3 toggles); `Ngưỡng cảnh báo` (both sliders MUST apply `Style="{StaticResource DarkSliderStyle}"`; `BatteryDeviceRules` refactored into **2-row cards**: Row 1 = icon `28×28` + name/status + `AlertsEnabled` toggle + remove `×`; Row 2 = `Cảnh báo` + `DarkComboBoxStyle` `MinWidth="148"` + `Nguy cấp` + `DarkComboBoxStyle` `MinWidth="168"`); `Nâng cao` drill-down `Thiết bị tùy chỉnh & Chẩn đoán` (`CustomDriversSummaryText`). Inside `BatteryAdvanced`: full gateway/custom-driver card + `Chẩn đoán` card.
6. **`Capture`:** `Lưu trữ & Hiển thị`, `Video MP4`, `Phím tắt` (`PreviewKeyDown="HotkeyBox_PreviewKeyDown"`), `SaveAndApplyCommand`.
7. **`Clipboard`:** `Thông báo` (relocated `ShowCopyToastOnIsland`); `Lưu trữ cục bộ` (`ClipboardPersistToDisk`, `ClipboardMaxItems`, `ClipboardMaxDiskSizeMb`) + `SaveAndApplyCommand`, `ClearClipboardHistoryCommand`, `ClipboardStatusText`.
8. **`LocalSend` + `LocalSendDevices`:** `ServerStatusText` banner, `Mạng & Danh tính`, `Quyền riêng tư & Thiết bị` + drill-down `Thiết bị của tôi & Thiết bị tin cậy` (`LocalSendDevicesSummaryText`), action bar (`SaveAndApplyCommand`, `RefreshPeersCommand`, `CopyFirewallCommand`). Inside `LocalSendDevices`: repeat `ServerStatusText` feedback line + compact `Quét lại thiết bị LAN` button (`RefreshPeersCommand`), `Thiết bị của tôi` card (with candidate picker), `Thiết bị tin cậy` card.
9. **`AiAgents` + `TelegramBot`:** Hook status banner, `Hook chính thức` (4 toggles) + `SaveAndApplyCommand`, `Thông báo từ xa` drill-down `Telegram Bot (1 chiều)` (`TelegramStatusSummaryText`). Inside `TelegramBot`: full Telegram card preserving `x:Name="TelegramTokenBox"` and `TelegramTokenBox_PasswordChanged` + `SaveAndApplyCommand`, `SendTelegramTestCommand`, `TelegramStatusText`.

- [ ] **Step 2: Run automated binding & control hygiene check**

Run:
```powershell
Select-String -Path src\FloatingIsland.App\Views\SettingsWindow.xaml -Pattern "<CheckBox|<RadioButton"
Select-String -Path src\FloatingIsland.App\Views\SettingsWindow.xaml -Pattern "<Slider\b" | Where-Object { $_.Line -notmatch "DarkSliderStyle" }
Select-String -Path src\FloatingIsland.App\Views\SettingsWindow.xaml -Pattern "<ComboBox\b" | Where-Object { $_.Line -notmatch "DarkComboBoxStyle" }
Select-String -Path src\FloatingIsland.App\Views\SettingsWindow.xaml -Pattern "SettingsSection\."
```
Expected: Zero unstyled controls, zero stale `SettingsSection.` references in XAML, and verify `TelegramTokenBox`, `HotkeyBox_PreviewKeyDown`, `BatteryRuleIcon_Loaded`, `ImportCustomBatteryDriver_Click` all present.

- [ ] **Step 3: Build Release (0 warnings) & run all unit tests**

Run: `dotnet build FloatingIsland.sln -c Release; dotnet test src/FloatingIsland.Tests/FloatingIsland.Tests.csproj -c Release -v minimal`
Expected: `0 Warning(s)`, `0 Error(s)`, all tests PASS.

- [ ] **Step 4: Commit Tasks 3, 4 & 5**

```powershell
git add src/FloatingIsland.App/Theme/LucideIcons.xaml src/FloatingIsland.App/ViewModels/SettingsViewModel.cs src/FloatingIsland.App/App.xaml.cs src/FloatingIsland.App/Views/SettingsWindow.xaml src/FloatingIsland.App/Views/SettingsWindow.xaml.cs
git commit -m "feat(settings): redesign SettingsWindow with macOS Tahoe 26 layout, search, and drill-down sub-pages"
```

---

### Task 6: Full Verification & Release Packaging (`AGENTS.md`)

**Files:**
- Artifact outputs under `publish\` (created by `scripts\build-release.ps1`).

- [ ] **Step 1: Verify current version & check if `FloatingIsland.exe` is running**

Read version from `src\FloatingIsland.App\FloatingIsland.App.csproj` and `installer\FloatingIsland.iss` (currently `2.3.1`; confirm whether to package as `2.3.1` or bump version if requested). Do NOT kill any running `FloatingIsland.exe` process.

- [ ] **Step 2: Run release packager (`AGENTS.md`)**

Run: `powershell -ExecutionPolicy Bypass -File G:\FloatingIsland\scripts\build-release.ps1 -Version <version>`
Expected: Exits `0`, produces `publish\FloatingIsland-v<version>-Setup.exe`, `publish\FloatingIsland-v<version>-win-x64\FloatingIsland.exe`, `.zip`, and `publish\SHA256SUMS.txt`.

- [ ] **Step 3: Smoke-check & report**

Verify:
- `880×640` default shows all 9 sidebar items + search + footer without scrollbar clipping.
- `820×540` minimum width shows Theme `SegmentedControl` and 2-row `BatteryDeviceRules` with zero text truncation.
- Maximized window keeps inset form column centered at `MaxWidth="620"`.
- Unified Titlebar: empty top band drags cleanly; `SearchTextBox`, Clear `×`, `‹ Quay lại`, and caption buttons all respond to clicks.
- `Ctrl+F` focuses search; `Esc` respects open `ComboBox` & `HotkeyBox`, clears search before navigating back, never closes window.
- State Restoration toggle on/off persists across close/reopen; deep-links `About` & `Battery` land on exact targets without overwriting `LastSettingsSection`.
- All 4 themes (`Obsidian`, `MidnightGlass`, `AdaptiveTint`, `LiquidGlass`) and Windows High Contrast render cleanly.
- Provide clickable `file:///` links to `Setup.exe`, portable `FloatingIsland.exe`, and `SHA256SUMS.txt`.
