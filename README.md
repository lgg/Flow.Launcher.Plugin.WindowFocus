<div align="center">

<img src="src/WindowFocus/Images/icon.png" width="96" alt="Window Focus">

# Window Focus

**Name windows, build workspaces, and switch layouts**

A [Flow Launcher](https://www.flowlauncher.com/) plugin for multi-monitor workspaces and virtual desktops

[![Release](https://img.shields.io/github/v/release/lgg/Flow.Launcher.Plugin.WindowFocus)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest)
[![Build](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/actions/workflows/release.yml/badge.svg)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/actions/workflows/release.yml)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest)

</div>

## Features

- Native visual workspace editor with a focused layout canvas, separate layout library and window management, actual monitor topology, grid/freeform zones and ordered stacks
- Save, duplicate, import/export and explicitly apply layouts; undo the last applied layout
- Durable window profiles, Inbox, manual rebinding and configurable ignore rules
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

For upgrades, replace the existing Window Focus plugin files while Flow Launcher is closed, or update through a compatible GitHub release-based plugin manager (ghpm). Use the release ZIP, not the source archive. Local settings are stored in `%LOCALAPPDATA%\WindowFocus\settings.json`. Version 2.0 automatically migrates 1.x settings and preserves a `settings.json.v1.bak` backup.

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
| `wf workspace` | Open the native workspace editor |
| `wf windows` / `wf inbox` / `wf unnamed` | Browse inventory and review new or unmatched windows |
| `wf ignored` | Manage ignore rules |
| `wf layouts` / `wf layout "Work"` | Select a saved layout and explicitly apply it |
| `wf capture` | Capture the current named-window arrangement as a draft |
| `wf undo` | Restore verified placements from the last Apply |
| `wf stack next` / `wf stack prev` | Raise another available member of an applied zone |
| `wf diagnostics` | Display local diagnostics |

Press **Enter** to focus a search result. To rename a window, right-click its result (default keyboard shortcut **Ctrl+O**) and select **Name / rename window**, or use `wf rename` and press Enter on the desired window. Click a window, open Flow Launcher on that monitor, type `wf rename` and press Enter to name the suggested last active window. Type the name in Flow's query box after `wf edit name` (the existing alias is selected), then choose **Save name** (Enter). Choose **Edit group** to change the optional group, or **Cancel rename** to discard changes. An empty name resets the alias. After saving, click the next window and reopen Flow: a preserved `wf rename` query refreshes automatically and selects the latest active window on that monitor. If Flow closes, reopen `wf rename` and choose **Resume rename**. Drafts are kept in memory until saved or canceled, not across a launcher restart. Resume or discard the current draft before naming another window.

The separate light/dark editor remains available in plugin settings under **Use separate rename dialog instead of inline Flow search**. Monitor 1 is the primary display.

- **Focus** — focus the window without rearranging your workspace
- **Bring here** — center it on the cursor monitor; cross-desktop moves require advanced actions
- **Recover** — restore and center it on a monitor without moving it to another desktop

### Workspaces

1. Click each window and use `wf rename` to give it a private name.
2. Open `wf workspace`. Choose **New**, **Capture**, or a saved layout. In the **Layout** map, select a display or zone; drag a window from the list or select a window and use **Assign selected window**. The inspector shows only the selected object. Use **Change grid**, **Zone geometry**, or **Advanced settings** for more control. The separate **Live** view is read-only. Grid mode supports up to 5×5 cells; freeform zones can be moved and resized. An occupied selected zone can stack, split or swap its members.
3. **Save preset** stores your draft without moving windows. Drafts are autosaved and restored after closing or restarting. Once saved, **Apply layout** becomes the primary action; `wf layout "Work"` is the quick equivalent. **Undo Apply** attempts to restore previous placements. Manage, duplicate, import/export or delete layouts in **Presets**; manage names and bindings in **Windows**. The default is to leave unassigned windows alone.
4. Right-click a window in the inventory or Live map to rename, focus, ignore just that window, or define a broader ignore rule. Read-only/elevated windows can still receive a local alias and group and be ignored without writing a native marker. For unmarked windows, local metadata is scoped to the current observed lifetime and plugin session; application/class/title rules remain persistent. Native layout and focus actions still require verified control identity. The **Ignored** filter and section offer **Restore window**; restoring from a broader rule requires confirmation. Window cards show centered aliases and a separate group caption when there is room. Review `wf inbox` for new, unnamed and unavailable profiles. Rebind a closed window's profile to an explicitly selected live window; similar titles or the same executable never authorize an automatic match. An ignored profile stays visible in the editor but is not moved.
5. In a stack, inactive windows remain underneath the active member. Use the editor or `wf stack next`/`prev` to switch between placed members. Pending or displaced members must be applied or approved first. When layout Undo is enabled, later stack navigation and approved late placement extend its recovery snapshot. Late-window handling defaults to Manual; Automatic or Confirm is separately enabled per preset.

Profiles and their names survive closing the original window. Live binding remains trustworthy only while the original window identity is verified. Portable preset exports omit live HWNDs, application paths and classes; alias/group names are deliberately included. Monitor names and global preferences can also be exported separately. No telemetry or browser extension; administrator rights are not required. Use normal, non-elevated Flow Launcher.

Search is read-only and uses a short-lived snapshot, with no background polling or private desktop API initialization. Workspace uses documented desktop membership and only watches extra window events for an explicitly active Automatic/Confirm preset. Unverifiable monitor IDs are session-only and require explicit remapping after topology changes. Applications may refuse resizing or activation, and unsupported stack restoration is reported rather than forced. Layout undo expires after 24 hours. Advanced cross-desktop actions are off by default because they use undocumented Windows shell interfaces. Enable them explicitly in plugin settings only if needed. Windows and applications may restrict individual window actions. `wf diagnostics` shows scan counts, latency and desktop support.

## Development

```powershell
dotnet run --project tests/WindowFocus.Tests -c Release
dotnet publish src/WindowFocus/WindowFocus.csproj -c Release -o artifacts/WindowFocus
```

[Manual verification](docs/manual-verification.md) · [Workspace architecture and migration](docs/workspace-architecture.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)

Inspired by [Window Walker](https://github.com/taooceros/Flow.Plugin.WindowWalker) and [Window Manager](https://github.com/Jack251970/Flow.Launcher.Plugin.WindowManager).
