# Dayline handoff (2026-12-16)

The app is now one Avalonia (.NET 10) codebase for Windows and Mac. The old WPF copy was removed; its history
is in git. Built exes and saved settings are not in the repo.

## Layout
- `src/Dayline/Core` calendar, due items, habits, Canvas/Lyceum/Bible/weather integrations, sharing (`Share.cs`).
- `src/Dayline/UI` app window (pages split across `AppWindow`, `AppScreens`, `AppWelcome`, `AppChrome`,
  `TodoPage`, `HabitsPage`, `ReviewPage`), widgets (`WidgetView`, `Widgets`), `Controller` (sync, timers).
- `src/Dayline/Platform` OS glue: opening links and Lyceum, photo text (Windows OCR / macOS Vision), updates.
- `tests/Dayline.Tests` engine tests (`dotnet run`, no test framework). `tools/previews.sh` renders every screen.
- Design rules: `docs/design/dayline-ui-handoff.md`.

## Releases
- `.github/workflows/release.yml`, run by hand. Version comes from `src/Dayline/Dayline.csproj`; it skips a
  version that already has a release. Assets: `Dayline-Windows-Setup.exe`, `Dayline-Mac-AppleSilicon.pkg`,
  `Dayline-Mac-Intel.pkg`, plus Velopack's update files that Settings > About reads.
- Not code-signed, so Windows SmartScreen and macOS Gatekeeper ask once (see README).

## Settings keys worth knowing
- Sharing: `share.folder`, `share.name`, `share.lists` (pipe-separated). Each computer writes
  `<name>.dayline-share.json` in the folder.
- Courses: `course.link.<name>` (auto/separate/Canvas key), `course.hide.<name>`.
- Updates: `update.auto`.

## Not done, on purpose
- Google Tasks sync and email capture: on hold (Sam). The Google Tasks code exists; its settings section is hidden.
- Windows Widgets board and PowerToys Command Palette: both need a signed MSIX package identity, which an
  unsigned GitHub release can't provide. Dayline's own desktop widgets and tray launcher cover the same use.
- Canvas still needs a test with a real access token.
