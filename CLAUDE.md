# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

QuietReader is a minimal Windows desktop text reader (WPF, .NET 8) designed for reading Chinese novels/books. It features a distraction-free overlay window with global hotkeys, chapter navigation, and text search.

## Build & Run

```bash
build.bat          # 唯一正确的出包方式：一次出两个单文件 exe 到 publish\，然后删掉 bin\ obj\
```

`build.bat` produces **two** artifacts in `publish\` and then removes `bin\`/`obj\`:

| Artifact | Publish flags | Size |
|---|---|---|
| `publish\QuietReader.exe` | `--self-contained false -p:PublishSingleFile=true` | ~300 KB, needs .NET 8 Desktop Runtime |
| `publish\QuietReader-portable.exe` | `--self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true` | ~68 MB, runtime included |

Two traps on the portable build:

- **`IncludeNativeLibrariesForSelfExtract=true` is mandatory.** WPF resolves `PresentationNative_cor3` / `wpfgfx_cor3` by name at window-creation time; if they stay compressed inside the bundle, the process dies immediately with `DllNotFoundException` before it ever writes a log line.
- **`build.bat` must stay ASCII-only.** The file is written as UTF-8 but cmd reads it as GBK, so Chinese comments silently corrupt the following lines and the build fails with nonsense like `'ariesForSelfExtract' 不是内部或外部命令`.

Debugging one-off is still fine with `dotnet build` + `dotnet run`, but remember it recreates `bin\`/`obj\`; run `build.bat` afterwards to get back to two files.

No test framework is configured.

## Architecture

Single-project WPF application (`QuietReader.csproj`). All source files are in the project root.

**Core flow**: `App` (single-instance check) → `MainWindow` loads `Settings` → reads file via `FileReader` → normalizes line endings → displays text with character-offset pagination.

### Key Components

- **App.xaml** — No `StartupUri`; the main window is created in `OnStartup` **after** a `Mutex` single-instance check. A second launch signals a named `EventWaitHandle`, which the running instance's background listener turns into `MainWindow.BringToFront()` (so a hidden window comes back instead of a duplicate process starting). Also owns `App.DataDir` (= `%APPDATA%\QuietReader`), the rotating log, and global exception handling. **Also holds the shared visual theme** (design tokens + `DialogWindow` / `DialogButton` / `PrimaryButton` / `TextBox` / `ScrollBar` / `ListBox(Item)` / `SectionLabel` styles). The `Button`/`TextBox`/`ScrollBar`/`ListBox` /`ListBoxItem` styles are implicit — that is safe because only the dialogs use those controls. `DialogWindow` is deliberately **keyed, not implicit**: the main window is a transparent overlay and must not inherit a background colour, font size, or text colour.
- **MainWindow.xaml / .cs** — Main reading window. The window is an overlay: `Topmost="True"`, `ShowInTaskbar="False"`, `WindowStyle="None"`, `AllowsTransparency="True"`, plus `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` so clicking it never steals focus. Handles pagination, Win32 global hotkeys via P/Invoke (`RegisterHotKey`/`UnregisterHotKey`), wheel paging, drag-and-drop of `.txt` files, fullscreen auto-hide, window dragging, and file open/settings/search/chapter dialogs. Right-click context menu is the secondary UI entry point; its 最近阅读 and 换个编码重新打开 submenus are rebuilt in `MainMenu_Opened`.
- **Settings.cs** — Configuration model serialized to `settings.json` in `%APPDATA%\QuietReader` (falls back to the app directory; migrates a legacy file next to the exe on first run). Writes are atomic (temp file + replace). `Clone()` exists so the settings dialog can edit a copy. Also holds the shelf (`List<BookEntry> Books`, max 10) — **each book keeps its own `CharOffset` and optional manual `Encoding`**; `SyncCurrentBook()` (called from `Save()`) writes the current book's progress back and prunes the oldest entries. Includes hotkey string parsing (`"Alt+Left"` → Win32 modifier+vk) and color parsing with opacity.
- **FileReader.cs** — Reads text files with encoding detection: BOM → UTF-8 round-trip validation (rejecting NULs) → BOM-less UTF-16 plausibility check → GB18030 fallback (via `CodePagesEncodingProvider`). `ReadAllText(path, encodingName)` lets the user override detection. `NormalizeNewlines` converts CRLF/CR to LF.
- **ChapterParser.cs** — Regex-based chapter detection for Chinese chapter patterns (`第X章`, `第X节`, etc.) and English `Chapter N`. Also contains `Search()` for text search with context extraction (30 chars each side).
- **SettingsWindow.xaml.cs** — Settings dialog. It receives a **clone** of the live settings and previews on the owner via `MainWindow.PreviewSettings()`; cancelling previews the original snapshot back, so nothing leaks into the real settings.
- **ChapterWindow.xaml.cs** — Chapter list dialog, returns selected character offset.
- **SearchWindow.xaml.cs** — Text search dialog, returns selected character offset.
- **TrayIcon.cs** — `NotifyIcon` (WinForms) wrapper: context menu (显示/隐藏、打开文件、目录、查找、设置、退出), double-click to toggle, and a tooltip showing book name + progress. This is why the project sets `UseWindowsForms`; the WinForms implicit usings are removed in the csproj because they collide with WPF's `Application`/`MessageBox`/`Color`/`Size`. The icon comes from `app.ico` (also used as `ApplicationIcon`).

### Key Design Decisions

- **Line endings are normalized on load.** A `\r` left in the text is treated as content by the paginator, which would render one extra blank line per paragraph (halving the visible lines per page).
- **Single pagination entry point**: `MainWindow.BuildPage(start, settings)` returns both the display text and the consumed character count. `ShowPage`, `TurnPage` and the progress percentage all use it, so the page boundaries used for rendering and for advancing the offset can never diverge. It breaks at `WordsPerPage` characters, but backs off to avoid splitting surrogate pairs and Latin words.
- **Character-offset pagination**: `Settings.CharOffset` tracks position as a character index into the full book text. The offset is always clamped to `[0, length]`; an out-of-range offset (book replaced by a shorter file) resets to the start instead of rendering an empty bar.
- **Layout sizing**: window width = `ContentText.Width` + measured width of the progress text and the three icons (`MeasureChromeWidth`), instead of a hard-coded guess. `ContentText` has `ClipToBounds` so an over-wide line can never draw under the icons.
- **Global hotkeys**: Registered via Win32 `RegisterHotKey` in `WndProc`. Hotkeys are unregistered while dialogs are open (to avoid conflicts) and re-registered on close. Registration failures are surfaced to the user instead of failing silently.
- **Always-on-top + fullscreen auto-hide**: a `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` callback re-asserts `Topmost` when another window comes to the front. The same callback checks whether the new foreground window covers its whole monitor (`IsFullscreenApp`) and, if `Settings.AutoHideOnFullscreen` is on, hides the bar (`_autoHidden`), restoring it when the fullscreen app goes away. Shell windows (`Progman`/`WorkerW`/`Shell_TrayWnd`) are excluded so clicking the desktop doesn't hide the bar. The callback is coalesced and does no logging except on the actual hide/show transitions — it fires on every foreground switch system-wide.
- **No focus stealing**: the window carries `WS_EX_NOACTIVATE`, so clicking/dragging it doesn't deactivate the app the user is working in. Consequences to keep in mind: (1) dialogs can't take the foreground on their own, so every dialog entry point calls `BeginDialog()` (drop `WS_EX_NOACTIVATE` + `SetForegroundWindow`) and `EndDialog()` in a `finally`; (2) `DragMove()` still works fine here (verified: window tracks the cursor 1:1) — prefer it over a hand-rolled `CaptureMouse` + `GetCursorPos` loop, which can leave the mouse captured and silently swallow every later click.
- **Icon hit-testing is done by coordinate band, not by element hit-testing.** `MainGrid.MouseLeftButtonDown` calls `TryGetChromeAction`, which slices the right-hand strip using `ChapterButton.TranslatePoint(...)` + `ActualWidth` and dispatches to 目录 / 查找 / 隐藏; anything left of that strip is `DragMove()`. This is deliberate — see the next two bullets for why per-element hit testing cannot be trusted here.
- **Layered-window pixels with alpha 0 are click-through at the Win32 level.** With `AllowsTransparency="True"` the window is a per-pixel-alpha layered window, and the alpha test happens *before* WPF's hit testing: a pixel with alpha exactly 0 never generates a mouse message at all, so a `Background="Transparent"` panel is emphatically *not* clickable — only the opaque text glyphs are. That is why `Settings.BgColorBrush` clamps the background opacity to a minimum of `2/255` (`MinHitAlpha`): visually identical to fully transparent, but every pixel of the bar stays hit-testable. Never let the background opacity reach 0.
- **The hover pill on the three icons is load-bearing UX, not decoration.** `ChromeHit` paints a translucent blue-grey rounded block on `IsMouseOver`, so the clickable area is visible before the user clicks. Verified by pixel-diffing `PrintWindow` captures of the idle vs. hovered bar: the changed region is exactly one icon block (28 × 48 px) at the expected x range, and nothing bleeds into the neighbours.
- **`TextBlock` hit area is the rendered glyph box.** `Padding` expands layout but not hit area, so an icon's clickable region can look much smaller than it measures. Another reason the three icons use the coordinate band above.
- **Settings persistence**: `Save()` runs on window move (throttled 800 ms), on hide/exit, and on page turn via `SaveProgress()` (throttled 500 ms — wheel paging can otherwise write the JSON file dozens of times per second). Do not write logs on these paths.
- **Dialogs** are created with `Owner = this` so they are not covered by the topmost overlay window.
- **Drag and drop**: `AllowDrop` on the `Window` (OLE) *and* `DragAcceptFiles` + `WM_DROPFILES` in `WndProc` (shell fallback). Both funnel into `OpenDroppedFile`, which filters by extension — dropping a binary would otherwise decode megabytes of garbage.
- **Chapter list is parsed once per book** into `_chapters` in `LoadBook`; the progress label (`第 N 章 · 35.2%`) binary-searches it and the 目录 dialog reuses it instead of re-scanning the whole text. `MeasureChromeWidth` sizes the progress label from the chapter count's digit length so a 3-digit chapter number can't push the text under the icons.
- **Hiding to tray**: the close icon / hotkey only hides the window; the tray icon is the way back. `Window_Closing` disposes `NotifyIcon`, otherwise a ghost icon stays in the notification area.

## UI Language

All UI text is in Chinese (Simplified). Error messages, labels, and prompts should remain in Chinese.
