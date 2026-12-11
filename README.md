<div align="center">
  <img src="src/WindowFocus/Images/icon.png" width="100" alt="Window Focus logo">
  <h1>Window Focus</h1>
  <p><strong>Name windows, build workspaces, and switch layouts</strong></p>
  <p>A <a href="https://github.com/Flow-Launcher/Flow.Launcher">Flow Launcher</a> plugin for multi-monitor workspaces and virtual desktops.</p>
  <p>
    <a href="https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest/download/Flow.Launcher.Plugin.WindowFocus.zip"><img src="https://img.shields.io/badge/DOWNLOAD-2563eb?style=for-the-badge&logo=github&logoColor=white" alt="Download latest release"></a>
  </p>
  <p>
    <a href="https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest"><img src="https://img.shields.io/github/v/release/lgg/Flow.Launcher.Plugin.WindowFocus?color=2563eb" alt="Latest release"></a>
    <a href="https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/actions/workflows/release.yml"><img src="https://img.shields.io/github/actions/workflow/status/lgg/Flow.Launcher.Plugin.WindowFocus/release.yml?branch=master&amp;label=CI&amp;logo=github&amp;logoColor=white" alt="CI status"></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-2563eb" alt="MIT License"></a>
    <img src="https://img.shields.io/badge/Flow%20Launcher-2.1.4%2B-2563eb" alt="Flow Launcher 2.1.4 or later">
    <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078d4" alt="Windows 10 and 11">
  </p>
  <p>
    <a href="#features">Features</a> ·
    <a href="#commands">Commands</a> ·
    <a href="#installation">Installation</a> ·
    <a href="#usage">Usage</a> ·
    <a href="#workspaces">Workspaces</a> ·
    <a href="#development">Development</a>
  </p>
</div>

---

<div align="center">
  <p><strong>Quick installation</strong></p>
  <p>Open Flow Launcher, paste the command below and select the install result.</p>
</div>

```text
pm install https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest/download/Flow.Launcher.Plugin.WindowFocus.zip
```

<p align="center">For easier installation and updates, we recommend <a href="https://github.com/lgg/Flow.Launcher.Plugin.GitHubPluginManager">GitHub Plugin Manager</a>. With the manager installed, run:</p>

```text
ghpm install lgg/Flow.Launcher.Plugin.WindowFocus
```

---

<h2 align="center">Features</h2>

<table width="100%">
  <thead>
    <tr>
      <th width="300">Feature</th>
      <th width="740">What you can do</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><strong>Workspace editor</strong></td>
      <td>Arrange windows on actual monitor layouts using grid or freeform zones and ordered stacks.</td>
    </tr>
    <tr>
      <td><strong>Layout presets</strong></td>
      <td>Save, duplicate, import, export and apply layouts; undo the last applied layout.</td>
    </tr>
    <tr>
      <td><strong>Window profiles</strong></td>
      <td>Keep private names, favorites, groups and durable profiles; review the Inbox, rebind windows and configure ignore rules.</td>
    </tr>
    <tr>
      <td><strong>Window search</strong></td>
      <td>Find windows by title, app, custom name, group, monitor or virtual desktop.</td>
    </tr>
    <tr>
      <td><strong>Window naming</strong></td>
      <td>Rename directly in Flow Launcher with resumable drafts, or use a themed dialog.</td>
    </tr>
    <tr>
      <td><strong>Window actions</strong></td>
      <td>Focus, restore, recover, move, center, preview, minimize, maximize, pin or close windows.</td>
    </tr>
    <tr>
      <td><strong>Virtual desktops</strong></td>
      <td>Search across desktops; optionally enable advanced switching and moving.</td>
    </tr>
    <tr>
      <td><strong>Monitor shortcuts</strong></td>
      <td>Name monitors, switch to the previous window and launch supported new windows.</td>
    </tr>
  </tbody>
</table>

---

<h2 align="center">Commands</h2>

<table width="100%">
  <thead>
    <tr>
      <th width="480">Query</th>
      <th width="560">Action</th>
    </tr>
  </thead>
  <tbody>
    <tr>
      <td><code>wf</code></td>
      <td>Open windows and a direct naming command</td>
    </tr>
    <tr>
      <td><code>wf rename</code> / <code>wf rename chrome</code></td>
      <td>Name a window; last active on the launcher monitor first</td>
    </tr>
    <tr>
      <td><code>wf chrome</code></td>
      <td>Search by app, title or alias</td>
    </tr>
    <tr>
      <td><code>wf "Project notes"</code></td>
      <td>Search for a phrase</td>
    </tr>
    <tr>
      <td><code>wf named</code> / <code>wf favorites</code></td>
      <td>Named / favorite windows</td>
    </tr>
    <tr>
      <td><code>wf chrome m2 d3</code></td>
      <td>Filter by monitor and desktop</td>
    </tr>
    <tr>
      <td><code>wf group:dev</code></td>
      <td>Filter by group</td>
    </tr>
    <tr>
      <td><code>wf lost</code> / <code>wf minimized</code></td>
      <td>Off-screen / minimized windows</td>
    </tr>
    <tr>
      <td><code>wf current</code></td>
      <td>Current desktop</td>
    </tr>
    <tr>
      <td><code>wf last</code></td>
      <td>Previous active window</td>
    </tr>
    <tr>
      <td><code>wf recover all</code></td>
      <td>Recover lost windows on the current desktop</td>
    </tr>
    <tr>
      <td><code>wf new chrome</code></td>
      <td>Open a supported new application window</td>
    </tr>
    <tr>
      <td><code>wf workspace</code></td>
      <td>Open the native workspace editor</td>
    </tr>
    <tr>
      <td><code>wf windows</code> / <code>wf inbox</code> / <code>wf unnamed</code></td>
      <td>Browse inventory and review new or unmatched windows</td>
    </tr>
    <tr>
      <td><code>wf ignored</code></td>
      <td>Manage ignore rules</td>
    </tr>
    <tr>
      <td><code>wf layouts</code> / <code>wf layout "Work"</code></td>
      <td>Select a saved layout and explicitly apply it</td>
    </tr>
    <tr>
      <td><code>wf capture</code></td>
      <td>Capture the current named-window arrangement as a draft</td>
    </tr>
    <tr>
      <td><code>wf undo</code></td>
      <td>Restore verified placements from the last Apply</td>
    </tr>
    <tr>
      <td><code>wf stack next</code> / <code>wf stack prev</code></td>
      <td>Raise another available member of an applied zone</td>
    </tr>
    <tr>
      <td><code>wf diagnostics</code></td>
      <td>Display local diagnostics</td>
    </tr>
  </tbody>
</table>

---

<h2 align="center">Installation</h2>

**Requirements:** Flow Launcher **2.1.4+**, Windows 10 (2004 or later) or Windows 11, x64.

1. Download the [latest plugin ZIP](https://github.com/lgg/Flow.Launcher.Plugin.WindowFocus/releases/latest/download/Flow.Launcher.Plugin.WindowFocus.zip).
2. Keep the ZIP intact and open Flow Launcher.
3. Enter `pm install` followed by the ZIP's local path, then select the install result. Restart Flow Launcher if prompted.
4. Enter `wf` to search.

For updates, use GitHub Plugin Manager or `pm update` with the new ZIP's local path. For manual extraction, close Flow Launcher first and ensure `plugin.json` is at the plugin directory root. Use the release ZIP, not the source archive.

Settings are stored in `%LOCALAPPDATA%\WindowFocus\settings.json`. Version 2.0 automatically migrates 1.x settings and keeps a `settings.json.v1.bak` backup.

---

<h2 align="center">Usage</h2>

### Find and switch windows

Open Flow Launcher and enter `wf` to list windows. Type a window title, app name or alias to narrow the results, then select the desired window and press **Enter** to focus it.

### Rename windows

1. Select a window, open Flow Launcher on that monitor and enter `wf rename`.
2. Select the desired window and enter a name after `wf edit name`.
3. Choose **Save name**, **Edit group** or **Cancel rename**. An empty name resets the alias.

You can also right-click a search result (default shortcut **Ctrl+O**) and select **Name / rename window**. A preserved rename query follows the last active window on that monitor. Use **Resume rename** to continue an unfinished draft; drafts survive hiding Flow, but not a launcher restart.

The separate light/dark rename dialog is available in plugin settings. Monitor 1 is the primary display.

### Window actions

- **Focus** — focus the window without rearranging the workspace.
- **Bring here** — center it on the cursor monitor; cross-desktop moves require advanced actions.
- **Recover** — restore and center it without changing virtual desktops.

---

<h2 align="center">Workspaces</h2>

### Create and apply a workspace layout

1. Name the windows using `wf rename`.
2. Open `wf workspace` and choose **New**, **Capture** or a saved layout.
3. In **Layout**, select a display or zone and drag a window from the list, or use **Assign selected window**. Configure a grid (up to 5×5), freeform zones or stacks. The **Live** view is read-only.
4. Select **Save preset** to save without moving windows. Use **Apply layout** (or `wf layout "Work"`) to arrange them; **Undo Apply** attempts to restore their previous placements. Unassigned windows are left alone.
5. Manage presets, profiles and ignore rules in the editor. Review `wf inbox` for new, unnamed or unavailable windows; explicitly rebind closed profiles to the intended live window.

### Profiles and stacks

- Profiles survive closing a window. Similar titles or executable names do not automatically rebind them.
- Use `wf stack next` / `wf stack prev` to switch between placed stack members. Pending or displaced members require application or approval first.
- Late-window placement defaults to Manual; Automatic or Confirm is enabled separately per preset.
- Preset exports omit live window handles, application paths and classes but retain aliases and groups.

### Safety and limitations

- No telemetry, browser extension or administrator rights required. Use normal, non-elevated Flow Launcher.
- Search does not poll in the background. Advanced cross-desktop actions use undocumented Windows shell interfaces and are off by default.
- Windows or applications may restrict resizing, activation or movement. Unverifiable monitor IDs require explicit remapping after topology changes. Layout undo expires after 24 hours.
- Use `wf diagnostics` for scan counts, latency and desktop support. See [workspace architecture and migration](docs/workspace-architecture.md) for identity, binding and recovery details.

---

<h2 align="center">Development</h2>

**Requirements:** Windows and .NET 9 SDK.

```powershell
dotnet run --project tests/WindowFocus.Tests -c Release
dotnet publish src/WindowFocus/WindowFocus.csproj -c Release -o artifacts/WindowFocus
```

[Manual verification](docs/manual-verification.md) · [Workspace architecture](docs/workspace-architecture.md)

---

<h2 align="center">License</h2>

[MIT License](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)
