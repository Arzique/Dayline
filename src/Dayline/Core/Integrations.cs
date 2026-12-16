using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Text.Json;

namespace Dayline
{
    static class Json
    {
        // Plain objects, like the old JavaScriptSerializer gave: Dictionary<string, object>, object[], string, bool, int/long/decimal, null.
        public static object Parse(string text)
        {
            using (JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64, AllowTrailingCommas = true }))
                return Plain(doc.RootElement);
        }

        static object Plain(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var d = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject()) d[p.Name] = Plain(p.Value);
                    return d;
                case JsonValueKind.Array: return e.EnumerateArray().Select(Plain).ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number:
                    int i; long l; decimal m;
                    if (e.TryGetInt32(out i)) return i;
                    if (e.TryGetInt64(out l)) return l;
                    if (e.TryGetDecimal(out m)) return m;
                    return e.GetDouble();
                default: return null;
            }
        }

        public static string Write(object value) { return JsonSerializer.Serialize(value); }

        public static IDictionary<string, object> Obj(object o) { return o as IDictionary<string, object>; }

        public static IEnumerable<object> Arr(object o)
        {
            var a = o as IEnumerable;
            if (a == null || o is string || o is IDictionary) return Enumerable.Empty<object>();
            return a.Cast<object>();
        }

        public static object Get(object o, string key)
        {
            var d = Obj(o);
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        public static string Str(object o, string key)
        {
            object v = Get(o, key);
            return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static bool True(object o, string key)
        {
            object v = Get(o, key);
            return v is bool && (bool)v;
        }
    }

    // ---------------------------------------------------------------- Canvas LMS

    public sealed class CanvasCourse
    {
        public long Id;
        public string Name = "", Code = "";
    }

    public sealed class CanvasException : Exception
    {
        public CanvasException(string message) : base(message) { }
    }

    // Reads courses and upcoming work with a personal access token
    // (Canvas: Account > Settings > New access token). Dayline reads from Canvas, and writes only one thing: the "done" tick on planner items you check off.
    // Weather from Open-Meteo: free, no account or key. Only the town you type (to find it) and its
    // coordinates (for the forecast) are sent.
    public static class Weather
    {
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public sealed class Hour { public DateTime At; public int Rain; public double Temp; public int Code; }

        public sealed class Place { public string Label = ""; public double Lat, Lon; }

        // Towns matching what's typed so far, for suggestions under the box: "Hend" → Henderson, Tennessee, US; ...
        public static async Task<List<Place>> Search(string typed)
        {
            string name = (typed ?? "").Split(',')[0].Trim();
            if (name.Length < 2) return new List<Place>();
            string json = await Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=8&language=en&format=json&name=" + Uri.EscapeDataString(name));
            return ParsePlaces(json, typed);
        }

        public static List<Place> ParsePlaces(string json, string typed)
        {
            string region = (typed ?? "").Contains(",") ? typed.Substring(typed.IndexOf(',') + 1).Trim().ToLowerInvariant() : "";
            var list = new List<Place>();
            foreach (object r in Json.Arr(Json.Get(Json.Parse(json), "results")))
            {
                string admin = Json.Str(r, "admin1") ?? "", country = Json.Str(r, "country_code") ?? "";
                if (region.Length > 0 && !admin.ToLowerInvariant().StartsWith(region, StringComparison.Ordinal) && country.ToLowerInvariant() != region
                    && !(Json.Str(r, "country") ?? "").ToLowerInvariant().StartsWith(region, StringComparison.Ordinal)) continue;
                object lat = Json.Get(r, "latitude"), lon = Json.Get(r, "longitude");
                if (lat == null || lon == null) continue;
                string label = Json.Str(r, "name") + (admin.Length > 0 ? ", " + admin : "") + (country.Length > 0 && country != "US" ? ", " + country : "");
                if (list.Any(p => p.Label == label)) continue;
                list.Add(new Place { Label = label, Lat = Convert.ToDouble(lat, CultureInfo.InvariantCulture), Lon = Convert.ToDouble(lon, CultureInfo.InvariantCulture) });
            }
            return list;
        }

        // The hour that describes right now, or null when the forecast is for some other time.
        public static Hour Current(List<Hour> hours, DateTime now)
        {
            if (hours == null || hours.Count == 0) return null;
            Hour current = hours.Where(h => h.At <= now).OrderByDescending(h => h.At).FirstOrDefault() ?? hours[0];
            if (now - current.At > TimeSpan.FromHours(2) || current.At - now > TimeSpan.FromHours(1)) return null;
            return current;
        }

        // "Searcy" or "Searcy, AR" → name, latitude, longitude.
        public static async Task<Tuple<string, double, double>> Find(string town)
        {
            string name = town.Split(',')[0].Trim();
            string json = await Http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=5&language=en&format=json&name=" + Uri.EscapeDataString(name));
            string region = town.Contains(",") ? town.Substring(town.IndexOf(',') + 1).Trim().ToLowerInvariant() : "";
            var results = Json.Arr(Json.Get(Json.Parse(json), "results")).ToList();
            object pick = results.FirstOrDefault(r => region.Length > 0 && ((Json.Str(r, "admin1") ?? "").ToLowerInvariant().StartsWith(region, StringComparison.Ordinal) || (Json.Str(r, "country_code") ?? "").ToLowerInvariant() == region))
                ?? results.FirstOrDefault();
            if (pick == null) return null;
            string label = Json.Str(pick, "name") + (Json.Str(pick, "admin1") != null ? ", " + Json.Str(pick, "admin1") : "");
            return Tuple.Create(label, Convert.ToDouble(Json.Get(pick, "latitude"), CultureInfo.InvariantCulture), Convert.ToDouble(Json.Get(pick, "longitude"), CultureInfo.InvariantCulture));
        }

        public static async Task<List<Hour>> Forecast(double lat, double lon, bool fahrenheit)
        {
            string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString("0.###", CultureInfo.InvariantCulture) + "&longitude=" + lon.ToString("0.###", CultureInfo.InvariantCulture)
                + "&hourly=temperature_2m,precipitation_probability,weather_code&forecast_days=2&timezone=auto" + (fahrenheit ? "&temperature_unit=fahrenheit" : "");
            return ParseHours(await Http.GetStringAsync(url));
        }

        public static List<Hour> ParseHours(string json)
        {
            object hourly = Json.Get(Json.Parse(json), "hourly");
            var times = Json.Arr(Json.Get(hourly, "time")).Select(t => t as string).ToList();
            var temps = Json.Arr(Json.Get(hourly, "temperature_2m")).ToList();
            var rain = Json.Arr(Json.Get(hourly, "precipitation_probability")).ToList();
            var codes = Json.Arr(Json.Get(hourly, "weather_code")).ToList();
            var list = new List<Hour>();
            for (int i = 0; i < times.Count; i++)
            {
                DateTime at;
                if (!DateTime.TryParseExact(times[i] ?? "", "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)) continue;
                list.Add(new Hour
                {
                    At = at,
                    Temp = i < temps.Count && temps[i] != null ? Convert.ToDouble(temps[i], CultureInfo.InvariantCulture) : 0,
                    Rain = i < rain.Count && rain[i] != null ? Convert.ToInt32(rain[i], CultureInfo.InvariantCulture) : 0,
                    Code = i < codes.Count && codes[i] != null ? Convert.ToInt32(codes[i], CultureInfo.InvariantCulture) : 0
                });
            }
            return list;
        }

        // WMO weather codes in a word or two.
        public static string Word(int code)
        {
            if (code == 0) return "Clear";
            if (code <= 2) return "Partly cloudy";
            if (code == 3) return "Cloudy";
            if (code == 45 || code == 48) return "Fog";
            if (code >= 51 && code <= 57) return "Drizzle";
            if (code >= 61 && code <= 67 || code >= 80 && code <= 82) return "Rain";
            if (code >= 71 && code <= 77 || code == 85 || code == 86) return "Snow";
            if (code >= 95) return "Storms";
            return "";
        }

        // One line for the widget: "52°, partly cloudy. Rain likely around 3 PM, bring an umbrella to Physics."
        public static string Line(List<Hour> hours, IEnumerable<CalEvent> today, DateTime now)
        {
            if (hours == null || hours.Count == 0) return null;
            Hour current = hours.Where(h => h.At <= now).OrderByDescending(h => h.At).FirstOrDefault() ?? hours[0];
            if (now - current.At > TimeSpan.FromHours(2) || current.At - now > TimeSpan.FromHours(1)) return null;      // a forecast for another day says nothing
            string word = Word(current.Code);
            string line = Math.Round(current.Temp).ToString(CultureInfo.CurrentCulture) + "°" + (word.Length > 0 ? ", " + word.ToLowerInvariant() : "");
            Hour wet = hours.Where(h => h.At > now && h.At.Date == now.Date && h.At.Hour <= 22 && h.Rain >= 50).OrderBy(h => h.At).FirstOrDefault();
            if (wet != null)
            {
                bool snow = Word(wet.Code) == "Snow";
                line += ". " + (snow ? "Snow" : "Rain") + " likely around " + Fmt.Time(wet.At);
                CalEvent walk = today.Where(e => !e.AllDay && e.BlockKey == null && e.Location.Length > 0 && !e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    && e.Start >= wet.At.AddMinutes(-60) && e.Start <= wet.At.AddMinutes(90)).OrderBy(e => e.Start).FirstOrDefault();
                if (walk != null && !snow) line += ", bring an umbrella to " + walk.Title;
            }
            return line + ".";
        }
    }

    public static class CanvasLms
    {
        static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
        { Timeout = TimeSpan.FromSeconds(30) };

        // "fhu.instructure.com", "https://canvas.school.edu/courses/12" → "https://fhu.instructure.com"
        public static string NormalizeSite(string input, out string error)
        {
            error = null;
            string s = (input ?? "").Trim().TrimEnd('/');
            if (s.Length == 0) { error = "Enter your school's Canvas address, like school.instructure.com."; return null; }
            if (!s.Contains("://")) s = "https://" + s;
            Uri uri;
            bool ok = Uri.TryCreate(s, UriKind.Absolute, out uri)
                && (uri.IsLoopback || (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Contains(".")));
            if (!ok) { error = "That isn't a Canvas address. It looks like school.instructure.com."; return null; }
            return uri.GetLeftPart(UriPartial.Authority);
        }

        public static List<CanvasCourse> ParseCourses(string json)
        {
            var list = new List<CanvasCourse>();
            foreach (object c in Json.Arr(Json.Parse(json)))
            {
                if (Json.Get(c, "access_restricted_by_date") != null && Json.True(c, "access_restricted_by_date")) continue;
                string name = Json.Str(c, "name");
                if (string.IsNullOrEmpty(name)) continue;
                long id;
                long.TryParse(Json.Str(c, "id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
                list.Add(new CanvasCourse { Id = id, Name = name, Code = Json.Str(c, "course_code") ?? "" });
            }
            return list;
        }

        // Planner items: assignments, quizzes, discussions and calendar events with a date.
        public static List<DueItem> ParsePlanner(string json, string site, IList<CanvasCourse> courses)
        {
            var byId = courses.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
            var items = new List<DueItem>();
            foreach (object p in Json.Arr(Json.Parse(json)))
            {
                string type = Json.Str(p, "plannable_type") ?? "";
                if (type == "announcement" || type == "wiki_page") continue;
                object plannable = Json.Get(p, "plannable");
                string title = Json.Str(plannable, "title") ?? Json.Str(plannable, "name");
                if (string.IsNullOrEmpty(title)) continue;
                string when = Json.Str(plannable, "due_at") ?? Json.Str(p, "plannable_date") ?? Json.Str(plannable, "todo_date");
                DateTime due;
                if (when == null || !DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out due)) continue;
                due = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(due, DateTimeKind.Utc), Zones.Local);

                long courseId;
                long.TryParse(Json.Str(p, "course_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out courseId);
                CanvasCourse course;
                string courseName = byId.TryGetValue(courseId, out course) ? (course.Code.Length > 0 ? course.Code : course.Name) : (Json.Str(p, "context_name") ?? "");

                object subs = Json.Get(p, "submissions");
                object over = Json.Get(p, "planner_override");
                bool done = Json.True(subs, "submitted") || Json.True(subs, "excused") || Json.True(subs, "graded")
                    || Json.True(over, "marked_complete");
                if (Json.True(over, "dismissed")) continue;
                var flags = new List<string>();
                foreach (string f in new[] { "missing", "late", "graded", "excused" }) if (Json.True(subs, f)) flags.Add(f);
                if (Json.True(subs, "with_feedback") || Json.True(subs, "has_feedback")) flags.Add("feedback");
                long overrideId;
                long.TryParse(Json.Str(over, "id") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out overrideId);

                string url = Json.Str(p, "html_url");
                if (url != null && url.StartsWith("/", StringComparison.Ordinal)) url = site + url;

                items.Add(new DueItem
                {
                    Key = "canvas:" + type + ":" + (Json.Str(p, "plannable_id") ?? title),
                    Title = title,
                    Course = courseName,
                    Source = "Canvas",
                    Due = due,
                    Done = done,
                    Url = url,
                    Kind = type == "quiz" ? "quiz" : type == "calendar_event" ? "event" : "assignment",
                    Status = string.Join(",", flags),
                    PlannableType = type,
                    PlannableId = Json.Str(p, "plannable_id") ?? "",
                    OverrideId = overrideId
                });
            }
            return items;
        }

        public static async Task<List<CanvasCourse>> Courses(string site, string token)
        {
            string json = await GetAll(site + "/api/v1/courses?enrollment_state=active&per_page=100", token);
            return ParseCourses(json);
        }

        public static async Task<List<DueItem>> Upcoming(string site, string token, IList<CanvasCourse> courses, DateTime now)
        {
            string from = now.Date.AddDays(-7).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            string to = now.Date.AddDays(30).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            string json = await GetAll(site + "/api/v1/planner/items?per_page=100&start_date=" + from + "&end_date=" + to, token);
            return ParsePlanner(json, site, courses);
        }

        // Ticks (or unticks) an item in Canvas's own planner through a planner override.
        // Returns the override's id so the next change updates it instead of making another.
        public static async Task<long> MarkComplete(string site, string token, DueItem item, bool done)
        {
            if (item.PlannableType.Length == 0 || item.PlannableId.Length == 0) return item.OverrideId;
            var form = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("marked_complete", done ? "true" : "false") };
            HttpRequestMessage req;
            if (item.OverrideId > 0)
                req = new HttpRequestMessage(HttpMethod.Put, site + "/api/v1/planner/overrides/" + item.OverrideId.ToString(CultureInfo.InvariantCulture));
            else
            {
                form.Add(new KeyValuePair<string, string>("plannable_type", item.PlannableType));
                form.Add(new KeyValuePair<string, string>("plannable_id", item.PlannableId));
                req = new HttpRequestMessage(HttpMethod.Post, site + "/api/v1/planner/overrides");
            }
            req.Content = new FormUrlEncodedContent(form);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            req.Headers.UserAgent.ParseAdd("Dayline/1.3");
            HttpResponseMessage res;
            try { res = await Http.SendAsync(req); }
            catch (HttpRequestException) { throw new CanvasException("Couldn't reach Canvas to mark it done there."); }
            catch (TaskCanceledException) { throw new CanvasException("Couldn't reach Canvas to mark it done there."); }
            using (res)
            {
                if (!res.IsSuccessStatusCode) throw new CanvasException("Canvas didn't accept the change (" + (int)res.StatusCode + "). It's ticked here only.");
                string body = await res.Content.ReadAsStringAsync();
                if (body.StartsWith("while(1);", StringComparison.Ordinal)) body = body.Substring(9);
                long id;
                try { object o = Json.Parse(body); if (long.TryParse(Json.Str(o, "id") ?? "", NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) return id; }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                return item.OverrideId;
            }
        }

        // Follows Link: rel="next" pages and joins the arrays.
        static async Task<string> GetAll(string url, string token)
        {
            var parts = new List<string>();
            for (int page = 0; url != null && page < 10; page++)
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                req.Headers.UserAgent.ParseAdd("Dayline/1.3");
                HttpResponseMessage res;
                try { res = await Http.SendAsync(req); }
                catch (HttpRequestException) { throw new CanvasException("Couldn't reach Canvas. Check your connection and try again."); }
                catch (TaskCanceledException) { throw new CanvasException("Couldn't reach Canvas. Check your connection and try again."); }
                using (res)
                {
                    int code = (int)res.StatusCode;
                    if (code == 401) throw new CanvasException("Canvas didn't accept that access token. Make a new one in Canvas under Account, Settings.");
                    if (code == 403) throw new CanvasException("Canvas refused access. Your school may not allow access tokens.");
                    if (code == 404) throw new CanvasException("No Canvas found at that address.");
                    if (!res.IsSuccessStatusCode) throw new CanvasException("Canvas returned an error (" + code + "). Try again in a bit.");
                    string body = await res.Content.ReadAsStringAsync();
                    if (body.StartsWith("while(1);", StringComparison.Ordinal)) body = body.Substring(9);
                    if (!body.TrimStart().StartsWith("[", StringComparison.Ordinal)) throw new CanvasException("That address opened a web page, not Canvas.");
                    parts.Add(body.Trim());
                    url = NextLink(res);
                }
            }
            if (parts.Count == 1) return parts[0];
            return "[" + string.Join(",", parts.Select(p => p.Substring(1, p.Length - 2)).Where(p => p.Trim().Length > 0)) + "]";
        }

        static string NextLink(HttpResponseMessage res)
        {
            IEnumerable<string> links;
            if (!res.Headers.TryGetValues("Link", out links)) return null;
            foreach (string header in links)
            {
                Match m = Regex.Match(header, "<([^>]+)>;\\s*rel=\"next\"");
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        // A Canvas calendar feed (Calendar > Calendar feed) is plain iCal and works without a token.
        public static bool IsCanvasFeed(string link)
        {
            return link.IndexOf("/feeds/calendars/", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // ---------------------------------------------------------------- Lyceum

    // Lyceum (the Calc/Physics/Statics/Chem study apps) syncs each subject to
    // "<folder>\.storage\Lyceum Sync\<profile>\<subject>.json". Dayline only reads those files.
    // The Bible toolkit (not built yet) and Dayline meet in a shared folder, the same way Lyceum does.
    // The toolkit writes "dayline.json"; Dayline writes "from-dayline.json" with what was ticked off here.
    // The full contract is in docs/bible-toolkit-sync.md.
    public static class BibleToolkit
    {
        public const string Source = "Bible";
        public const string InFile = "dayline.json", OutFile = "from-dayline.json";

        public sealed class Feed
        {
            public List<DueItem> Items = new List<DueItem>();
            public string Plan;            // "Bible in a year"
            public string Today;           // "Genesis 1-3"
            public int Behind;             // readings missed
            public string Verse;           // "Ps 119:105 · Your word is a lamp…"
            public DateTime? Updated;
        }

        static string cached;
        static DateTime cachedAt;

        // FindFolder walks folders; the app reads every few minutes, so it reuses the answer for ten.
        public static string FindFolderCached()
        {
            if (DateTime.Now - cachedAt > TimeSpan.FromMinutes(10) || (cached != null && !Directory.Exists(cached))) { cached = FindFolder(); cachedAt = DateTime.Now; }
            return cached;
        }

        public static string FindFolder()
        {
            foreach (string root in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" }.Select(Environment.GetEnvironmentVariable)
                .Concat(new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
                .Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string hit = Search(root, 3);
                if (hit != null) return hit;
            }
            return null;
        }

        static string Search(string dir, int depth)
        {
            try
            {
                foreach (string name in new[] { Path.Combine(".storage", "Bible Toolkit Sync"), "Bible Toolkit Sync" })
                {
                    string direct = Path.Combine(dir, name);
                    if (Directory.Exists(direct)) return direct;
                }
                if (depth == 0) return null;
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string n = Path.GetFileName(sub);
                    if (n.StartsWith(".", StringComparison.Ordinal) || n == "AppData" || n == "node_modules") continue;
                    string hit = Search(sub, depth - 1);
                    if (hit != null) return hit;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return null;
        }

        // Throws FormatException when the file is there but can't be read, so the sync line can say so.
        public static Feed Read(string folder)
        {
            var feed = new Feed();
            if (folder == null) return feed;
            string path = Path.Combine(folder, InFile);
            if (!File.Exists(path)) return feed;
            object o;
            try { o = Json.Parse(File.ReadAllText(path, Encoding.UTF8)); }
            catch (ArgumentException) { throw new FormatException("The Bible toolkit's dayline.json isn't valid JSON."); }
            catch (InvalidOperationException) { throw new FormatException("The Bible toolkit's dayline.json isn't valid JSON."); }
            return Parse(o);
        }

        public static Feed Parse(object o)
        {
            if (Json.Obj(o) == null) throw new FormatException("The Bible toolkit's dayline.json has an unexpected shape.");
            var feed = new Feed();
            DateTime when;
            if (DateTime.TryParse(Json.Str(o, "updated") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when)) feed.Updated = when;
            object plan = Json.Get(o, "plan");
            if (plan != null)
            {
                feed.Plan = Json.Str(plan, "name");
                feed.Today = Json.Str(plan, "today");
                object behind = Json.Get(plan, "behind");
                if (behind is int) feed.Behind = (int)behind;
            }
            object verse = Json.Get(o, "verse");
            if (verse != null && Json.Str(verse, "ref") != null) feed.Verse = Json.Str(verse, "ref") + (Json.Str(verse, "text") != null ? " · " + Json.Str(verse, "text") : "");
            foreach (object x in Json.Arr(Json.Get(o, "items")))
            {
                string id = Json.Str(x, "id"), title = Json.Str(x, "title");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(title)) continue;
                var item = new DueItem { Key = "bible:" + id, Title = title, Source = Source, Kind = Json.Str(x, "kind") ?? "reading", Course = feed.Plan ?? "Bible", Url = Json.Str(x, "url") };
                DateTime day;
                if (DateTime.TryParseExact(Json.Str(x, "due") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
                {
                    TimeSpan time;
                    string t = Json.Str(x, "time");
                    if (t != null && TimeSpan.TryParseExact(t, "hh\\:mm", CultureInfo.InvariantCulture, out time)) { item.Due = day + time; item.DateOnly = false; }
                    else { item.Due = day; item.DateOnly = true; }
                }
                object done = Json.Get(x, "done");
                item.Done = done is bool && (bool)done;
                object minutes = Json.Get(x, "minutes");
                if (minutes is int) item.Minutes = (int)minutes;
                feed.Items.Add(item);
            }
            return feed;
        }

        // What Dayline ticked off, so the toolkit can mark it read. Only keys from the toolkit are written.
        public static string Back(IEnumerable<string> doneKeys, DateTime now)
        {
            var ids = doneKeys.Where(k => k.StartsWith("bible:", StringComparison.Ordinal)).Select(k => k.Substring(6)).Distinct().OrderBy(k => k, StringComparer.Ordinal);
            return "{\"version\":1,\"updated\":\"" + now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "\",\"done\":["
                + string.Join(",", ids.Select(i => "\"" + i.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")) + "]}";
        }

        public static void WriteBack(string folder, IEnumerable<string> doneKeys, DateTime now)
        {
            if (folder == null || !Directory.Exists(folder)) return;
            string path = Path.Combine(folder, OutFile), temp = path + ".tmp";
            File.WriteAllText(temp, Back(doneKeys, now), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }
    }

    public static class Lyceum
    {
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "calcmaster", "Calculus" }, { "physicsmaster", "Physics" }, { "staticsmaster", "Statics" },
            { "chemmaster", "Chemistry" }, { "eulermaster", "Diff Eq" }
        };

        public static string SubjectName(string subject)
        {
            string n;
            if (Names.TryGetValue(subject, out n)) return n;
            string s = Regex.Replace(subject, "master$", "", RegexOptions.IgnoreCase);
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : subject;
        }

        // Looks in the usual places: OneDrive folders and the user profile, two levels deep.
        public static string FindFolder()
        {
            var roots = new List<string>();
            foreach (string v in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" })
            {
                string p = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(p) && !roots.Contains(p, StringComparer.OrdinalIgnoreCase)) roots.Add(p);
            }
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            foreach (string root in roots)
            {
                string hit = Search(root, 3);
                if (hit != null) return hit;
            }
            // no sync folder: the Lyceum app's own data folder on this PC still has lyceum-summary.json
            string local = LocalFolder();
            return local != null && File.Exists(Path.Combine(local, SummaryFile)) ? local : null;
        }

        // Lyceum's data folder on this computer (Windows %LOCALAPPDATA%\Lyceum, macOS ~/Library/Application Support/Lyceum, Linux ~/.local/share/Lyceum)
        public static string LocalFolder()
        {
            string d = DataFolder();
            return Directory.Exists(d) ? d : null;
        }

        // Where Lyceum should open for a Dayline item key, as "<subject>:<what>" for Lyceum's --open argument:
        // lyceum:<subject>:<course>:review:<day> → subject:review:<course>; lyceum:<subject>:test:<id> → subject:prepare:<id>;
        // lyceum:<subject>:assign:<id> → subject:test; anything else from Lyceum opens the subject.
        public static string OpenArg(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith("lyceum:", StringComparison.Ordinal)) return null;
            string[] p = key.Split(':');
            if (p.Length < 2 || !Regex.IsMatch(p[1], "^[a-z]+$")) return null;
            if (p.Length >= 4 && p[3] == "review" && Regex.IsMatch(p[2], "^[a-z0-9]+$")) return p[1] + ":review:" + p[2];
            if (p.Length >= 3 && p[2] == "review") return p[1] + ":review";
            if (p.Length >= 4 && p[2] == "test" && Regex.IsMatch(p[3], "^[A-Za-z0-9_-]+$")) return p[1] + ":prepare:" + p[3];
            if (p.Length >= 3 && p[2] == "assign") return p[1] + ":test";
            return p[1];
        }

        // ---- lyceum-summary.json (Lyceum 1.1.1 and later): courses you take, due cards per course, tests and assignments
        public const string SummaryFile = "lyceum-summary.json";

        public sealed class Summary
        {
            public DateTime UpdatedAt;
            public bool CoursesChosen;
            public List<SummaryCourse> Courses = new List<SummaryCourse>();
            public List<DueItem> Items = new List<DueItem>();
        }
        public sealed class SummaryCourse
        {
            public string Id = "", Name = "", Subject = "", App = "", AppId = "";
            public bool Taking = true;
            public int Due, Rated, Known;
            public int? Cards;
        }

        static int Int(object o, string key) { int n; return int.TryParse(Json.Str(o, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0; }

        // Only the courses you take (every course until you pick some in Lyceum's Settings > Courses).
        public static Summary ParseSummary(string json, DateTime now)
        {
            object root = Json.Parse(json);
            if (Json.Str(root, "kind") != "lyceum-summary") return null;
            var s = new Summary { CoursesChosen = Json.True(root, "coursesChosen") };
            DateTime t;
            if (DateTime.TryParse(Json.Str(root, "updatedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out t)) s.UpdatedAt = t;
            var names = new Dictionary<string, SummaryCourse>(StringComparer.OrdinalIgnoreCase);
            foreach (object c in Json.Arr(Json.Get(root, "courses")))
            {
                int cards;
                var sc = new SummaryCourse
                {
                    Id = Json.Str(c, "id") ?? "", Name = Json.Str(c, "name") ?? "", Subject = Json.Str(c, "subject") ?? "",
                    App = Json.Str(c, "app") ?? "", AppId = Json.Str(c, "appId") ?? "",
                    Taking = Json.Get(c, "taking") == null || Json.True(c, "taking"),
                    Due = Int(c, "due"), Rated = Int(c, "rated"), Known = Int(c, "known"),
                    Cards = int.TryParse(Json.Str(c, "cards"), NumberStyles.Integer, CultureInfo.InvariantCulture, out cards) ? cards : (int?)null
                };
                names[sc.AppId + ":" + sc.Id] = sc;
                if (sc.Taking) s.Courses.Add(sc);
            }
            string day = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (SummaryCourse c in s.Courses.Where(c => c.Due > 0))
                s.Items.Add(new DueItem
                {
                    Key = "lyceum:" + c.AppId + ":" + c.Id + ":review:" + day,
                    Title = c.Due + (c.Due == 1 ? " flashcard" : " flashcards") + " to review",
                    Course = c.Name, Source = "Lyceum", Kind = "review", Due = now.Date, DateOnly = true
                });
            foreach (object it in Json.Arr(Json.Get(root, "items")))
            {
                string appId = Json.Str(it, "appId") ?? "", course = Json.Str(it, "course") ?? "", date = Json.Str(it, "date");
                SummaryCourse sc;
                if (course.Length > 0 && names.TryGetValue(appId + ":" + course, out sc) && !sc.Taking) continue;
                DateTime d;
                if (string.IsNullOrEmpty(date) || !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                if (d < now.Date) continue;
                bool test = Json.Str(it, "type") != "assignment";
                string name = Json.Str(it, "name"), id = Json.Str(it, "id") ?? date;
                string courseName = Json.Str(it, "courseName");
                if (string.IsNullOrEmpty(courseName)) courseName = Json.Str(it, "subject") ?? SubjectName(appId);
                s.Items.Add(new DueItem
                {
                    // the same keys the subject snapshots gave, so ticks made in Dayline survive the switch
                    Key = "lyceum:" + appId + ":" + (test ? "test:" : "assign:") + id,
                    Title = string.IsNullOrEmpty(name) ? courseName + (test ? " test" : " assignment") : name,
                    Course = courseName, Source = "Lyceum", Kind = test ? "exam" : "assignment", Due = d, DateOnly = true
                });
            }
            return s;
        }

        // The newest lyceum-summary.json under the folder, or in Lyceum's data folder on this PC.
        public static Summary FindSummary(string folder, DateTime now)
        {
            var files = new List<string>();
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                files.AddRange(Directory.GetFiles(folder, SummaryFile, SearchOption.AllDirectories));
            string local = LocalFolder();
            if (local != null && File.Exists(Path.Combine(local, SummaryFile))) files.Add(Path.Combine(local, SummaryFile));
            Summary best = null;
            foreach (string f in files.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    Summary s = ParseSummary(File.ReadAllText(f), now);
                    if (s != null && (best == null || s.UpdatedAt > best.UpdatedAt)) best = s;
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (System.Text.Json.JsonException) { }
            }
            return best;
        }

        static string cached;
        static DateTime cachedAt;

        // FindFolder walks folders, so the app window asks this instead every minute.
        public static string FindFolderCached()
        {
            if (DateTime.Now - cachedAt > TimeSpan.FromMinutes(10) || (cached != null && !Directory.Exists(cached))) { cached = FindFolder(); cachedAt = DateTime.Now; }
            return cached;
        }

        static string Search(string dir, int depth)
        {
            try
            {
                string direct = Path.Combine(dir, ".storage", "Lyceum Sync");
                if (Directory.Exists(direct)) return direct;
                direct = Path.Combine(dir, "Lyceum Sync");
                if (Directory.Exists(direct)) return direct;
                if (depth == 0) return null;
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(sub);
                    if (name.StartsWith(".", StringComparison.Ordinal) || name == "AppData" || name == "node_modules") continue;
                    string hit = Search(sub, depth - 1);
                    if (hit != null) return hit;
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            return null;
        }

        // Reads every subject in every profile under the sync folder.
        public static List<DueItem> Read(string folder, DateTime now)
        {
            var items = new List<DueItem>();
            Summary sum = FindSummary(folder, now);
            if (sum != null) return sum.Items.GroupBy(i => i.Key).Select(g => g.First()).ToList();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return items;
            var files = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories)
                .Where(f => !Path.GetFileName(f).Contains(".conflict") && !Path.GetFileName(f).Equals("devices.json", StringComparison.OrdinalIgnoreCase));
            foreach (string f in files)
            {
                try { items.AddRange(ParseSubject(File.ReadAllText(f), now)); }
                catch (IOException) { }
                catch (ArgumentException) { }       // not JSON
                catch (InvalidOperationException) { }
            }
            // The same exam can show up from two profiles; keep one.
            return items.GroupBy(i => i.Key).Select(g => g.First()).ToList();
        }

        // Deck sizes for the Study and Courses pages: total cards, cards due now, and cards known
        // (a card counts as known once its review gap reaches three weeks, or it has three good reviews).
        public static List<LyceumDeck> Decks(string folder, DateTime now)
        {
            var decks = new List<LyceumDeck>();
            Summary sum = FindSummary(folder, now);
            if (sum != null)
                return sum.Courses.Select(c => new LyceumDeck { Subject = c.AppId, Course = c.Name, Total = c.Cards ?? c.Rated, Due = c.Due, Known = c.Known })
                    .Where(d => d.Total > 0 || d.Due > 0).OrderByDescending(d => d.Due).ToList();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return decks;
            foreach (string f in Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(f);
                if (name.Contains(".conflict") || name.Equals("devices.json", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    LyceumDeck d = ParseDeck(File.ReadAllText(f), now);
                    if (d != null && d.Total > 0 && !decks.Any(x => x.Subject == d.Subject)) decks.Add(d);
                }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return decks.OrderByDescending(d => d.Due).ToList();
        }

        public static LyceumDeck ParseDeck(string json, DateTime now)
        {
            object root = Json.Parse(json);
            string subject = Json.Str(root, "subject") ?? "";
            if (subject.Length == 0) return null;
            var deck = new LyceumDeck { Subject = subject, Course = SubjectName(subject) };
            var storage = Json.Obj(Json.Get(root, "storage")) ?? new Dictionary<string, object>();
            long nowMs = (long)(now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            bool saysKnown = false;
            int known = 0;
            foreach (var kv in storage)
            {
                if (!kv.Key.StartsWith("hub_", StringComparison.Ordinal)) continue;
                object value;
                try { value = Json.Parse(kv.Value as string ?? ""); }
                catch (ArgumentException) { continue; }
                var srs = Json.Obj(Json.Get(value, "srs"));
                if (srs == null) continue;
                foreach (var card in srs.Values)
                {
                    deck.Total++;
                    double due, n;
                    if (double.TryParse(Json.Str(card, "due"), NumberStyles.Float, CultureInfo.InvariantCulture, out due) && due <= nowMs) deck.Due++;
                    foreach (string k in new[] { "interval", "ivl" })
                        if (double.TryParse(Json.Str(card, k), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) { saysKnown = true; if (n >= 21) { known++; goto next; } }
                    foreach (string k in new[] { "reps", "streak" })
                        if (double.TryParse(Json.Str(card, k), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) { saysKnown = true; if (n >= 3) { known++; goto next; } }
                    next:;
                }
            }
            if (saysKnown) deck.Known = known;
            return deck;
        }

        public static List<DueItem> ParseSubject(string json, DateTime now)
        {
            var items = new List<DueItem>();
            object root = Json.Parse(json);
            string subject = Json.Str(root, "subject") ?? "";
            if (subject.Length == 0) return items;
            string course = SubjectName(subject);
            var storage = Json.Obj(Json.Get(root, "storage")) ?? new Dictionary<string, object>();

            int dueCards = 0;
            var seenTests = new HashSet<string>();
            foreach (var kv in storage)
            {
                object value;
                try { value = Json.Parse(kv.Value as string ?? ""); }
                catch (ArgumentException) { continue; }
                if (value == null) continue;

                if (kv.Key.StartsWith("hub_", StringComparison.Ordinal))
                {
                    foreach (object t in Json.Arr(Json.Get(value, "tests")))
                    {
                        string name = Json.Str(t, "name"), date = Json.Str(t, "date");
                        DateTime d;
                        if (string.IsNullOrEmpty(date) || !DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                        if (d < now.Date) continue;     // an exam that's over isn't "late"
                        string id = Json.Str(t, "id") ?? date;
                        if (!seenTests.Add(id)) continue;
                        items.Add(new DueItem
                        {
                            Key = "lyceum:" + subject + ":test:" + id,
                            Title = string.IsNullOrEmpty(name) ? course + " test" : name,
                            Course = course, Source = "Lyceum", Kind = "exam", Due = d, DateOnly = true
                        });
                    }
                    var srs = Json.Obj(Json.Get(value, "srs"));
                    if (srs != null)
                    {
                        long nowMs = (long)(now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                        foreach (var card in srs.Values)
                        {
                            double due;
                            if (double.TryParse(Json.Str(card, "due"), NumberStyles.Float, CultureInfo.InvariantCulture, out due) && due <= nowMs) dueCards++;
                        }
                    }
                }
                else if (kv.Key == "lyceum_ui")
                {
                    // Assignments a teacher or the student pinned in Lyceum. The shape varies, so read what's there.
                    foreach (object a in Json.Arr(Json.Get(value, "assign")))
                    {
                        string title = Json.Str(a, "title") ?? Json.Str(a, "name") ?? Json.Str(a, "t");
                        if (string.IsNullOrEmpty(title)) continue;
                        string when = Json.Str(a, "due") ?? Json.Str(a, "date") ?? Json.Str(a, "d");
                        var item = new DueItem
                        {
                            Key = "lyceum:" + subject + ":assign:" + (Json.Str(a, "id") ?? title),
                            Title = title, Course = course, Source = "Lyceum", Kind = "assignment",
                            Done = Json.True(a, "done")
                        };
                        DateTime d;
                        if (when != null && DateTime.TryParse(when, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out d))
                        {
                            item.Due = d;
                            item.DateOnly = when.Length <= 10;
                        }
                        items.Add(item);
                    }
                }
            }

            if (dueCards > 0)
            {
                items.Add(new DueItem
                {
                    Key = "lyceum:" + subject + ":review:" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Title = dueCards + (dueCards == 1 ? " flashcard" : " flashcards") + " to review",
                    Course = course, Source = "Lyceum", Kind = "review", Due = now.Date, DateOnly = true
                });
            }
            return items;
        }

        // ---------------------------------------------------------------- test prep

        // Lyceum's own data folder, where each subject writes a summary of where you stand (summary\<id>.json).
        public static string DataFolder()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows()) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lyceum");
            if (OperatingSystem.IsMacOS()) return Path.Combine(home, "Library", "Application Support", "Lyceum");
            return Path.Combine(home, ".local", "share", "Lyceum");
        }

        // Every test coming up in Lyceum, with its topics weakest first, from the subject summaries and, when the sync
        // folder is there too, the topics each test covers.
        public static List<TestPrep> Prep(string dataFolder, string syncFolder, DateTime now)
        {
            var summaries = new List<object>();
            string dir = string.IsNullOrEmpty(dataFolder) ? null : Path.Combine(dataFolder, "summary");
            if (dir != null && Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, "*.json"))
                {
                    try { summaries.Add(Json.Parse(File.ReadAllText(f))); }
                    catch (IOException) { }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                }
            var testTopics = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(syncFolder) && Directory.Exists(syncFolder))
                foreach (string f in Directory.GetFiles(syncFolder, "*.json", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(f);
                    if (name.Contains(".conflict") || name.Equals("devices.json", StringComparison.OrdinalIgnoreCase)) continue;
                    try { ReadTestTopics(File.ReadAllText(f), testTopics); }
                    catch (IOException) { }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                }
            return ParsePrep(summaries, testTopics, now);
        }

        // Test id → topic ids, from a subject's sync file.
        public static void ReadTestTopics(string json, Dictionary<string, List<string>> into)
        {
            object root = Json.Parse(json);
            string subject = Json.Str(root, "subject") ?? "";
            var storage = Json.Obj(Json.Get(root, "storage"));
            if (subject.Length == 0 || storage == null) return;
            foreach (var kv in storage)
            {
                if (!kv.Key.StartsWith("hub_", StringComparison.Ordinal)) continue;
                object value;
                try { value = Json.Parse(kv.Value as string ?? ""); }
                catch (ArgumentException) { continue; }
                foreach (object t in Json.Arr(Json.Get(value, "tests")))
                {
                    string id = Json.Str(t, "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    into[subject + ":" + id] = Json.Arr(Json.Get(t, "topics")).Select(x => x as string).Where(x => !string.IsNullOrEmpty(x)).ToList();
                }
            }
        }

        public static List<TestPrep> ParsePrep(IEnumerable<object> summaries, Dictionary<string, List<string>> testTopics, DateTime now)
        {
            var list = new List<TestPrep>();
            foreach (object sum in summaries)
            {
                string id = Json.Str(sum, "id") ?? "";
                if (id.Length == 0) continue;
                string course = SubjectName(id);
                var topics = new Dictionary<string, Tuple<string, int?>>(StringComparer.Ordinal);
                foreach (object t in Json.Arr(Json.Get(sum, "list")))
                {
                    string tid = Json.Str(t, "id");
                    if (string.IsNullOrEmpty(tid)) continue;
                    object pct = Json.Get(t, "pct");
                    topics[tid] = Tuple.Create(Json.Str(t, "label") ?? tid, pct == null ? (int?)null : Convert.ToInt32(pct, CultureInfo.InvariantCulture));
                }
                var weak = Json.Arr(Json.Get(sum, "weak")).Select(w => new PrepPart { Label = Json.Str(w, "label") ?? "", Percent = Json.Get(w, "pct") == null ? (int?)null : Convert.ToInt32(Json.Get(w, "pct"), CultureInfo.InvariantCulture) })
                    .Where(p => p.Label.Length > 0).ToList();
                object next = Json.Get(sum, "next");
                foreach (object u in Json.Arr(Json.Get(sum, "upcoming")))
                {
                    if ((Json.Str(u, "type") ?? "test") != "test") continue;
                    DateTime date;
                    if (!DateTime.TryParseExact(Json.Str(u, "date") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) || date < now.Date) continue;
                    string tid = Json.Str(u, "id") ?? Json.Str(u, "date");
                    var prep = new TestPrep
                    {
                        Key = "lyceum:" + id + ":test:" + tid, Name = Json.Str(u, "name") ?? course + " test", Course = string.IsNullOrEmpty(Json.Str(u, "courseName")) ? course : Json.Str(u, "courseName"), Date = date,
                        Ready = Json.Get(u, "ready") == null ? (int?)null : Convert.ToInt32(Json.Get(u, "ready"), CultureInfo.InvariantCulture),
                        Next = next != null ? Json.Str(next, "title") ?? "" : ""
                    };
                    List<string> ids;
                    if (testTopics.TryGetValue(id + ":" + tid, out ids) && ids.Count > 0)
                        prep.Parts = ids.Where(topics.ContainsKey).Select(x => new PrepPart { Label = topics[x].Item1, Percent = topics[x].Item2 })
                            .OrderBy(p => p.Percent ?? -1).ToList();
                    else prep.Parts = weak;
                    list.Add(prep);
                }
            }
            return list.OrderBy(p => p.Date).ToList();
        }
    }

    public sealed class PrepPart { public string Label = ""; public int? Percent; }     // null: not practiced yet

    public sealed class TestPrep
    {
        public string Key = "", Name = "", Course = "", Next = "";
        public DateTime Date;
        public int? Ready;                                  // Lyceum's readiness for the test, 0 to 100
        public List<PrepPart> Parts = new List<PrepPart>(); // what to study, weakest first
    }
}