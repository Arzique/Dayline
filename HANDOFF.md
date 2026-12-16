# Dayline handoff (2026-12-16)

The build moved from Sam's PC (Remote Control) to a cloud thread. This branch holds the
source as it was in `OneDrive/Apps-Games` when `Dayline-new.exe` was last built.
Built exes, the other apps' source archives in `src/*/`, and any saved settings are not included.

## Building
- Windows: `.\build.ps1` uses the .NET Framework 4 `csc.exe` that ships with Windows (C#/WPF, no installs).
  `.\build.ps1 -Test` builds and runs the calendar and due-date engine tests.
- Design rules: `docs/design/dayline-ui-handoff.md`.

## Done
- Google Calendar (iCal address) sync, day agenda widget with collapsed view, leave-by time.
- Full app with Sidebar layout, Desk board, Tray launcher (Ctrl+Alt+D), Week, Courses, Study and focus, first run, settings.
- 9 themes selectable, widgets launched from the app.
- Personal to-dos with lists and add-to-list, habits, routines, weekly review, free-time menu.
- Canvas due items (needs a real token test), Lyceum sync through `.storage/Lyceum Sync`, Bible toolkit sync (`docs/bible-toolkit-sync.md`).
- Photo capture (Windows OCR reads text into tasks).
- Browser add-on for Chrome and Edge (`browser-addon/`), tested in Edge.
- Google Tasks code exists but is on hold, as is email capture.

## In progress when the PC thread stopped
- Shared OneDrive folder: study together and partner lists.
- Packaging: Windows Widgets board and PowerToys Command Palette (not started).

## Still to do
1. Sam's fixes from testing:
   - Rework the Desk board and Tray launcher layouts.
   - Show a real Day dial.
   - Let calendar items expand and be edited.
   - Settings starts midway down and jumps back down after each click (theme, layout).
   - Link Lyceum courses to Canvas courses, and choose which courses show.
   - Scale the UI properly when full screen.
   - Adjustable focus timer length.
   - A small form (name, description, how often) for adding habits and items, alongside plain-language entry.
   - To-do popout menu is too transparent.
   - Cleaner, more substantial widgets.
   - Weather icons and city search with suggestions.
2. Sync study parts of Lyceum tests into Dayline; clicking a Lyceum, Canvas or Google Calendar item opens that item.
3. Mac version (launch on Windows and Mac together).
4. Final UI passover so the app feels smooth.
5. Full review for bugs and inefficiencies, fix, repeat until clean.
6. Release on GitHub like Lyceum, with easy in-app updating.
