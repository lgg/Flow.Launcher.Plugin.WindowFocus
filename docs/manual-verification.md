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

## Workspace physical-device checks

| Scenario | Expected behavior |
| --- | --- |
| Upgrade existing 1.x data | Backup exists, aliases/groups/favorites and preferences remain, closed profiles appear unavailable, repeated restart does not generate new IDs |
| Two presets sharing a profile | Rename once; both presets use the same profile. Rebind to the exact selected new window, not a same-title neighbor |
| One, two and four displays | Actual relative positions, portrait/ultrawide, taskbar work areas, negative coordinates; zoom/fit/pan; readable display headers, distinct disconnected displays and adaptive editor columns |
| Mixed DPI and display reconnect | Normalized geometry scales to current work area; stable IDs preserve mapping; ambiguous/offline monitors explicitly remap or skip |
| Workspace theme and scrolling | With the real Flow host in both themes, inspect the closed combo, its arrow and open popup, list backgrounds, wheel/track/thumb scrolling, keyboard navigation, context menus and tooltips in all five sections and dialogs. No white-on-white or dark-on-dark content. |
| Window context menu | Right-click an unselected row or live card: actions target that exact window; quick ignore removes it from normal inventory and search, Ignored restores it. A broader matching rule requires confirmation before removal. Restricted actions are disabled. |
| Workspace navigation | Workspace, Presets, Windows, Inbox and Ignored show different task-focused content. Advanced settings are collapsed initially; compact/light/dark modes retain essential actions. Draft Save and saved Apply are mutually exclusive primary actions |
| Grid/freeform | 1×1–5×5, proportions, merge/split, stack/swap, freeform drag/snap, numeric edit and keyboard alternatives; invalid or canceled changes preserve draft |
| Draft lifecycle | Close/reopen/restart restores draft. Save and discard are distinct; Save never moves live windows |
| Apply/Undo | Preview counts and partial reasons; no activation except chosen focus; minimized/maximized and z-order restoration where supported; cancel stops remaining work |
| Outside policies | Keep leaves unassigned windows unchanged; Minimize/Relocate affect only verified eligible profiles |
| Ignore rules | All four scopes, preview/edit/disable/remove; ignored windows never moved by layout or outside policy; restoring a rule recovers eligibility |
| Inbox | Acknowledge reviewed windows; new windows are not marked merely by discovery; ambiguous candidates require user selection |
| Stacks | Members share the zone, inactive windows remain underneath; Next/Prev raises only eligible member; incompatible always-on-top state reports a limitation |
| Late windows | Manual attaches no extra hooks; Confirm produces Inbox suggestion; Automatic only acts on exact assigned bindings without activation. Draft editing pauses late processing |
| Missing desktop library | Normal discovery and Workspace work through documented desktop membership; unavailable membership skips movement |
| Accessibility | Keyboard assignment, selection, editing, controls and screen-reader labels; light/dark/high-contrast; test with theme switch and real DPI |
| Release ZIP | Update through ghpm and manual install; plugin.json at archive root, version matches the release and assembly, checksum matches, host SDK not bundled |

Release gate: core tests, package build and extracted installed-package tests must pass. The master publication job accepts only the ZIP from a successful validation of the identical Git tree. Physical mixed-DPI displays, hardware topology changes, actual installed Flow Launcher and Windows 10/11 interactive behavior must be recorded separately; this guide is not evidence that they have been tested.
