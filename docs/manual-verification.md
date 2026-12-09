# Windows integration verification

Run against Windows 10 22H2 and supported Windows 11 versions with Flow Launcher 2.1.4 or newer installed. Automated core, native HWND/settings, STA worker and isolated package loading tests do not substitute for these interactive tests.

| Scenario | Expected behavior |
| --- | --- |
| Fresh installation | Start Flow Launcher with the extracted release ZIP; `wf` lists windows without loading the private desktop library |
| Naming | `wf` exposes a naming command; right-click / Ctrl+O opens a menu with Name / rename window first; `wf rename chrome` enters inline naming on Enter |
| Fast naming across monitors | Click different windows on two monitors; invoke Flow on each monitor and verify its own last active eligible window is first in `wf rename`. A filter excludes nonmatching windows; closing or moving a window does not prioritize a stale target |
| Inline rename | Enter on a window opens `wf edit name`; type a name, optionally edit its group, and confirm Save. Before Save the old name is unchanged |
| Repeat naming without editing the command | Save a name, click another window, reopen Flow with `wf rename` preserved; the newly focused window is first and selected automatically. Repeat on another monitor |
| Resume draft | Type a name and immediately move focus away; reopen Flow and `wf rename`, resume the exact latest text. Cancel discards it; closing the target prevents saving |
| Theme and optional editor | Switch Flow between light and dark application themes; inspect the separate rename and monitor dialogs, preview, diagnostics, confirmations and settings. Text, inputs, buttons and backgrounds must remain readable; optional editor preselects the alias |
| Rapid search | Diagnostics scan count remains bounded; no window properties written by search or context menus |
| Two Chrome windows with identical titles | Assign different aliases; switch tabs and restart Flow; aliases remain attached to the original live windows |
| Identical titles and aliases | Both results have independent Flow history keys and target the correct window |
| Close one named window and open another | New window must not inherit the previous name |
| Four displays with different DPI and negative coordinates | Monitor numbering and filtering correct; moves and recovery use visible work areas |
| Disconnect a display with a window outside visible work area | Only off-screen windows appear under lost; recovery does not move healthy windows |
| Minimized and maximized windows | Focus restores minimized; transfer preserves maximized state where supported |
| Window refuses a requested move | Report the placement failure; restore its prior minimized/maximized state where possible |
| Two virtual desktops | With advanced actions off, search lists eligible windows across desktops without invoking private COM. With explicit opt-in, test focus and move operations on a supported build; disable immediately if unstable |
| Elevated window | Marker/activation failure is surfaced; no elevation prompt or unsafe automatic reassignment |
| Close action | Confirmation before WM_CLOSE; unsaved document prompts remain under application control |
| Preview | Live thumbnail for visible window; fallback message if unavailable; no leaked thumbnail after close |
| Restart Flow | Preferences persist; no orphan hooks; previously closed windows do not appear |
| Export/import | Monitor aliases and options round-trip without exporting window identities |
| Bulk recovery confirmation | A window moved back on-screen while confirmation is open is not moved again |
| Slow or unresponsive application | During a move or focus attempt Flow Launcher remains responsive; errors are reported without terminating the plugin |
| Open a rename or preview dialog | Native discovery remains available; closing or canceling the dialog does not leave the worker blocked |
| Cancel bulk recovery | No window is moved and the launcher stays open |
| Import monitor names | Open settings refreshes monitor labels immediately |
| Rename or favorite a window | Refresh the current query, preserve selection where possible, and never replace the query with an earlier one |
| New application window | A result remains usable if its source window closes but the supported executable is still installed |
| Rapid query changes | Obsolete scans are canceled and the latest query returns correct results |
| Search latency | Rapid typing with at least 30 windows; no stale results after cache refresh |
| Malformed settings | Original is preserved on next successful write, and error is displayed |

Release gate: core tests, package build and isolated installed-package dependency tests must pass. Record actual interactive verification separately; do not mark it as passed without testing.
