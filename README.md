<div align="center">

<img src="src/WindowFocus/Images/icon.png" width="96" alt="Window Focus">

# Window Focus

**Find, name, focus and recover open windows**

A [Flow Launcher](https://www.flowlauncher.com/) plugin for multi-monitor workspaces and virtual desktops

[![Release](https://img.shields.io/github/v/release/lgg/Flow.Launcher.Plugin.WindowFocus)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest)
[![Build](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/actions/workflows/release.yml/badge.svg)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/actions/workflows/release.yml)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest)

</div>

## Features

- Search windows by title, app, custom name, group, monitor or virtual desktop
- Rename windows directly in Flow Launcher, with resumable drafts, or use a themed dialog
- Assign private names and favorites to individual windows without changing their titles
- Focus windows, restore minimized windows and recover off-screen windows
- Search across desktops; optional advanced actions switch or move between desktops
- Move, center, preview, minimize, maximize, pin on top or close windows
- Name monitors, switch to the previous window and launch supported new windows

## Installation

Requires Flow Launcher **2.1.4+** and Windows 10 (2004+) or Windows 11, x64

1. Download the [latest release](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest)
2. Exit Flow Launcher and extract the ZIP into a dedicated folder in its plugins directory
3. Ensure `plugin.json` is at the root of that folder, then restart Flow Launcher
4. Enter `wf` to search

For upgrades, replace the existing Window Focus plugin files while Flow Launcher is closed. Local settings are stored in `%LOCALAPPDATA%\WindowFocus\settings.json`.

## Usage

| Query | Action |
| --- | --- |
| `wf` | Open windows and a direct naming command |
| `wf rename` / `wf rename chrome` | Name a window; last active on the launcher monitor first |
| `wf chrome` | Search by app, title or alias |
| `wf "Sub Router"` | Search for a phrase |
| `wf named` / `wf favorites` | Named / favorite windows |
| `wf chrome m2 d3` | Filter by monitor and desktop |
| `wf group:dev` | Filter by group |
| `wf lost` / `wf minimized` | Off-screen / minimized windows |
| `wf current` | Current desktop |
| `wf last` | Previous active window |
| `wf recover all` | Recover lost windows on the current desktop |
| `wf new chrome` | Open a supported new application window |
| `wf diagnostics` | Display local diagnostics |

Press **Enter** to focus a search result. To rename a window, right-click its result (default keyboard shortcut **Ctrl+O**) and select **Name / rename window**, or use `wf rename` and press Enter on the desired window. Click a window, open Flow Launcher on that monitor, type `wf rename` and press Enter to name the suggested last active window. Type the name in Flow's query box after `wf edit name` (the existing alias is selected), then choose **Save name** (Enter). Choose **Edit group** to change the optional group, or **Cancel rename** to discard changes. An empty name resets the alias. After saving, click the next window and reopen Flow: a preserved `wf rename` query refreshes automatically and selects the latest active window on that monitor. If Flow closes, reopen `wf rename` and choose **Resume rename**. Drafts are kept in memory until saved or canceled, not across a launcher restart. Resume or discard the current draft before naming another window.

The separate light/dark editor remains available in plugin settings under **Use separate rename dialog instead of inline Flow search**. Monitor 1 is the primary display.

- **Focus** — focus the window without rearranging your workspace
- **Bring here** — center it on the cursor monitor; cross-desktop moves require advanced actions
- **Recover** — restore and center it on a monitor without moving it to another desktop

Aliases persist while the original window remains alive, including across Flow Launcher restarts. Monitor names and preferences can be exported; live aliases cannot be transferred to different windows. No telemetry or browser extension; administrator rights are not required. Use normal, non-elevated Flow Launcher.

Search is read-only and uses a short-lived snapshot, with no background polling or private desktop API initialization. Advanced cross-desktop actions are off by default because they use undocumented Windows shell interfaces. Enable them explicitly in plugin settings only if needed. Windows and applications may restrict individual window actions. `wf diagnostics` shows scan counts, latency and desktop support.

## Development

```powershell
dotnet run --project tests/WindowFocus.Tests -c Release
dotnet publish src/WindowFocus/WindowFocus.csproj -c Release -o artifacts/WindowFocus
```

[Manual verification](docs/manual-verification.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

Inspired by [Window Walker](https://github.com/taooceros/Flow.Plugin.WindowWalker) and [Window Manager](https://github.com/Jack251970/Flow.Launcher.Plugin.WindowManager).
