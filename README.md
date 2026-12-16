# Dayline

Your day on the desktop: Google Calendar, Canvas, Lyceum and your own to-dos in one native app with
desktop widgets. Windows and Mac, from one codebase (C#, .NET 10, Avalonia).

## Install

Download from the [latest release](https://github.com/Arzique/Dayline/releases/latest):

| Computer | File |
| --- | --- |
| Windows 10 or 11 | [Dayline-Windows-Setup.exe](https://github.com/Arzique/Dayline/releases/latest/download/Dayline-Windows-Setup.exe) |
| Mac with Apple silicon (M1 and later) | [Dayline-Mac-AppleSilicon.pkg](https://github.com/Arzique/Dayline/releases/latest/download/Dayline-Mac-AppleSilicon.pkg) |
| Mac with Intel | [Dayline-Mac-Intel.pkg](https://github.com/Arzique/Dayline/releases/latest/download/Dayline-Mac-Intel.pkg) |

**Windows:** run the setup. If SmartScreen says "Windows protected your PC", choose More info, then Run anyway
(the app isn't signed with a paid certificate). Dayline installs for you only, no admin needed.

**Mac:** open the .pkg. If macOS says it can't check it for malware, open System Settings, Privacy & Security,
scroll down and choose Open Anyway, then open the .pkg again.

## Updates

Dayline checks for a new version when it starts and tells you when one is ready. Open Settings, then About,
and choose Update now: it downloads, swaps itself in and restarts. Your settings, tasks and widgets carry over.
You can also choose Check for updates there at any time, or turn off the check at start.

## What it does

- Google Calendar through its private iCal address, with a day timeline, leave-by times and reminders.
- Canvas assignments and professor feedback, Lyceum decks and test prep, Bible reading plans.
- To-do lists, habits, routines, focus timer, spaced review, weekly review.
- Nine themes and three app layouts (Sidebar, Desk board, Tray launcher), plus desktop widgets.
- Photo capture: read a photo of a list or a syllabus into tasks (on the computer, nothing uploaded).
- Share lists and study status with a partner or study group through a folder you all sync, such as a shared
  OneDrive folder (Settings, Sharing).
- Browser add-on for Chrome and Edge in `browser-addon/`.

## Building

```
dotnet build src/Dayline -c Release
dotnet run --project tests/Dayline.Tests -c Release
bash tools/previews.sh src/Dayline/bin/Release/net10.0/Dayline.dll previews   # PNGs of every screen
```

Releases: bump `<Version>` in `src/Dayline/Dayline.csproj`, then run the **release** workflow
(Actions, release, Run workflow). It tests, packs with Velopack, smoke-tests each installer and publishes them
under the fixed names above.
