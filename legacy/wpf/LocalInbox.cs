using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dayline
{
    // A tiny door on this PC only (127.0.0.1) that the Dayline browser add-on knocks on to add a task.
    // Web pages can't use it: requests must come from a browser extension and carry the X-Dayline header,
    // which a page can't send to another site without a permission check this door never grants.
    public sealed class LocalInbox
    {
        public const int Port = 47613, TestPort = 47614;

        public Func<string, string, string, string> Add;      // (text, url, list) → the title added, run on the app's thread
        public Func<List<string>> Lists;
        readonly System.Windows.Threading.Dispatcher dispatcher;
        TcpListener listener;

        public LocalInbox(System.Windows.Threading.Dispatcher dispatcher) { this.dispatcher = dispatcher; }

        public bool Start(int port)
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
            }
            catch (SocketException) { listener = null; return false; }      // another Dayline already has it
            Loop();
            return true;
        }

        public void Stop() { if (listener != null) { listener.Stop(); listener = null; } }

        async void Loop()
        {
            while (listener != null)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(); }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { return; }
                var ignored = Task.Run(() => Serve(client));
            }
        }

        public static bool FromExtension(string origin)
        {
            return origin != null && (origin.StartsWith("chrome-extension://", StringComparison.Ordinal)
                || origin.StartsWith("moz-extension://", StringComparison.Ordinal)
                || origin.StartsWith("extension://", StringComparison.Ordinal));
        }

        void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    NetworkStream stream = client.GetStream();
                    string first = ReadLine(stream);
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (string line = ReadLine(stream); !string.IsNullOrEmpty(line); line = ReadLine(stream))
                    {
                        int colon = line.IndexOf(':');
                        if (colon > 0) headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
                    }
                    string[] parts = first.Split(' ');
                    string method = parts.Length > 1 ? parts[0] : "", path = parts.Length > 1 ? parts[1] : "";
                    string origin, marker, length;
                    headers.TryGetValue("Origin", out origin);
                    headers.TryGetValue("X-Dayline", out marker);
                    if (!FromExtension(origin) || marker != "1") { Reply(stream, 403, "{\"error\":\"Only the Dayline browser add-on can use this.\"}", null); return; }

                    string body = "";
                    int n;
                    if (headers.TryGetValue("Content-Length", out length) && int.TryParse(length, out n) && n > 0 && n < 64 * 1024)
                    {
                        var buf = new byte[n];
                        int got = 0;
                        while (got < n) { int r = stream.Read(buf, got, n - got); if (r <= 0) break; got += r; }
                        body = Encoding.UTF8.GetString(buf, 0, got);
                    }
                    var json = new JavaScriptSerializer();
                    if (method == "POST" && path == "/lists")      // POST, because browsers only send Origin on GETs across sites
                    {
                        List<string> lists = (List<string>)dispatcher.Invoke(new Func<List<string>>(() => Lists != null ? Lists() : new List<string>()));
                        Reply(stream, 200, json.Serialize(new Dictionary<string, object> { { "lists", lists } }), origin);
                    }
                    else if (method == "POST" && path == "/add")
                    {
                        object o = Json.Parse(body);
                        string text = (Json.Str(o, "text") ?? "").Trim(), url = Json.Str(o, "url"), list = Json.Str(o, "list");
                        if (text.Length == 0) { Reply(stream, 400, "{\"error\":\"Nothing to add.\"}", origin); return; }
                        if (text.Length > 500) text = text.Substring(0, 500);
                        if (url != null && !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) url = null;
                        string title = (string)dispatcher.Invoke(new Func<string>(() => Add != null ? Add(text, url, list) : null));
                        Reply(stream, 200, json.Serialize(new Dictionary<string, object> { { "ok", title != null }, { "title", title } }), origin);
                    }
                    else Reply(stream, 404, "{\"error\":\"Not here.\"}", origin);
                }
                catch (IOException) { }
                catch (Exception ex)
                {
                    Program.Trace("add-on request failed: " + ex.Message);
                    try { Reply(client.GetStream(), 400, "{\"error\":\"Dayline couldn't read that request.\"}", null); } catch (Exception) { }
                }
            }
        }

        static string ReadLine(Stream s)
        {
            var bytes = new List<byte>();
            while (bytes.Count < 8192)
            {
                int b = s.ReadByte();
                if (b < 0 || b == '\n') break;
                if (b != '\r') bytes.Add((byte)b);
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        static void Reply(Stream s, int code, string json, string origin)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            string head = "HTTP/1.1 " + code + (code == 200 ? " OK" : code == 403 ? " Forbidden" : code == 400 ? " Bad Request" : " Not Found")
                + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + body.Length
                + (origin != null && FromExtension(origin) ? "\r\nAccess-Control-Allow-Origin: " + origin : "")
                + "\r\nConnection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            s.Write(body, 0, body.Length);
        }
    }
}
