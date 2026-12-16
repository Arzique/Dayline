# Dayline UI handoff: themes and screens

The source canvas is "Dayline UI directions": https://claude.ai/code/artifact/322090f6-41bd-4640-93a2-a01d01ddd8e1
Every board's HTML is in `/mnt/project-files/design/boards/`. Treat it as the visual reference and copy its exact values.

## Rules for every theme
- Each theme has ONE accent. Use it only for (1) the event happening now and (2) the "leave by" time. "Leave by" is Dayline's signature, so give it the same treatment everywhere.
- Free time stays quiet: muted text, or a dashed hairline block. Do not use green and do not use italics.
- Other events are neutral blocks. The Day dial is the only theme with soft per-course tints, because there the courses are chart series.
- Font weights are 400 and 500 only. No italics. Spacing uses a 4 px grid. Borders are hairlines (the text color at 8 to 12% opacity). No glass, glows or gradient backgrounds.
- Times use tabular figures. Labels are in sentence case.
- Every widget has a full view and a collapsed view that shows only now and next, with leave-by.

## Widget themes (all eight ship, and the user picks one)
| Theme | Surface / text | Accent (now + leave-by) | Fonts (Windows built-in) | Collapsed view |
|---|---|---|---|---|
| Notebook | paper #F4F7FB, ruled #CFDCEC every 32 px, red margin #C8414B, ink #1F2F57 | highlighter #F7E474 behind now, red ink #C8414B for "now" and leave-by | Sitka Text; Ink Free for handwritten notes | two ruled lines |
| Departures | navy #13294B, rows #24406B, text #F4F6F8, muted #8DA2C0 | signal yellow #FFC72C | Bahnschrift | strip with a yellow "30m" block |
| Day dial | #F3F5F7 card, ring track #E1E6EB, text #1B1F24 | indigo #4C5BD4 (text #3F4CC0); courses #6E9A9A #B39566 #A88090 | Segoe UI Variable | pill with a progress ring |
| Lyceum | #17151F, blocks #24212F, text #ECEAF4 / #A19DB5 / #8E8AA3 | violet #a78bfa, light text #C9B8FF | Segoe UI Variable | card with a progress line |
| Index cards | cards #FBF8F1, red rule #D98C86, desk #6B655C, text #2A2622 | ribbon red #B3362F | Consolas | the top card only |
| Campus route | #FAFAF7, map #ECEEE7, buildings #C8D0C2, text #1E241E | route green #2F7D5B | Segoe UI Variable | card with a route glyph |
| Chalkboard | slate #263430, wood frame #5A4634, chalk #E9EDE6 / #A9B5AE | chalk yellow #F2D06B | Segoe Print for names, Segoe UI for times | small slate |
| Day strip | #F5F7FA, blocks #DDE3EC, text #111827 | cobalt #2B5FD9 (text #1E4FC0) | Segoe UI Variable | one 40 px bar docked to the screen edge |

## App screens (any theme can skin any screen)
1. **Sidebar app (Today):** nav 240 px wide, a time-scaled day timeline at 48 px per hour, Due soon, and the desktop widgets list.
2. **Desk board:** a two-page planner spread, tab nav on the right edge, and a widget shelf.
3. **Tray launcher:** opened with Ctrl+Alt+D from the tray. It has an add/find bar, tabs, the day board, and due items.
4. **Week planner:** a 7-day grid at 40 px per hour, a Day/Week/Month switch, Due this week, and free time per day.
5. **Courses:** a course list built from Canvas. The detail view shows Canvas assignments, an exam countdown, the linked Lyceum deck, and an "Add to gap" button.
6. **Study and focus:** a focus timer, today's study plan matched to free gaps, and the Lyceum decks that are due.
7. **First run:** steps to connect Google Calendar, Canvas (school URL and sign-in) and Lyceum (found locally, no login), with a live preview of tomorrow.
8. **Appearance settings:** a picker with all eight themes, plus app layout, light/dark, and widget background options.

The data on the boards (grades, office hours, exam times) is placeholder. Real values come from the Google, Canvas and Lyceum sync.
