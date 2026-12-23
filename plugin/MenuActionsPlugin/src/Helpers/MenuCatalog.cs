namespace Loupedeck.MenuActionsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json;
    using System.Text.RegularExpressions;

    // One discovered menu command.
    public sealed class MenuAction
    {
        public String Id { get; set; }            // "<bundle>::<Top>/<Sub>/<Item>"
        public String BundleId { get; set; }
        public String AppName { get; set; }
        public List<String> Path { get; set; }
        public String Title { get; set; }
        public String Shortcut { get; set; }
        public Boolean Generic { get; set; }

        public String Symbol { get; set; }

        public String Kind { get; set; } = "menu";   // "menu" (Mac menu bar) or "web" (control inside a page)

        public String DomId { get; set; }
    }

    public sealed class AppCatalog
    {
        public String Key { get; set; }        // bundle id, or "web:<site key>" for a web app

        public String WebKey { get; set; }

        public String WebHost { get; set; }

        public String BundleId { get; set; }
        public String Name { get; set; }
        public String Version { get; set; }
        public List<MenuAction> Actions { get; set; } = new List<MenuAction>();
        public List<String> Ring { get; set; } = new List<String>();   // action ids for the 8 slots
        public Boolean RingSupported { get; set; }
    }

    // Deterministic, no-AI catalog building: privacy filter, generic flagging and the ring rule.
    // Mirrors the M1 Python filter (the M1 experiment (not included)) so results are comparable.
    public static class MenuCatalog
    {
        // Menus whose children are user content (history, bookmarks, windows, recents, accounts, installed apps).
        private static readonly HashSet<String> UserContentMenus = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            "History", "Bookmarks", "Window", "Open Recent", "Recent", "Recents", "Recent Items", "Recently Closed",
            "Profiles", "Favorites", "Services", "Switch account", "Sign out", "Workspace", "Recent Files",
            "Open Recent File", "Recent Folders", "Open With", "Always Open With", "Share", "Move to", "Copy to", "Tags",
        };

        // macOS text-system submenus every app inherits: never app-specific.
        private static readonly HashSet<String> SystemSubmenus = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            "Substitutions", "Transformations", "Speech", "Spelling and Grammar", "Font", "AutoFill", "Writing Tools",
            "Interface Scale", "Writing Direction", "Text", "Emoji & Symbols",
        };

        private static readonly HashSet<String> GenericTitles = new HashSet<String>(StringComparer.OrdinalIgnoreCase)
        {
            "undo", "redo", "cut", "copy", "paste", "select all", "paste and match style", "delete", "find", "find…",
            "find...", "settings…", "settings...", "preferences…", "preferences...", "close", "close window", "close all",
            "minimize", "minimize all", "zoom", "fill", "center", "enter full screen", "exit full screen",
            "toggle full screen", "actual size", "zoom in", "zoom out", "start dictation", "start dictation…",
            "emoji & symbols", "show all", "return to previous size", "bring all to front", "new window", "print…",
            "print...", "reload", "force reload",
        };

        private static readonly String[] GenericPrefixes = { "hide ", "quit ", "about ", "check for updates", "uninstall ", "undo ", "redo " };
        private static readonly HashSet<String> StandardTopMenus = new HashSet<String> { "File", "Edit", "View", "Window", "Help", "Format" };

        private static readonly Regex Email = new Regex(@"[\w.+-]+@[\w-]+\.[\w.]+");
        private static readonly Regex PathLike = new Regex(@"(^/|~/|\\|\.(pdf|psd|ai|docx?|xlsx?|pptx?|png|jpe?g|txt|md|json|py|swift)$)", RegexOptions.IgnoreCase);
        private static readonly Regex Quoted = new Regex("[“\"'‘][^”\"'’]{2,}[”\"'’]");

        public static AppCatalog Build(JsonElement menus)
        {
            var cat = new AppCatalog
            {
                Key = menus.GetProperty("bundleId").GetString(),
                BundleId = menus.GetProperty("bundleId").GetString(),
                Name = menus.GetProperty("name").GetString(),
                Version = menus.GetProperty("version").GetString(),
            };
            var tops = menus.GetProperty("topMenus").EnumerateArray().Select(e => e.GetString()).ToList();
            var appMenu = tops.FirstOrDefault() ?? "";
            var seen = new HashSet<String>();

            foreach (var it in menus.GetProperty("items").EnumerateArray())
            {
                if (it.GetProperty("hasSubmenu").GetBoolean())
                {
                    continue;
                }
                var path = it.GetProperty("path").EnumerateArray().Select(e => e.GetString()).ToList();
                var title = it.GetProperty("title").GetString();
                if (IsUserContent(path, title))
                {
                    continue;
                }
                var id = cat.BundleId + "::" + String.Join("/", path);
                if (!seen.Add(id))
                {
                    continue;
                }
                var t = title.Trim();
                var generic = GenericTitles.Contains(t)
                    || GenericPrefixes.Any(p => t.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    || path[0] == "Window" || path[0] == "Help"
                    || (path[0] == appMenu && !t.StartsWith("Settings", StringComparison.OrdinalIgnoreCase))
                    || path.Take(path.Count - 1).Any(SystemSubmenus.Contains);
                cat.Actions.Add(new MenuAction
                {
                    Id = id,
                    BundleId = cat.BundleId,
                    AppName = cat.Name,
                    Path = path,
                    Title = t.TrimEnd('…', '.'),
                    Shortcut = it.TryGetProperty("shortcut", out var sc) ? sc.GetString() : null,
                    Generic = generic,
                });
                cat.Actions[^1].Symbol = IconMapper.SymbolFor(cat.Actions[^1]);
            }

            // Ring rule (no AI): rank app-specific commands by two signals the app's own designers gave us:
            //   +2 if the command lives in an app-specific top menu (Go, Conversation, Layer...), not File/Edit/View
            //   +1 if the app assigned it a keyboard shortcut (a frequency signal)
            // Max 3 per top menu for variety. Menu order breaks ties.
            var candidates = cat.Actions.Where(a => !a.Generic && !IconMapper.IsDestructive(a)).ToList();
            var ranked = candidates
                .Select((a, i) => (a, i, score: (StandardTopMenus.Contains(a.Path[0]) ? 0 : 2) + (a.Shortcut != null ? 1 : 0)))
                .OrderByDescending(x => x.score).ThenBy(x => x.i)
                .Select(x => x.a).ToList();
            var ring = new List<MenuAction>();
            foreach (var a in ranked)
            {
                if (ring.Count < 8 && ring.Count(r => r.Path[0] == a.Path[0]) < 3)
                {
                    ring.Add(a);
                }
            }
            foreach (var a in ranked)   // second pass: fill any empty slots ignoring the per-menu cap
            {
                if (ring.Count < 8 && !ring.Contains(a))
                {
                    ring.Add(a);
                }
            }
            cat.Ring = ring.Select(a => a.Id).ToList();

            // Thin-menu apps (Teams, Zoom, Figma) don't expose enough to build a useful ring without curation.
            cat.RingSupported = candidates.Count(a => a.Shortcut != null) >= 6;
            return cat;
        }

        private static Boolean IsUserContent(List<String> path, String title) =>
            path.Take(path.Count - 1).Any(UserContentMenus.Contains)
            || path.Any(p => Email.IsMatch(p))
            || PathLike.IsMatch(title)
            || path.Any(p => Quoted.IsMatch(p));
    }
}
