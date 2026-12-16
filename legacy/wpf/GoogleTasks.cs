using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Dayline
{
    // Two-way sync of your own to-dos with Google Tasks, so the Google Tasks phone app (or "Hey Google,
    // add milk to my list") reaches the desktop. School items from Canvas and Lyceum are not sent.
    // Lists match by name; Google's default list ("My Tasks") is Dayline's To-do.
    public static class GoogleTasks
    {
        public sealed class GList { public string Id = "", Title = ""; }

        public sealed class GTask
        {
            public string Id = "", ListId = "", Title = "", Notes = "";
            public DateTime? Due;
            public bool Done, Deleted;
        }

        // What has to be sent to Google after the remote side has been folded into the task list.
        public sealed class Plan
        {
            public readonly List<DueItem> Create = new List<DueItem>();      // new here: POST, then remember the id
            public readonly List<DueItem> Update = new List<DueItem>();      // changed here: PATCH
            public readonly List<GTask> Delete = new List<GTask>();          // deleted here: DELETE
            public readonly List<string> NewLists = new List<string>();      // Dayline lists Google doesn't have yet
            public int Pulled;                                               // remote changes applied here
        }

        const string KnownKey = "gtasks.known";
        public const string DefaultList = "My Tasks";

        // How an item looks for sync purposes: the parts both sides can hold.
        public static string Sig(string title, DateTime? due, bool done)
        {
            return title.Trim() + "|" + (due.HasValue ? due.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "") + "|" + (done ? "1" : "0");
        }

        static string Sig(DueItem i) { return Sig(i.Title, i.Due, i.Done); }
        static string Sig(GTask g) { return Sig(g.Title, g.Due, g.Done); }

        public static string ListFor(TaskList t, GList g, IList<GList> all)
        {
            bool isDefault = all.Count > 0 && all[0].Id == g.Id;
            if (isDefault || string.Equals(g.Title, DefaultList, StringComparison.OrdinalIgnoreCase)) return TaskList.Inbox;
            return t.AllLists().FirstOrDefault(l => string.Equals(l, g.Title, StringComparison.CurrentCultureIgnoreCase)) ?? TaskList.CleanName(g.Title);
        }

        // Folds Google's state into the task list and works out what to send back.
        // Rules: an item changed on one side only takes that side's version; changed on both, Google's wins,
        // except that "done" on either side stays done. Finished items cleared here are forgotten, not deleted.
        public static Plan Merge(TaskList t, IList<GList> lists, IList<GTask> remote, DateTime now)
        {
            var plan = new Plan();
            var known = new HashSet<string>((t.Get(KnownKey)).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            var byId = t.Items.Where(i => i.GoogleId.Length > 0).GroupBy(i => i.GoogleId).ToDictionary(g => g.Key, g => g.First());
            var listName = lists.ToDictionary(l => l.Id, l => ListFor(t, l, lists));

            foreach (GTask g in remote)
            {
                DueItem own;
                byId.TryGetValue(g.Id, out own);
                if (g.Deleted)
                {
                    if (own != null) { t.Items.Remove(own); plan.Pulled++; }
                    known.Remove(g.Id);
                    continue;
                }
                if (own == null)
                {
                    if (known.Contains(g.Id))
                    {
                        // Gone here: delete it there, unless it was finished (then Dayline only cleared it).
                        if (!g.Done) plan.Delete.Add(g);
                        known.Remove(g.Id);
                        continue;
                    }
                    if (g.Done || g.Title.Trim().Length == 0) continue;        // old finished items stay in Google
                    string list;
                    listName.TryGetValue(g.ListId, out list);
                    var made = new DueItem
                    {
                        Key = "t" + Guid.NewGuid().ToString("N").Substring(0, 12), Title = g.Title.Trim(), Source = "Dayline", Kind = "task",
                        Course = list == TaskList.Inbox || list == null ? "" : list, Due = g.Due, DateOnly = g.Due.HasValue, Added = now.Date,
                        GoogleId = g.Id, GoogleList = g.ListId
                    };
                    made.GoogleSig = Sig(made);
                    if (made.Course.Length > 0 && !t.AllLists().Contains(made.Course)) t.AddList(made.Course);
                    t.Items.Add(made);
                    known.Add(g.Id);
                    plan.Pulled++;
                    continue;
                }
                known.Add(g.Id);
                bool here = Sig(own) != own.GoogleSig, there = Sig(g) != own.GoogleSig;
                if (there)
                {
                    bool done = g.Done || (here && own.Done);
                    own.Title = g.Title.Trim().Length > 0 ? g.Title.Trim() : own.Title;
                    // Google keeps only the date: keep our time of day when the date is the same.
                    if (!g.Due.HasValue) { own.Due = null; own.DateOnly = false; }
                    else if (!own.Due.HasValue || own.Due.Value.Date != g.Due.Value.Date) { own.Due = g.Due.Value.Date; own.DateOnly = true; }
                    if (done != own.Done) { own.Done = done; own.DoneOn = done ? now.Date : (DateTime?)null; }
                    string list;
                    if (listName.TryGetValue(g.ListId, out list)) own.Course = list == TaskList.Inbox ? "" : list;
                    own.GoogleList = g.ListId;
                    own.GoogleSig = Sig(g);
                    if (Sig(own) != own.GoogleSig) plan.Update.Add(own);      // "done here" beat "changed there"
                    plan.Pulled++;
                }
                else if (here) plan.Update.Add(own);
            }

            // Items made here, or synced before but missing from Google's answer (deleted there).
            var remoteIds = new HashSet<string>(remote.Select(g => g.Id));
            foreach (DueItem i in t.Items.Where(i => i.Source == "Dayline").ToList())
            {
                if (i.GoogleId.Length > 0)
                {
                    if (!remoteIds.Contains(i.GoogleId) && known.Contains(i.GoogleId))
                    {
                        // Google no longer has it: it was deleted there (or its list was).
                        t.Items.Remove(i);
                        known.Remove(i.GoogleId);
                        plan.Pulled++;
                    }
                    continue;
                }
                if (i.Done || i.List == TaskList.Someday) continue;
                plan.Create.Add(i);
                string target = i.List == TaskList.Inbox ? null : i.List;
                if (target != null && !lists.Any(l => string.Equals(l.Title, target, StringComparison.CurrentCultureIgnoreCase)) && !plan.NewLists.Contains(target))
                    plan.NewLists.Add(target);
            }
            t.Set(KnownKey, string.Join(",", known));
            return plan;
        }

        public static void Remember(TaskList t, DueItem item, string id, string listId)
        {
            item.GoogleId = id;
            item.GoogleList = listId;
            item.GoogleSig = Sig(item);
            var known = new HashSet<string>(t.Get(KnownKey).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) { id };
            t.Set(KnownKey, string.Join(",", known));
        }

        public static void Sent(DueItem item) { item.GoogleSig = Sig(item); }

        // ---------------------------------------------------------------- the Google side

        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        const string Api = "https://tasks.googleapis.com/tasks/v1/";
        public const string Scope = "https://www.googleapis.com/auth/tasks";

        public sealed class GoogleException : Exception { public GoogleException(string m) : base(m) { } }

        // Signing in: opens the browser at Google's consent page, waits for the redirect to a loopback port,
        // and trades the code for a refresh token (PKCE, as Google asks for desktop apps).
        public static async Task<string> SignIn(string clientId, string secret, Action<string> openBrowser)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                string redirect = "http://127.0.0.1:" + port + "/";
                string verifier = Base64Url(RandomBytes(32));
                string challenge;
                using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
                string state = Base64Url(RandomBytes(16));
                openBrowser("https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent"
                    + "&client_id=" + Uri.EscapeDataString(clientId) + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                    + "&scope=" + Uri.EscapeDataString(Scope) + "&code_challenge=" + challenge + "&code_challenge_method=S256&state=" + state);

                Task<TcpClient> accept = listener.AcceptTcpClientAsync();
                if (await Task.WhenAny(accept, Task.Delay(TimeSpan.FromMinutes(5))) != accept) throw new GoogleException("Sign-in timed out. Try again and finish it in the browser within 5 minutes.");
                string code, error;
                using (TcpClient client = accept.Result)
                using (NetworkStream stream = client.GetStream())
                {
                    var reader = new StreamReader(stream, Encoding.ASCII);
                    string first = await reader.ReadLineAsync() ?? "";
                    Dictionary<string, string> q = Query(first);
                    q.TryGetValue("code", out code);
                    q.TryGetValue("error", out error);
                    string got;
                    if (!q.TryGetValue("state", out got) || got != state) { code = null; error = error ?? "state"; }
                    string page = "<!DOCTYPE html><html><body style=\"font-family:Segoe UI,sans-serif;padding:40px\"><h2>" + (code != null ? "Dayline is connected to Google Tasks." : "Google sign-in didn't finish.")
                        + "</h2><p>You can close this tab and go back to Dayline.</p></body></html>";
                    byte[] body = Encoding.UTF8.GetBytes(page);
                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(head, 0, head.Length);
                    await stream.WriteAsync(body, 0, body.Length);
                }
                if (code == null) throw new GoogleException(error == "access_denied" ? "Google sign-in was cancelled." : "Google sign-in didn't finish (" + (error ?? "no code") + ").");

                var form = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "code", code }, { "client_id", clientId }, { "client_secret", secret }, { "redirect_uri", redirect },
                    { "grant_type", "authorization_code" }, { "code_verifier", verifier }
                });
                HttpResponseMessage res = await Http.PostAsync("https://oauth2.googleapis.com/token", form);
                string json = await res.Content.ReadAsStringAsync();
                if (!res.IsSuccessStatusCode) throw new GoogleException("Google didn't accept the sign-in (" + (Json.Str(Json.Parse(json), "error_description") ?? Json.Str(Json.Parse(json), "error") ?? res.StatusCode.ToString()) + "). Check the client ID and secret.");
                string refresh = Json.Str(Json.Parse(json), "refresh_token");
                if (string.IsNullOrEmpty(refresh)) throw new GoogleException("Google didn't send a refresh token. Remove Dayline's access at myaccount.google.com/permissions and connect again.");
                return refresh;
            }
            finally { listener.Stop(); }
        }

        // "GET /?state=..&code=..&scope=.. HTTP/1.1" → its query values.
        public static Dictionary<string, string> Query(string requestLine)
        {
            var d = new Dictionary<string, string>();
            string[] parts = requestLine.Split(' ');
            if (parts.Length < 2) return d;
            int qm = parts[1].IndexOf('?');
            if (qm < 0) return d;
            foreach (string pair in parts[1].Substring(qm + 1).Split('&'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) d[Uri.UnescapeDataString(pair.Substring(0, eq))] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
            }
            return d;
        }

        static byte[] RandomBytes(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
        static string Base64Url(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        public static async Task<string> AccessToken(string clientId, string secret, string refresh)
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "client_id", clientId }, { "client_secret", secret }, { "refresh_token", refresh }, { "grant_type", "refresh_token" }
            });
            HttpResponseMessage res = await Http.PostAsync("https://oauth2.googleapis.com/token", form);
            string json = await res.Content.ReadAsStringAsync();
            if (!res.IsSuccessStatusCode)
                throw new GoogleException((Json.Str(Json.Parse(json), "error") ?? "") == "invalid_grant" ? "Google sign-in expired. Connect Google Tasks again in Settings." : "Google Tasks didn't answer (" + (int)res.StatusCode + ").");
            return Json.Str(Json.Parse(json), "access_token");
        }

        static async Task<object> Send(string token, HttpMethod method, string path, string body = null)
        {
            var req = new HttpRequestMessage(method, path.StartsWith("http", StringComparison.Ordinal) ? path : Api + path);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
            HttpResponseMessage res = await Http.SendAsync(req);
            string text = await res.Content.ReadAsStringAsync();
            if (res.StatusCode == HttpStatusCode.NotFound && method == HttpMethod.Delete) return null;
            if (!res.IsSuccessStatusCode) throw new GoogleException("Google Tasks said no (" + (int)res.StatusCode + ") to " + method + " " + path.Split('?')[0] + ".");
            return text.Length > 0 ? Json.Parse(text) : null;
        }

        public static async Task<List<GList>> Lists(string token)
        {
            object o = await Send(token, HttpMethod.Get, "users/@me/lists?maxResults=100");
            return Json.Arr(Json.Get(o, "items")).Select(x => new GList { Id = Json.Str(x, "id") ?? "", Title = Json.Str(x, "title") ?? "" }).ToList();
        }

        public static async Task<List<GTask>> Tasks(string token, GList list)
        {
            var all = new List<GTask>();
            string page = null;
            do
            {
                object o = await Send(token, HttpMethod.Get, "lists/" + Uri.EscapeDataString(list.Id) + "/tasks?maxResults=100&showCompleted=true&showHidden=true&showDeleted=true"
                    + (page != null ? "&pageToken=" + Uri.EscapeDataString(page) : ""));
                all.AddRange(Json.Arr(Json.Get(o, "items")).Select(x => Parse(x, list.Id)));
                page = Json.Str(o, "nextPageToken");
            } while (page != null);
            return all;
        }

        public static GTask Parse(object x, string listId)
        {
            DateTime due;
            string d = Json.Str(x, "due");
            bool deleted = Json.Get(x, "deleted") is bool && (bool)Json.Get(x, "deleted");
            return new GTask
            {
                Id = Json.Str(x, "id") ?? "", ListId = listId, Title = Json.Str(x, "title") ?? "", Notes = Json.Str(x, "notes") ?? "",
                Done = Json.Str(x, "status") == "completed", Deleted = deleted,
                Due = d != null && d.Length >= 10 && DateTime.TryParseExact(d.Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out due) ? due : (DateTime?)null
            };
        }

        public static string Body(DueItem i)
        {
            var sb = new StringBuilder("{\"title\":").Append(Quote(i.Title));
            sb.Append(",\"status\":\"").Append(i.Done ? "completed" : "needsAction").Append('"');
            sb.Append(",\"due\":").Append(i.Due.HasValue ? "\"" + i.Due.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z\"" : "null");
            if (!i.Done) sb.Append(",\"completed\":null");
            return sb.Append('}').ToString();
        }

        static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        public static async Task<string> CreateList(string token, string title)
        {
            object o = await Send(token, HttpMethod.Post, "users/@me/lists", "{\"title\":" + Quote(title) + "}");
            return Json.Str(o, "id");
        }

        public static async Task<string> Create(string token, string listId, DueItem i)
        {
            object o = await Send(token, HttpMethod.Post, "lists/" + Uri.EscapeDataString(listId) + "/tasks", Body(i));
            return Json.Str(o, "id");
        }

        public static Task Update(string token, DueItem i)
        {
            return Send(token, new HttpMethod("PATCH"), "lists/" + Uri.EscapeDataString(i.GoogleList) + "/tasks/" + Uri.EscapeDataString(i.GoogleId), Body(i));
        }

        public static Task Delete(string token, GTask g)
        {
            return Send(token, HttpMethod.Delete, "lists/" + Uri.EscapeDataString(g.ListId) + "/tasks/" + Uri.EscapeDataString(g.Id));
        }

        // One full round: read everything, fold it in, send back what changed here. Returns a short status.
        public static async Task<string> Sync(string clientId, string secret, string refresh, TaskList t, DateTime now)
        {
            string token = await AccessToken(clientId, secret, refresh);
            List<GList> lists = await Lists(token);
            var remote = new List<GTask>();
            foreach (GList l in lists) remote.AddRange(await Tasks(token, l));
            Plan plan = Merge(t, lists, remote, now);
            foreach (string name in plan.NewLists)
            {
                string id = await CreateList(token, name);
                if (id != null) lists.Add(new GList { Id = id, Title = name });
            }
            string inbox = lists.Count > 0 ? lists[0].Id : await CreateList(token, DefaultList);
            foreach (DueItem i in plan.Create)
            {
                GList target = i.List == TaskList.Inbox ? null : lists.FirstOrDefault(l => string.Equals(l.Title, i.List, StringComparison.CurrentCultureIgnoreCase));
                string listId = target != null ? target.Id : inbox;
                string id = await Create(token, listId, i);
                if (id != null) Remember(t, i, id, listId);
            }
            foreach (DueItem i in plan.Update) { await Update(token, i); Sent(i); }
            foreach (GTask g in plan.Delete) await Delete(token, g);
            int sent = plan.Create.Count + plan.Update.Count + plan.Delete.Count;
            return plan.Pulled == 0 && sent == 0 ? "Up to date" : plan.Pulled + " from Google, " + sent + " sent";
        }
    }
}
