# Bible toolkit ↔ Dayline sync

Dayline already knows how to talk to the Bible toolkit. The toolkit only needs to write one file and read one file in a shared folder. This works the same way Lyceum shares data with Dayline.

## The folder

Create a folder named `Bible Toolkit Sync` in either of these places:

- `.storage/Bible Toolkit Sync` inside the Apps-Games OneDrive folder (where `Lyceum Sync` lives). This is the recommended spot.
- `Bible Toolkit Sync` anywhere within three folders of OneDrive, your user folder or Documents.

Dayline looks for the folder every 5 minutes, so it connects without any setup once the folder exists. In Dayline, go to Settings, then Bible toolkit, to turn this off.

## What the toolkit writes: `dayline.json`

```json
{
  "version": 1,
  "updated": "2026-12-16T07:00:00",
  "plan": { "name": "Bible in a year", "today": "Genesis 1-3", "behind": 2 },
  "verse": { "ref": "Ps 119:105", "text": "Your word is a lamp to my feet" },
  "items": [
    { "id": "read-2026-12-16", "title": "Read Genesis 1-3", "due": "2026-12-16", "kind": "reading", "minutes": 15 },
    { "id": "mem-ps119-105", "title": "Review Ps 119:105", "due": "2026-12-16", "time": "21:00", "kind": "memory", "done": false },
    { "id": "pray-mom", "title": "Pray for Mom's surgery", "due": "2026-12-16", "kind": "prayer", "url": "https://example.invalid/optional-link" }
  ]
}
```

| Field | Required | Meaning |
|---|---|---|
| `items[].id` | yes | A stable id. Dayline stores it as `bible:<id>`. |
| `items[].title` | yes | The text shown in Dayline. |
| `items[].due` | no | The day it's due, written `yyyy-MM-dd`. |
| `items[].time` | no | The time it's due, written `HH:mm` in 24-hour time. |
| `items[].kind` | no | `reading`, `memory`, `prayer`, `study` or `task`. The default is `reading`. |
| `items[].minutes` | no | How long it takes. Dayline's fit check uses this. |
| `items[].done` | no | `true` when it's already done in the toolkit. |
| `items[].url` | no | A link for Dayline's Open button. |
| `plan.name` | no | Shown as the item's group, the way a course name is shown. |
| `plan.today` | no | Shown on Dayline's settings page. |
| `plan.behind` | no | The number of readings missed. Saved for a future catch-up feature. |
| `verse` | no | Saved for a future verse-of-the-day line. |

Write the file in one step: write a temp file, then rename it over the old one. That way Dayline never reads half a file. If the file isn't valid JSON, Dayline's sync line says "The Bible toolkit didn't sync" and shows a button to its settings.

Dayline treats these items as life, not school. The School filter, study blocks and on-time stats leave them out.

## What Dayline writes: `from-dayline.json`

```json
{ "version": 1, "updated": "2026-12-16T21:04:10", "done": ["read-2026-12-16", "mem-ps119-105"] }
```

`done` lists every toolkit id ticked off in Dayline. The toolkit should mark those items done, then leave them out of `dayline.json` or write them with `"done": true`. Unticking an item in Dayline removes its id from the list.
