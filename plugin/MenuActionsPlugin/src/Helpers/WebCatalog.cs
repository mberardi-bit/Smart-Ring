namespace Loupedeck.MenuActionsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    // Generic, no-AI catalog for the web app in the active browser tab. Nothing here is site-specific
    // except SuiteHosts (hosts that serve several apps under different paths).
    public static class WebCatalog
    {
        public static readonly HashSet<String> Browsers = new HashSet<String>
        {
            "com.google.Chrome", "com.microsoft.edgemac", "com.brave.Browser", "company.thebrowser.Browser", "com.apple.Safari",
        };

        // Hosts where the first path segment names the app (docs.google.com/spreadsheets vs /document).
        private static readonly HashSet<String> SuiteHosts = new HashSet<String> { "docs.google.com", "mail.google.com" };

        // Commands usually start with a verb. People, chats and documents don't: this is the main privacy gate.
        internal static readonly HashSet<String> Verbs = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            "insert", "format", "create", "add", "new", "send", "share", "show", "hide", "open", "toggle", "merge", "filter",
            "sort", "freeze", "wrap", "align", "bold", "italic", "underline", "strikethrough", "increase", "decrease", "paint",
            "attach", "schedule", "start", "stop", "join", "present", "comment", "reply", "mark", "archive", "move", "duplicate",
            "rename", "export", "download", "upload", "search", "find", "replace", "summarize", "ask", "explore", "edit",
            "highlight", "link", "select", "invite", "record", "mute", "unmute", "turn", "raise", "pin", "star", "react",
            "compose", "snooze", "label", "assign", "close", "collapse", "expand", "clear", "view", "split", "copy", "paste",
            "draw", "crop", "rotate", "flip", "group", "ungroup", "lock", "unlock", "publish", "preview", "run", "refresh",
            "switch", "get", "help", "play", "pause", "resume", "replay", "watch", "follow", "subscribe", "apply", "save",
            "submit", "approve", "request", "pay", "scan", "track", "report", "browse", "go", "jump", "manage", "configure",
            "customize", "translate", "transcribe", "generate", "write", "draft", "rewrite", "review", "check", "compare",
            "favorite", "bookmark", "print", "full", "enter", "exit", "scroll",
        };

        private static readonly HashSet<String> WebGeneric = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            "undo", "redo", "print", "back", "forward", "go back", "reload", "main menu", "settings", "support", "google apps",
            "more options", "more", "close", "help", "search", "menu", "shortcuts", "apps", "scroll to bottom", "scroll to top",
            "scroll left", "scroll right", "log out", "sign out", "full screen",
        };

        private static readonly Regex ShortcutInLabel =
            new Regex(@"\s*\(((?:[^()]*?)(?:⌘|⌥|⇧|⌃|Ctrl|Cmd|Command|Option|Alt|Shift)(?:[^()]*?))\)\s*$", RegexOptions.IgnoreCase);
        private static readonly Regex Email = new Regex(@"[\w.+-]+@[\w-]+\.[\w.]+");
        private static readonly Regex Quoted = new Regex("[“\"'‘][^”\"'’]{2,}[”\"'’]");

        /// Catalog key for a tab URL: host, plus the first path segment on suite hosts. Null for non-web URLs.
        public static (String Key, String Host)? KeyFor(String url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http"))
            {
                return null;
            }
            var host = u.Host.ToLowerInvariant();
            var seg = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return (SuiteHosts.Contains(host) && seg != null ? $"{host}/{seg}" : host, host);
        }

        /// Path prefix of a site key ("docs.google.com/document" -> "/document"), or null for host-only keys.
        public static String PathPrefix(String key)
        {
            var i = key?.IndexOf('/') ?? -1;
            return i > 0 ? key.Substring(i) : null;
        }

        /// "Q4 plan - Google Sheets" -> "Google Sheets"; falls back to the host.
        public static String DisplayName(String title, String host)
        {
            // The app name is usually the last " - " part without digits ("Google Calendar - Week of Dec 22" -> Google Calendar).
            var parts = (title ?? "").Split(" - ").Select(p => p.Trim()).ToArray();
            var name = parts.Reverse().FirstOrDefault(p => p.Length > 0 && p.Length <= 25 && !p.Any(Char.IsDigit));
            return parts.Length > 1 || (name != null && name == parts[0]) ? name ?? host : host;
        }

        public static AppCatalog Build(JsonElement page, String browserBundle, String key, String host, String name)
        {
            var cat = new AppCatalog { Key = "web:" + key, BundleId = browserBundle, WebKey = key, WebHost = host, Name = name, Version = "web" };
            var seen = new HashSet<String>(StringComparer.OrdinalIgnoreCase);
            var ranked = new List<(MenuAction A, Int32 Score, Int32 Order)>();
            var order = 0;
            foreach (var c in page.GetProperty("controls").EnumerateArray())
            {
                order++;
                // Drop leading icon-font glyphs and symbols (e.g. Expensify's "\uE0xx Show Hidden Tasks").
                var label = new String((c.GetProperty("label").GetString() ?? "").SkipWhile(ch => !Char.IsLetterOrDigit(ch)).ToArray()).Trim();
                String shortcut = null;
                var m = ShortcutInLabel.Match(label);
                if (m.Success)
                {
                    shortcut = m.Groups[1].Value.Trim();
                    label = label.Substring(0, m.Index).Trim();
                }
                // Privacy and noise filter: no emails, quotes, digits (counts, times, dates), "Key: value" status text, long text.
                if (label.Length < 2 || label.Length > 40 || Email.IsMatch(label) || Quoted.IsMatch(label)
                    || label.Any(Char.IsDigit) || label.Contains(':'))
                {
                    continue;
                }
                var toolbar = c.TryGetProperty("toolbar", out var tb) && tb.GetBoolean();
                var firstWord = label.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (!toolbar && shortcut == null && !Verbs.Contains(firstWord))
                {
                    continue;   // likely a person, chat, file or other content
                }
                var lower = label.ToLowerInvariant();
                if (lower.EndsWith(" type") || lower.EndsWith(" options") || lower.EndsWith(" menu") || lower.StartsWith("more "))
                {
                    continue;   // companion pickers ("Select merge type", "Quick sharing actions" menus), not commands
                }
                if (!seen.Add(label))
                {
                    continue;
                }
                var domId = c.TryGetProperty("domId", out var d) ? d.GetString() : null;
                var a = new MenuAction
                {
                    Id = $"{cat.Key}::{label}",
                    BundleId = browserBundle,
                    AppName = name,
                    Path = new List<String> { label },
                    Title = label,
                    Shortcut = shortcut,
                    Generic = WebGeneric.Contains(label),
                    Kind = "web",
                    DomId = domId,
                };
                a.Symbol = IconMapper.SymbolFor(a);
                cat.Actions.Add(a);
                if (!a.Generic && !IconMapper.IsDestructive(a))
                {
                    // Web toolbars: everything on the toolbar is already a "frequent" command, so the ring adds most
                    // value on toolbar commands WITHOUT an easy shortcut. Off the toolbar, a shortcut still signals use.
                    var role = c.TryGetProperty("role", out var r) ? r.GetString() : "";
                    var score = (toolbar ? 2 : 0)
                        + (toolbar ? (shortcut == null ? 1 : 0) : (shortcut != null ? 1 : 0))
                        + (Verbs.Contains(firstWord) ? 1 : 0)
                        + (role == "AXButton" || role == "AXCheckBox" ? 1 : 0);   // direct action, not a picker
                    ranked.Add((a, score, order));
                }
            }
            // Max 2 per leading word (e.g. "Format as currency", "Format as percent") for variety, in page order.
            var ring = new List<MenuAction>();
            foreach (var x in ranked.OrderByDescending(x => x.Score).ThenBy(x => x.Order))
            {
                var w = x.A.Title.Split(' ')[0];
                if (ring.Count < 8 && ring.Count(a => a.Title.Split(' ')[0].Equals(w, StringComparison.OrdinalIgnoreCase)) < 2)
                {
                    ring.Add(x.A);
                }
            }
            cat.Ring = ring.Select(a => a.Id).ToList();
            cat.RingSupported = ranked.Count >= 6;
            return cat;
        }
    }
}
