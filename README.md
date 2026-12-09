<div align="center">

<img src="src/WindowFocus/Images/icon.png" width="100" alt="Window Focus icon">

# Window Focus

**Find, name, focus and recover open windows**

A keyboard-first window navigator for [Flow Launcher](https://www.flowlauncher.com/), built for multi-monitor workspaces and virtual desktops

[![Releases](https://img.shields.io/github/v/release/lgg/Flow.Launcher.Plugin.WindowFocus)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases)
[![Windows](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases)

</div>

## Why Window Focus?

Twenty browser windows, four monitors, several desktops — one searchable workspace. Give a window a meaningful name, find it without guessing which tab is active, and return to it without disturbing your layout.

| Feature | What it does |
| --- | --- |
| Private aliases | Name individual live windows without modifying their real title |
| Cross-desktop focus | Switch to the window's desktop and restore it if minimized |
| Monitor-aware navigation | Identify monitors, filter windows and move them between displays |
| Recovery | Center a lost window on the cursor's monitor, including negative screen coordinates |
| Favorites and groups | Prioritize important windows and find related work |
| Context actions | Preview, restore, minimize, maximize, move, toggle topmost, close and launch a supported new window |

## Installation

1. Download the ZIP from [Releases](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases)
2. Open Flow Launcher settings, then Plugins and the plugin directory
3. Extract the archive into a single new Window Focus plugin folder, with `plugin.json` and the DLL at its root
4. Restart Flow Launcher and search using `wf`

Requires Windows 10 version 2004 or newer (or Windows 11), x64, and a Flow Launcher version supporting .NET 7 plugins and plugin API 4.5.0. No administrator access, browser extension or external background process is required.

## Quick start

| Search | Result |
| --- | --- |
| `wf` | All open windows |
| `wf chrome` | Chrome windows |
| `wf sub router` | Search alias or original title |
| `wf named` | Named windows |
| `wf favorites` | Favorites |
| `wf chrome m2 d3` | Chrome on monitor 2, desktop 3 |
| `wf group:dev` | Windows in matching groups |
| `wf lost` | Off-screen windows |
| `wf minimized` | Minimized windows |
| `wf current` | Current virtual desktop |
| `wf last` | Previous active application window |
| `wf recover all` | Recover lost, non-minimized windows on the current desktop after confirmation |
| `wf new chrome` | New window of a supported installed or running browser |
| `wf diagnostics` | Local monitor and window diagnostics |

Press Enter to focus a result. Right-click a result to name it, set a group, move or recover it, or use another window action.

### Focus vs bring vs recover

- **Focus** switches to the existing window's desktop and activates it, without moving it
- **Bring here** moves the window onto the current desktop and centers it on the monitor under the cursor
- **Recover** restores the window and centers it on the selected monitor without intentionally changing its virtual desktop

Monitor 1 is the primary display; other monitors are ordered by screen coordinates. You can give monitors custom names in the plugin settings. Monitor names are associated with Windows display device identifiers, which may change after hardware reconnection.

## Privacy and identity

Aliases, groups and favorites are local to the plugin. A random marker stored as a Win32 window property, combined with the handle, thread, process and process start time, distinguishes windows even when their titles change. Alias associations survive a Flow Launcher restart while the original window remains alive. They do not automatically follow a different window after an application or Windows restart. Elevated windows may reject identity markers or operations.

Portable settings export excludes live window identities and aliases; monitor names and search preferences can be imported. No telemetry or network access is implemented.

## Limitations

Windows controls foreground activation and desktop switching. If the requested operation is blocked, Window Focus reports the failure instead of silently claiming success. Some elevated, protected, special-purpose and cloaked windows cannot be controlled; virtual desktop support depends on the Windows build and the desktop library. Live previews can be blank for minimized or protected applications. New-window support is limited to known applications found among running windows or Windows App Paths; individual applications may handle new-window requests differently.

## Build from source

```powershell
dotnet run --project tests/WindowFocus.Tests -c Release
dotnet publish src/WindowFocus/WindowFocus.csproj -c Release --self-contained false -o artifacts/WindowFocus
```

See [manual verification](docs/manual-verification.md) for the Windows integration test matrix.

## Credits

Inspired by [Window Walker](https://github.com/taooceros/Flow.Plugin.WindowWalker) and [Window Manager](https://github.com/Jack251970/Flow.Launcher.Plugin.WindowManager). Window Focus uses an independently implemented Win32 window registry and [Slions.VirtualDesktop](https://github.com/Slion/VirtualDesktop), derived from Grabacr07's VirtualDesktop project.
