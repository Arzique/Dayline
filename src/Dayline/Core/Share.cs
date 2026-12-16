using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Dayline
{
    // Sharing through a folder everyone in the group syncs (a shared OneDrive folder works): partner lists and a study
    // group. Each person's Dayline writes only its own file, "<name>.dayline-share.json", so two copies never fight
    // over one file; everyone reads the rest.
    //
    // A file holds the lists you chose to share (with their items), the shared items you ticked that someone else added,
    // and, while a focus round runs, what you're studying and until when.
    public sealed class SharePeer
    {
        public string Id = "", Name = "";
        public DateTime Updated;
        public readonly Dictionary<string, List<DueItem>> Lists = new Dictionary<string, List<DueItem>>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Ticked = new HashSet<string>(StringComparer.Ordinal);       // keys of others' items this person ticked
        public string Studying = "";
        public DateTime? StudyingUntil;
        public readonly List<Tuple<string, DateTime, DateTime>> StudyBlocks = new List<Tuple<string, DateTime, DateTime>>();   // today's planned study

        public bool StudyingNow(DateTime now) { return StudyingUntil.HasValue && StudyingUntil.Value > now && Updated > now.AddHours(-3); }
    }

    public static class Share
    {
        public const string Suffix = ".dayline-share.json";

        // A file name from the person's name: letters and digits only, so every system accepts it.
        public static string FileId(string name)
        {
            string id = new string((name ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            return id.Length > 0 ? id : "me";
        }

        public static string Write(SharePeer me)
        {
            var lists = new Dictionary<string, object>();
            foreach (var kv in me.Lists)
                lists[kv.Key] = kv.Value.Select(i => (object)new Dictionary<string, object>
                {
                    { "key", i.Key }, { "title", i.Title }, { "done", i.Done },
                    { "due", i.Due.HasValue ? i.Due.Value.ToString(i.DateOnly ? "yyyy-MM-dd" : "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) : "" }
                }).ToList();
            var root = new Dictionary<string, object>
            {
                { "app", "Dayline" }, { "version", 1 }, { "id", me.Id }, { "name", me.Name },
                { "updated", me.Updated.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) },
                { "lists", lists }, { "ticked", me.Ticked.OrderBy(k => k, StringComparer.Ordinal).ToList() },
                { "studying", me.Studying ?? "" },
                { "until", me.StudyingUntil.HasValue ? me.StudyingUntil.Value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : "" },
                { "blocks", me.StudyBlocks.Select(b => (object)new Dictionary<string, object> {
                    { "title", b.Item1 }, { "start", b.Item2.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) }, { "end", b.Item3.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture) } }).ToList() }
            };
            return Json.Write(root);
        }

        public static SharePeer Parse(string json)
        {
            object root = Json.Parse(json);
            if (Json.Str(root, "app") != "Dayline") return null;
            var p = new SharePeer { Id = Json.Str(root, "id") ?? "", Name = Json.Str(root, "name") ?? "" };
            if (p.Id.Length == 0) return null;
            DateTime t;
            if (DateTime.TryParseExact(Json.Str(root, "updated") ?? "", "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) p.Updated = t;
            var lists = Json.Obj(Json.Get(root, "lists"));
            if (lists != null)
                foreach (var kv in lists)
                {
                    var items = new List<DueItem>();
                    foreach (object x in Json.Arr(kv.Value))
                    {
                        string key = Json.Str(x, "key"), title = Json.Str(x, "title");
                        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(title)) continue;
                        var item = new DueItem { Key = key, Title = title, Done = Json.True(x, "done"), Source = "Shared", Course = kv.Key, Kind = "task" };
                        string due = Json.Str(x, "due") ?? "";
                        DateTime d;
                        if (DateTime.TryParseExact(due, new[] { "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) { item.Due = d; item.DateOnly = due.Length == 10; }
                        items.Add(item);
                    }
                    p.Lists[kv.Key] = items;
                }
            foreach (object k in Json.Arr(Json.Get(root, "ticked"))) if (k is string) p.Ticked.Add((string)k);
            p.Studying = Json.Str(root, "studying") ?? "";
            if (DateTime.TryParseExact(Json.Str(root, "until") ?? "", "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) p.StudyingUntil = t;
            foreach (object b in Json.Arr(Json.Get(root, "blocks")))
            {
                DateTime a, e;
                if (DateTime.TryParseExact(Json.Str(b, "start") ?? "", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out a)
                    && DateTime.TryParseExact(Json.Str(b, "end") ?? "", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out e))
                    p.StudyBlocks.Add(Tuple.Create(Json.Str(b, "title") ?? "Study", a, e));
            }
            return p;
        }

        // Everyone else in the folder. A file that's half-synced or unreadable is skipped until next time.
        public static List<SharePeer> ReadOthers(string folder, string myId)
        {
            var list = new List<SharePeer>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
            foreach (string f in Directory.GetFiles(folder, "*" + Suffix))
            {
                try
                {
                    SharePeer p = Parse(File.ReadAllText(f));
                    if (p != null && p.Id != myId && !list.Any(x => x.Id == p.Id)) list.Add(p);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Saves through a temporary file, so a sync client never uploads half a file.
        public static void Save(string folder, SharePeer me)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            string path = Path.Combine(folder, me.Id + Suffix), temp = path + ".tmp";
            string text = Write(me);
            try { if (File.Exists(path) && File.ReadAllText(path) == text) return; }
            catch (IOException) { }
            File.WriteAllText(temp, text);
            File.Move(temp, path, true);
        }

        // Others' items on the lists you share, ticked if anyone in the group ticked them; plus whether each of your own
        // items was ticked by someone else (so it can be marked done here too).
        public static List<DueItem> SharedItems(IEnumerable<SharePeer> others, IEnumerable<string> myLists, ISet<string> iTicked)
        {
            var lists = new HashSet<string>(myLists, StringComparer.OrdinalIgnoreCase);
            var peers = others.ToList();
            var items = new List<DueItem>();
            foreach (SharePeer p in peers)
                foreach (var kv in p.Lists.Where(l => lists.Contains(l.Key)))
                    foreach (DueItem i in kv.Value)
                    {
                        var copy = new DueItem { Key = "share:" + p.Id + ":" + i.Key, Title = i.Title, Source = "Shared", Course = kv.Key, Kind = "task", Due = i.Due, DateOnly = i.DateOnly, Url = null };
                        copy.Done = i.Done || iTicked.Contains(copy.Key) || peers.Any(q => q.Ticked.Contains(copy.Key));
                        copy.Status = "from:" + p.Name;
                        items.Add(copy);
                    }
            return items;
        }

        // Your items that someone else ticked: "share:<your id>:<key>" in their ticked list.
        public static HashSet<string> TickedByOthers(IEnumerable<SharePeer> others, string myId)
        {
            string prefix = "share:" + myId + ":";
            return new HashSet<string>(others.SelectMany(p => p.Ticked).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Select(k => k.Substring(prefix.Length)), StringComparer.Ordinal);
        }
    }
}
