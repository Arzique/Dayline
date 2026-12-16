using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace Dayline
{
    // A sync failure, already worded for the person reading the widget. Never contains the link itself.
    sealed class FeedException : Exception
    {
        public FeedException(string message) : base(message) { }
    }

    static class Feed
    {
        const string Rejected = "Google didn't accept that link. Copy the Secret address in iCal format again.";
        const string NotAFeed = "That link opened a web page, not a calendar. Use the Secret address in iCal format.";
        const string Offline = "Couldn't reach Google. Check your connection and try again.";

        static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Dayline/1.0");
            return client;
        }

        // Returns the link to fetch, or null with a reason. Plain http is only allowed to this machine.
        public static string Normalize(string input, out string error)
        {
            error = null;
            string s = input.Trim().Trim('"', '\'');
            if (s.StartsWith("<", StringComparison.Ordinal))
            {
                error = "That looks like embed code. Copy the Secret address in iCal format instead.";
                return null;
            }
            if (s.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) s = "https://" + s.Substring(9);
            Uri uri;
            bool ok = Uri.TryCreate(s, UriKind.Absolute, out uri)
                && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
            if (!ok)
            {
                error = "That isn't a calendar link. It should start with https://";
                return null;
            }
            return s;
        }

        public static async Task<IcsCalendar> Load(string source, int index, bool cache)
        {
            byte[] data = await Fetch(source);
            IcsCalendar calendar;
            try { calendar = await Task.Run(() => IcsCalendar.Parse(data, index)); }
            catch (NotACalendarException) { throw new FeedException(NotAFeed); }
            if (cache) FeedCache.Write(source, data);
            return calendar;
        }

        static async Task<byte[]> Fetch(string source)
        {
            // Paths only reach here through the --ics preview flag; the settings screen requires a link.
            if (!source.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(source);

            HttpResponseMessage response;
            try { response = await Http.GetAsync(source); }
            catch (HttpRequestException) { throw new FeedException(Offline); }
            catch (TaskCanceledException) { throw new FeedException(Offline); }
            using (response)
            {
                int code = (int)response.StatusCode;
                if (code == 401 || code == 403 || code == 404) throw new FeedException(Rejected);
                if (!response.IsSuccessStatusCode) throw new FeedException("Google returned an error (" + code + "). Try again in a bit.");
                return await response.Content.ReadAsByteArrayAsync();
            }
        }
    }
}
