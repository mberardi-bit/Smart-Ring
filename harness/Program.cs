// Web Smart Ring coverage harness.
//
//   dotnet run                      -> walks every open Chrome tab (one per site), restores your tab at the end
//   dotnet run -- sites.txt         -> opens each URL from the file in a new harness window instead
//
// For each site: reads the page through the ActionBroker helper, builds the catalog with the plugin's own
// WebCatalog/IconMapper code, and records whether a ring would be built, how many commands were kept, how
// many icons are real symbols, and labels that might be personal data. Read-only: it never presses anything.
// Output: results/harness-<time>.json and results/report.html (git-ignored: they contain page labels).
namespace Loupedeck.MenuActionsPlugin.Harness
{
    using System.Diagnostics;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    internal static class Program
    {
        private const String Chrome = "com.google.Chrome";
        private static readonly HttpClient Http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8791"), Timeout = TimeSpan.FromSeconds(20) };

        private static Int32 Main(String[] args)
        {
            var outDir = Path.Combine(AppContext.BaseDirectory, "../../../results");
            Directory.CreateDirectory(outDir);
            if (Get("/frontmost") == null)
            {
                Console.Error.WriteLine("ActionBroker helper not reachable on 127.0.0.1:8791. Start helper/ActionBroker.app.");
                return 2;
            }

            var results = new List<SiteResult>();
            if (args.Length > 0)
            {
                var urls = File.ReadAllLines(args[0]).Select(l => l.Trim()).Where(l => l.StartsWith("http")).ToList();
                Osa("tell application \"Google Chrome\" to make new window");
                foreach (var url in urls)
                {
                    Osa($"tell application \"Google Chrome\" to set URL of active tab of front window to \"{url}\"");
                    Thread.Sleep(7000);   // page load
                    results.Add(Measure(url));
                }
                Osa("tell application \"Google Chrome\" to close front window");
            }
            else
            {
                // Remember where the user is, walk one tab per site key, then put them back.
                var home = Osa("tell application \"Google Chrome\" to get {index of front window, active tab index of front window}").Split(',').Select(s => s.Trim()).ToArray();
                var tabs = ListTabs();
                var seen = new HashSet<String>();
                Console.WriteLine($"{tabs.Count} open tabs; measuring one per site...");
                foreach (var t in tabs)
                {
                    var key = WebCatalog.KeyFor(t.Url)?.Key;
                    if (key == null || !seen.Add(key))
                    {
                        continue;
                    }
                    Osa($"tell application \"Google Chrome\" to set active tab index of window {t.Window} to {t.Tab}");
                    Osa($"tell application \"Google Chrome\" to set index of window {t.Window} to 1");
                    Thread.Sleep(2500);   // already loaded; give the page tree a moment
                    results.Add(Measure(t.Url));
                }
                if (home.Length == 2)
                {
                    Osa($"tell application \"Google Chrome\" to set active tab index of window {home[0]} to {home[1]}");
                    Osa($"tell application \"Google Chrome\" to set index of window {home[0]} to 1");
                }
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm");
            File.WriteAllText(Path.Combine(outDir, $"harness-{stamp}.json"), JsonSerializer.Serialize(results, new JsonSerializerOptions { WriteIndented = true }));
            File.WriteAllText(Path.Combine(outDir, "report.html"), Report.Html(results, stamp));
            Summarise(results);
            Console.WriteLine($"\nReport: {Path.GetFullPath(Path.Combine(outDir, "report.html"))}");
            return 0;
        }

        private static SiteResult Measure(String requestedUrl)
        {
            var tab = Get($"/tab?bundle={Chrome}");
            var url = tab?.TryGetProperty("url", out var u) == true ? u.GetString() : requestedUrl;
            var title = tab?.TryGetProperty("title", out var t) == true ? t.GetString() : "";
            var r = new SiteResult { Url = url };
            var k = WebCatalog.KeyFor(url);
            if (k == null)
            {
                r.Status = "not a web page";
                return r;
            }
            r.Key = k.Value.Key;
            r.Name = WebCatalog.DisplayName(title, k.Value.Host);
            if (Regex.IsMatch(title ?? "", @"\b(sign in|log in|login|sign-in)\b", RegexOptions.IgnoreCase))
            {
                r.LoginPage = true;
            }

            var sw = Stopwatch.StartNew();
            var path = WebCatalog.PathPrefix(k.Value.Key);
            var page = Get($"/pagecmds?bundle={Chrome}&host={Uri.EscapeDataString(k.Value.Host)}&path={Uri.EscapeDataString(path ?? "")}");
            if (page?.TryGetProperty("controls", out _) != true)
            {
                r.Retried = true;   // Chrome's page accessibility was asleep: the helper woke it
                Thread.Sleep(3500);
                page = Get($"/pagecmds?bundle={Chrome}&host={Uri.EscapeDataString(k.Value.Host)}&path={Uri.EscapeDataString(path ?? "")}");
            }
            r.ReadMs = (Int32)sw.ElapsedMilliseconds;
            if (page?.TryGetProperty("controls", out var controls) != true)
            {
                r.Status = "unreadable";
                return r;
            }
            r.RawControls = controls.GetArrayLength();
            r.RawLabels = controls.EnumerateArray().Select(c => c.GetProperty("label").GetString()).ToList();

            var cat = WebCatalog.Build(page.Value, Chrome, k.Value.Key, k.Value.Host, r.Name);
            r.Kept = cat.Actions.Count;
            r.RingSupported = cat.RingSupported;
            r.Ring = cat.Ring.Select(id => cat.Actions.First(a => a.Id == id)).Select(a => new Slot { Title = a.Title, Symbol = a.Symbol }).ToList();
            r.RealIcons = r.Ring.Count(s => s.Symbol != null);
            r.KeptLabels = cat.Actions.Select(a => a.Title).ToList();
            r.PrivacyFlags = cat.Actions.Select(a => a.Title).Where(LooksPersonal).ToList();
            r.Status = r.LoginPage ? "login page" : r.RingSupported ? "ring" : "fallback";
            Console.WriteLine($"  {r.Status,-10} {r.Name,-24} raw {r.RawControls,3}  kept {r.Kept,3}  icons {r.RealIcons}/{r.Ring.Count}  {(r.PrivacyFlags.Count > 0 ? "REVIEW: " + String.Join(", ", r.PrivacyFlags) : "")}");
            return r;
        }

        // Kept labels that might be people, teams or documents: two or more capitalised words with no verb up front,
        // possessives, or initials. Heuristic for human review, not a filter.
        private static Boolean LooksPersonal(String label)
        {
            var words = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var capitalised = words.Count(w => w.Length > 1 && Char.IsUpper(w[0]) && w.Skip(1).All(Char.IsLower));
            return label.Contains("'s ") || label.Contains("’s ") || Regex.IsMatch(label, @"\b[A-Z]\.\s")
                || (words.Length >= 2 && capitalised == words.Length && !CommonUi.Contains(words[0].ToLowerInvariant())
                    && !WebCatalog.Verbs.Contains(words[0]));
        }

        private static readonly HashSet<String> CommonUi = new HashSet<String>
        {
            "new", "insert", "format", "create", "add", "show", "hide", "open", "toggle", "start", "stop", "share", "explore",
            "get", "switch", "data", "full", "replay", "more", "main", "google", "quick", "help", "view", "all", "send",
        };

        private static List<(Int32 Window, Int32 Tab, String Url)> ListTabs()
        {
            var raw = Osa("set out to \"\"\ntell application \"Google Chrome\"\nrepeat with w from 1 to count of windows\nrepeat with t from 1 to count of tabs of window w\nset out to out & w & \"\t\" & t & \"\t\" & (URL of tab t of window w) & linefeed\nend repeat\nend repeat\nend tell\nreturn out");
            return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')).Where(p => p.Length == 3)
                .Select(p => (Int32.Parse(p[0]), Int32.Parse(p[1]), p[2])).ToList();
        }

        private static String Osa(String script)
        {
            var psi = new ProcessStartInfo("osascript") { RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);
            using var p = Process.Start(psi);
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return o.Trim();
        }

        private static JsonElement? Get(String url)
        {
            try
            {
                var res = Http.GetAsync(url).GetAwaiter().GetResult();
                return JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void Summarise(List<SiteResult> rs)
        {
            var measured = rs.Where(r => r.Status != "not a web page").ToList();
            var rings = measured.Where(r => r.Status == "ring").ToList();
            Console.WriteLine($"\n{measured.Count} sites: {rings.Count} ring, {measured.Count(r => r.Status == "fallback")} fallback, " +
                $"{measured.Count(r => r.Status == "unreadable")} unreadable, {measured.Count(r => r.Status == "login page")} login page");
            if (rings.Count > 0)
            {
                Console.WriteLine($"Real icons on rings: {rings.Sum(r => r.RealIcons)}/{rings.Sum(r => r.Ring.Count)}; " +
                    $"labels to review: {measured.Sum(r => r.PrivacyFlags.Count)}");
            }
        }
    }

    internal sealed class Slot
    {
        public String Title { get; set; }

        public String Symbol { get; set; }
    }

    internal sealed class SiteResult
    {
        public String Url { get; set; }
        public String Key { get; set; }
        public String Name { get; set; }
        public String Status { get; set; }
        public Boolean LoginPage { get; set; }
        public Boolean Retried { get; set; }
        public Int32 ReadMs { get; set; }
        public Int32 RawControls { get; set; }
        public Int32 Kept { get; set; }
        public Boolean RingSupported { get; set; }
        public Int32 RealIcons { get; set; }
        public List<Slot> Ring { get; set; } = new List<Slot>();
        public List<String> KeptLabels { get; set; } = new List<String>();
        public List<String> RawLabels { get; set; } = new List<String>();
        public List<String> PrivacyFlags { get; set; } = new List<String>();
    }
}
