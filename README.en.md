# QuietReader

A one-line, always-on-top Windows reading strip for long Chinese novels and plain-text files. Translucent, never steals focus — you can keep reading while watching a video, writing code, or sharing your screen.

![Reading strip](docs/reading-bar.png)

> The background opacity is set to 100% in this screenshot so the strip's edges are visible. In normal use it is a semi-transparent — or fully transparent — line of text floating over whatever you are looking at.

## Features

- **Transparent strip**: borderless, hidden from the taskbar, always on top. Its width is measured from the current font size and characters-per-line, so it never covers the rows below.
- **No focus stealing**: the window carries `WS_EX_NOACTIVATE`; clicking or dragging it does not deactivate the app you are working in.
- **Global hotkeys**: `Alt+←` / `Alt+→` page back and forward from any application.
- **Wheel paging**: one wheel notch = one page while the cursor is over the strip.
- **Chapter navigation**: recognises `第X章 / 第X节 / 第X回 / 第X卷 / 第X集 / 第X部 / 第X篇`, `Chapter N`, plus 序章 / 楔子 / 引子 / 尾声 / 番外 / 后记 / 前言 / 附录. Progress is shown as `第 3 章 · 35.2%`, and double-clicking a chapter jumps straight to it.
- **Full-text search**: context preview, optional case sensitivity, previous/next hit.
- **Shelf**: the last 10 books, each with **its own position and encoding**, reachable from the right-click menu.
- **Encoding detection**: BOM → UTF-8 round-trip validation → BOM-less UTF-16 heuristic → GB18030 fallback. If it guesses wrong, pick an encoding manually and reopen.
- **Drag and drop**: drop a `.txt` onto the strip (`.log .md .text .csv .ini .json` also work).
- **Auto-hide on fullscreen**: hides itself when a fullscreen app (presentation, game, screen share) takes the foreground, and comes back when it leaves.
- **Tray icon**: the close icon only hides the strip; the tray icon brings it back.
- **Single instance**: launching again just brings the existing strip to the front.

## Screenshots

| Chapter list | Search | Settings |
|:---:|:---:|:---:|
| ![Chapters](docs/chapter-list.png) | ![Search](docs/search.png) | ![Settings](docs/settings.png) |

## Which download?

There are two assets on [Releases](https://github.com/wsd8553155/QuietReader/releases/latest). They are **the same app**; the only difference is whether the runtime is included:

| | `QuietReader.exe` (lite) | `QuietReader-portable.exe` (portable) |
|---|---|---|
| Size | 300 KB | 68 MB |
| Needs .NET 8 Desktop Runtime | **yes** | no |
| First launch | fast | 1–2 s slower (unpacks the bundled runtime) |
| Later launches | fast | fast |
| Good for | your own PC, machines with .NET installed | handing to someone else, USB stick, unknown target |

**How to decide** — run this on the target machine:

```bat
dotnet --list-runtimes
```

If you see `Microsoft.WindowsDesktop.App 8.x`, the lite build is fine. If not (or `dotnet` is not recognised), take the portable one.

Both builds require **64-bit** Windows 10 1607 or newer / Windows 11. Windows 7, 8, 8.1 and 32-bit systems cannot run them — that is a .NET 8 limitation, not a packaging gap. Windows 11 on ARM works through x64 emulation.

## Quick start

1. Download the right build from [Releases](https://github.com/wsd8553155/QuietReader/releases/latest) (or build it yourself) and run it
2. Right-click the strip → **打开文件** (Open file), or drop a `.txt` onto it
3. `Alt+←` / `Alt+→` to page, `Ctrl+Shift+H` to hide / show
4. Right-click → **设置** (Settings) to change font size, characters per line, line count, opacity, colours and hotkeys. **确定** applies, **取消** restores everything.

> The whole strip is a drag handle except the three icons on the right.

Running it requires the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) — usually already present on Windows; if not, the app tells you to install it on first launch.

## Default hotkeys

| Action | Keys | Scope |
|---|---|---|
| Previous page | `Alt+←` | Global |
| Next page | `Alt+→` | Global |
| Hide / show | `Ctrl+Shift+H` | Global |
| Chapter list / search / hide | Right-click menu, or the three icons | Click anywhere in an icon's block; it highlights on hover |
| Hide / quit | Tray icon menu | |

All three global hotkeys are configurable: click the box in Settings and press the combination.

## Settings

| Setting | Range | Notes |
|---|---|---|
| Font size | 12 – 30 | Strip width and height are recalculated |
| Characters per line | 10 – 80 | Page breaks never split English words or emoji |
| Lines per page | 1 – 20 | How many rows the strip shows |
| Background opacity | 0 – 100% | **0% means fully transparent — text only.** Bump it to ~10% to see where the strip is |
| Text / background colour | Colour picker | Light text works better on dark backgrounds |
| Hotkeys ×3 | — | Previous / next / hide |
| Auto-hide on fullscreen | On / Off | Keep on if you screen-share or play games |

Even at 0% opacity the strip still receives clicks and drags — it does not "click through" to the window underneath. That is deliberate; see *Design notes* below.

## Data and configuration

Everything lives in `%APPDATA%\QuietReader\`:

| File | Contents |
|---|---|
| `settings.json` | Window position, typography, colours, hotkeys, the shelf and each book's position |
| `log.txt` | Rotating log; include it when reporting a problem |

- Position is stored as a **character offset**, not a page number, so changing font size or characters-per-line never shifts your place
- Progress is flushed 0.5 s after a page turn and 0.8 s after a window move, so fast scrolling does not hammer the disk
- `settings.json` is written atomically (temp file + replace)
- Moving to another machine is just copying that one folder

## Build from source

Requires Windows and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bat
build.bat
```

It produces two files in one folder — one small, one runtime-free:

| Artifact | Size | Notes |
|---|---|---|
| `publish\QuietReader.exe` | ~300 KB | Framework-dependent, needs the .NET 8 Desktop Runtime |
| `publish\QuietReader-portable.exe` | ~68 MB | Self-contained single file, runs anywhere |

The script then deletes `bin\`, `obj\` and the intermediate publish folders, so `publish\` always ends up with exactly these two files.

For day-to-day debugging:

```bat
dotnet build
dotnet run
```

`dotnet build` recreates `bin\` / `obj\`; run `build.bat` afterwards to tidy up.

> The portable build uses `--self-contained true` + single file + compression, and it **requires** `-p:IncludeNativeLibrariesForSelfExtract=true`. WPF loads `PresentationNative`/`wpfgfx` by name; if they stay compressed inside the bundle, the first window creation dies with `DllNotFoundException`.

## Project layout

| File | Responsibility |
|---|---|
| `App.xaml(.cs)` | Single-instance check, data directory, logging, global exception handling, shared dialog theme |
| `MainWindow.xaml(.cs)` | The strip itself: pagination, rendering, always-on-top, hotkeys, drag & drop, fullscreen detection, dragging and icon hit testing |
| `Settings.cs` | Settings model and persistence (shelf, colour/hotkey parsing) |
| `FileReader.cs` | Encoding detection and newline normalisation |
| `ChapterParser.cs` | Chapter detection and full-text search |
| `ChapterWindow` / `SearchWindow` / `SettingsWindow` | The three dialogs |
| `TrayIcon.cs` | Tray icon and menu |

There is no test project — this is a single-process desktop tool and is verified by running it.

## Design notes (why it looks like this)

These constraints were learned the hard way; please don't undo them casually:

- **No focus stealing** — `WS_EX_NOACTIVATE` on the strip means dialogs cannot take the foreground by themselves, so every dialog entry point temporarily removes the flag and restores it in a `finally`.
- **Opacity must never be 0** — the window is a per-pixel-alpha layered window, and **Windows discards mouse messages for pixels whose alpha is exactly 0**, before WPF hit testing ever runs. At 0 the only clickable pixels would be the text glyphs. Background opacity is therefore clamped to 2/255: invisible to the eye, but every pixel still receives the mouse.
- **Icon clicks are hit-tested by coordinate band**, not per element, so the padding above and below a glyph is clickable too.
- **The hover highlight is functional**, not decorative — it shows the clickable area before you click.
- **Newlines must be normalised** — a stray `\r` counts as content and renders one extra blank line per paragraph.

## FAQ

**The text is garbled.**
Right-click → **换个编码重新打开** (Reopen with another encoding) → try `GBK` or `UTF-16`. The choice is remembered per book.

**Dropping a file does nothing.**
Only text extensions are accepted (`.txt .log .md .text .csv .ini .json`), and only the first dropped file is used. Executables and images are ignored on purpose.

**Hotkeys do nothing.**
Another app (IME, screen recorder, IDE) probably grabbed them. Registration failures are reported on startup — pick a different combination in Settings.

**The strip disappears while watching a fullscreen video.**
That's *auto-hide on fullscreen*; turn it off in Settings. The desktop and taskbar do not count as fullscreen.

**My position was lost.**
The shelf keys books by file path, so moving or renaming a file makes it a new book. If a file at the same path got shorter, an out-of-range position is clamped back to the start.

**Can I read two books side by side?**
No — single-instance by design. Switch books from right-click → **最近阅读** (Recent).

## Known limitations

- Windows only, and **64-bit Windows 10 1607+ / Windows 11 only** (.NET 8's own OS floor — Windows 7, 8, 8.1 and 32-bit systems cannot run it)
- Plain text only — no epub / mobi / pdf / rich text
- The whole file is loaded into memory: fine for a few million characters, noticeably slow for 100 MB+ files
- No cloud sync, no TTS, no automatic dark mode (colours are manual)

## License

[MIT](LICENSE)

---

[中文说明](README.md)
