# Windows integration verification

Run against Windows 10 22H2 and supported Windows 11 versions with Flow Launcher 2.1.4 or newer installed. Automated core, native HWND/settings, STA worker and isolated package loading tests do not substitute for these interactive tests.

| Scenario | Expected behavior |
| --- | --- |
| Fresh installation | Start Flow Launcher with the extracted release ZIP; `wf` lists windows and `wf diagnostics` reports desktop discovery without assembly load errors |
| Two Chrome windows with identical titles | Assign different aliases; switch tabs and restart Flow; aliases remain attached to the original live windows |
| Identical titles and aliases | Both results have independent Flow history keys and target the correct window |
| Close one named window and open another | New window must not inherit the previous name |
| Four displays with different DPI and negative coordinates | Monitor numbering and filtering correct; moves and recovery use visible work areas |
| Disconnect a display with a window outside visible work area | Only off-screen windows appear under lost; recovery does not move healthy windows |
| Minimized and maximized windows | Focus restores minimized; transfer preserves maximized state where supported |
| Window refuses a requested move | Report the placement failure; restore its prior minimized/maximized state where possible |
| Two virtual desktops | Focus changes desktop without moving the window; bring here changes desktop explicitly; move to desktop does not switch the active desktop |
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
