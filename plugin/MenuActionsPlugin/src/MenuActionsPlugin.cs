namespace Loupedeck.MenuActionsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;
    using System.Threading;

    // Menu Actions: a Smart Actions Ring for any Mac app and for the web app in the active browser tab, with no AI.
    // The plugin exposes one thing: 8 "Smart Ring" slots whose command and icon follow the frontmost app,
    // picked from that app's menu bar by a deterministic rule (see MenuCatalog).
    // Discovery and execution go through the ActionBroker helper (helper/ActionBroker.app) on localhost.
    public class MenuActionsPlugin : Plugin
    {
        public override Boolean UsesApplicationApiOnly => true;
        public override Boolean HasNoApplication => true;

        internal static MenuActionsPlugin Instance { get; private set; }

        internal readonly Object Gate = new Object();
        internal readonly Dictionary<String, AppCatalog> Catalogs = new Dictionary<String, AppCatalog>();
        internal String CurrentKey { get; private set; }   // bundle id, or "web:<site key>"

        internal SmartRingCommand SmartRing { get; set; }

        private Timer _poll;
        private String _cacheFile;
        private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions { WriteIndented = true };

        public MenuActionsPlugin()
        {
            PluginLog.Init(this.Log);
            PluginResources.Init(this.Assembly);
            Instance = this;
        }

        public override void Load()
        {
            var dataDir = this.GetPluginDataDirectory();
            Directory.CreateDirectory(dataDir);
            this._cacheFile = System.IO.Path.Combine(dataDir, "catalogs.json");
            this.LoadCache();
            // Poll the helper for the frontmost app. 750 ms keeps the ring label fresh without load.
            this._poll = new Timer(_ => this.Tick(), null, 0, 750);
            PluginLog.Info($"MenuActions loaded, {this.Catalogs.Count} cached app catalogs");
        }

        public override void Unload() => this._poll?.Dispose();

        private Int32 _busy;
        private Boolean _helperDown;
        private String _lastUrl;
        private String _lastTabError;
        private String _currentVariant;   // catalog key of the page type in the active tab

        internal Boolean HelperDown => this._helperDown;

        private void Tick()
        {
            if (Interlocked.Exchange(ref this._busy, 1) == 1)
            {
                return;
            }
            try
            {
                var front = BridgeClient.GetFrontmost();
                if (front == null)
                {
                    if (!this._helperDown)
                    {
                        PluginLog.Warning("ActionBroker helper not reachable on 127.0.0.1:8791; start helper/ActionBroker.app");
                    }
                    if (!this._helperDown)
                    {
                        this._helperDown = true;
                        this.SmartRing?.Refresh();
                    }
                    return;
                }
                if (this._helperDown)
                {
                    PluginLog.Info("ActionBroker helper reachable again");
                    this._helperDown = false;
                    this.SmartRing?.Refresh();
                }
                var bundle = front.Value.GetProperty("bundleId").GetString();
                var version = front.Value.GetProperty("version").GetString();
                if (String.IsNullOrEmpty(bundle))
                {
                    return;
                }

                // In a browser, the context is the web app in the active tab (if the page gives us enough commands);
                // otherwise it is the app itself.
                var ctx = new Ctx { Key = bundle, Bundle = bundle };
                if (WebCatalog.Browsers.Contains(bundle))
                {
                    var tab = BridgeClient.GetTab(bundle);
                    if (tab != null && tab.Value.TryGetProperty("error", out var tabErr) && tabErr.GetString() != this._lastTabError)
                    {
                        this._lastTabError = tabErr.GetString();
                        PluginLog.Warning($"Can't read the active tab in {bundle}: {this._lastTabError}. " +
                            "Allow ActionBroker under System Settings > Privacy & Security > Automation.");
                    }
                    if (tab != null && tab.Value.TryGetProperty("url", out var u) && WebCatalog.KeyFor(u.GetString()) is { } wk)
                    {
                        var web = new Ctx
                        {
                            Key = "web:" + wk.Key, Bundle = bundle, WebKey = wk.Key, Host = wk.Host,
                            Name = WebCatalog.DisplayName(tab.Value.TryGetProperty("title", out var t) ? t.GetString() : null, wk.Host),
                        };
                        var url = u.GetString();
                        if (url != this._lastUrl)
                        {
                            // New page: read it now and match it to a known page type of this site (or start a new one).
                            this._lastUrl = url;
                            var fresh = this.Fetch(web);
                            if (fresh != null)
                            {
                                this._currentVariant = this.ResolveVariant(web, fresh).Key;
                            }
                            else
                            {
                                this._currentVariant = null;
                                this.Rescan(web, delayMs: 3000, force: true);   // unreadable: helper woke Chrome, look again
                            }
                            // Pages keep loading after the address changes: look again once they have settled.
                            this.Rescan(web, delayMs: 1500, force: true);
                        }
                        AppCatalog variant = null;
                        if (this._currentVariant != null)
                        {
                            lock (this.Gate)
                            {
                                this.Catalogs.TryGetValue(this._currentVariant, out variant);
                            }
                        }
                        if (variant != null && variant.RingSupported)
                        {
                            ctx = new Ctx { Key = variant.Key, Bundle = bundle, WebKey = wk.Key, Host = wk.Host, Name = variant.Name };
                        }
                    }
                }
                if (ctx.Key == this.CurrentKey)
                {
                    return;
                }

                AppCatalog cat;
                lock (this.Gate)
                {
                    this.Catalogs.TryGetValue(ctx.Key, out cat);
                }
                var firstSeen = cat == null || (ctx.WebKey == null && cat.Version != version);
                if (firstSeen)
                {
                    cat = this.Fetch(ctx);
                    if (cat == null)
                    {
                        return;
                    }
                    lock (this.Gate)
                    {
                        this.Catalogs[ctx.Key] = cat;
                    }
                    this.SaveCache();
                    PluginLog.Info($"Discovered {cat.Name} {cat.Version}: {cat.Actions.Count} commands, ring supported={cat.RingSupported}");
                }

                this.CurrentKey = ctx.Key;
                this.PrefetchRing(cat);
                this.SmartRing?.Refresh();

                // Menus and pages can still be filling in, and some change with state (e.g. Zoom's meeting
                // controls). Re-read in the background, off the critical path: new contexts twice while they
                // settle, known ones once per switch (throttled).
                if (firstSeen)
                {
                    this.Rescan(ctx, delayMs: 2500, force: true);
                    this.Rescan(ctx, delayMs: 8000, force: true);
                }
                else
                {
                    this.Rescan(ctx, delayMs: 0, force: false);
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "poll failed");
            }
            finally
            {
                Interlocked.Exchange(ref this._busy, 0);
            }
        }

        // What the ring is following: an app (Key = bundle id) or a web app in a browser tab (Key = "web:<site>").
        internal sealed class Ctx
        {
            public String Key { get; set; }

            public String Bundle { get; set; }

            public String WebKey { get; set; }

            public String Host { get; set; }

            public String Name { get; set; }
        }

        private AppCatalog Fetch(Ctx ctx)
        {
            if (ctx.WebKey != null)
            {
                var page = BridgeClient.GetPageCommands(ctx.Bundle, ctx.Host, WebCatalog.PathPrefix(ctx.WebKey));
                if (page != null && page.Value.TryGetProperty("controls", out _))
                {
                    return WebCatalog.Build(page.Value, ctx.Bundle, ctx.WebKey, ctx.Host, ctx.Name);
                }
                var why = page != null && page.Value.TryGetProperty("error", out var e) ? e.GetString() : "helper unreachable";
                PluginLog.Info($"Page not readable for {ctx.Name} ({ctx.WebKey}): {why}; retrying in 3 s");
                return null;
            }
            var menus = BridgeClient.GetMenus(ctx.Bundle);
            return menus != null ? MenuCatalog.Build(menus.Value) : null;
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, DateTime> _lastScan =
            new System.Collections.Concurrent.ConcurrentDictionary<String, DateTime>();

        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, Byte> _scanning =
            new System.Collections.Concurrent.ConcurrentDictionary<String, Byte>();

        // Background re-read of an app's menus. Swaps in the new catalog only if commands or the ring changed.
        private void Rescan(Ctx ctx, Int32 delayMs, Boolean force, Int32 minGapSeconds = 10)
        {
            System.Threading.Tasks.Task.Run(async () =>
            {
                if (delayMs > 0)
                {
                    await System.Threading.Tasks.Task.Delay(delayMs);
                }
                var bundle = ctx.Key;
                if (!force && this._lastScan.TryGetValue(bundle, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(minGapSeconds))
                {
                    return;   // switched back and forth quickly: skip
                }
                if (!this._scanning.TryAdd(bundle, 0))
                {
                    return;   // one rescan per app at a time
                }
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var fresh = this.Fetch(ctx);
                    this._lastScan[bundle] = DateTime.UtcNow;
                    if (fresh == null)
                    {
                        return;
                    }
                    if (ctx.WebKey != null)
                    {
                        var v = this.ResolveVariant(ctx, fresh);
                        if (this._lastUrl != null && WebCatalog.KeyFor(this._lastUrl)?.Key == ctx.WebKey && v.Key != this._currentVariant)
                        {
                            this._currentVariant = v.Key;
                            this.CurrentKey = null;   // next tick switches the ring to this page type
                        }
                        else if (this.CurrentKey == v.Key)
                        {
                            this.PrefetchRing(v);
                            this.SmartRing?.Refresh();
                        }
                        else if (v.RingSupported && this.CurrentKey == ctx.Bundle && this._currentVariant == v.Key)
                        {
                            this.CurrentKey = null;   // was showing the browser ring: switch to the web ring
                        }
                        return;
                    }
                    AppCatalog old;
                    lock (this.Gate)
                    {
                        this.Catalogs.TryGetValue(bundle, out old);
                    }
                    // Keep muscle memory: commands that still exist keep their slot; only slots whose command
                    // disappeared are refilled, from the fresh ranking, in order.
                    if (old != null && old.Version == fresh.Version)
                    {
                        fresh.Ring = StableRing(old, fresh);
                    }
                    var oldIds = new HashSet<String>(old?.Actions.Select(a => a.Id) ?? Enumerable.Empty<String>());
                    var newIds = new HashSet<String>(fresh.Actions.Select(a => a.Id));
                    var added = newIds.Count(id => !oldIds.Contains(id));
                    var removed = oldIds.Count(id => !newIds.Contains(id));
                    var ringChanged = old == null || !old.Ring.SequenceEqual(fresh.Ring);
                    if (added == 0 && removed == 0 && !ringChanged)
                    {
                        PluginLog.Verbose($"Rescan {fresh.Name}: unchanged ({sw.ElapsedMilliseconds} ms)");
                        return;
                    }
                    lock (this.Gate)
                    {
                        this.Catalogs[bundle] = fresh;
                    }
                    this.SaveCache();
                    if (this.CurrentKey == bundle)
                    {
                        this.PrefetchRing(fresh);
                        this.SmartRing?.Refresh();
                    }
                    PluginLog.Info($"Rescan {fresh.Name}: +{added} / -{removed} commands, ring changed={ringChanged} ({sw.ElapsedMilliseconds} ms)");
                }
                catch (Exception ex)
                {
                    PluginLog.Warning(ex, $"rescan {bundle} failed");
                }
                finally
                {
                    this._scanning.TryRemove(bundle, out _);
                }
            });
        }

        // Keep muscle memory: commands that still exist keep their slot; only slots whose command disappeared are
        // refilled from the fresh ranking, in order.
        private static List<String> StableRing(AppCatalog old, AppCatalog fresh)
        {
            var stable = old.Ring.Select(id => fresh.Actions.Any(a => a.Id == id) ? id : null).ToList();
            var fill = new Queue<String>(fresh.Ring.Where(id => !stable.Contains(id)));
            for (var i = 0; i < stable.Count; i++)
            {
                stable[i] ??= fill.Count > 0 ? fill.Dequeue() : null;
            }
            while (stable.Count < 8 && fill.Count > 0)
            {
                stable.Add(fill.Dequeue());
            }
            return stable.Where(id => id != null).ToList();
        }

        private const Double SamePageType = 0.5;   // share of commands two pages need in common to share a ring
        private const Int32 MaxPageTypes = 6;

        // Page types are recognised by what the page offers, not by its address: addresses carry document ids and
        // user/org names, and many web apps switch tools without changing the address.
        private readonly Object _variantGate = new Object();

        private AppCatalog ResolveVariant(Ctx web, AppCatalog fresh)
        {
            lock (this._variantGate)
            {
                return this.ResolveVariantLocked(web, fresh);
            }
        }

        private AppCatalog ResolveVariantLocked(Ctx web, AppCatalog fresh)
        {
            List<AppCatalog> variants;
            lock (this.Gate)
            {
                variants = this.Catalogs.Values.Where(c => c.WebKey == web.WebKey).ToList();
            }
            var freshLabels = new HashSet<String>(fresh.Actions.Select(a => a.Title), StringComparer.OrdinalIgnoreCase);
            Double Similarity(AppCatalog c)
            {
                var labels = new HashSet<String>(c.Actions.Select(a => a.Title), StringComparer.OrdinalIgnoreCase);
                var union = labels.Union(freshLabels, StringComparer.OrdinalIgnoreCase).Count();
                return union == 0 ? 0 : (Double)labels.Intersect(freshLabels, StringComparer.OrdinalIgnoreCase).Count() / union;
            }
            var best = variants.OrderByDescending(Similarity).FirstOrDefault();
            var score = best != null ? Similarity(best) : 0;
            String key;
            if (best != null && (score >= SamePageType || variants.Count >= MaxPageTypes))
            {
                key = best.Key;
            }
            else
            {
                var n = 1;
                while (variants.Any(v => v.Key == (n == 1 ? $"web:{web.WebKey}" : $"web:{web.WebKey}#{n}")))
                {
                    n++;
                }
                key = n == 1 ? $"web:{web.WebKey}" : $"web:{web.WebKey}#{n}";
            }
            var isNew = best == null || key != best.Key;
            // A thin read (too few commands for a ring) is often a page still loading or a home screen. Don't let it
            // become a page type of its own when the site already has a real one; hand back an unsaved catalog instead.
            if (isNew && !fresh.RingSupported && variants.Any(c => c.RingSupported))
            {
                return ReKey(fresh, $"web:{web.WebKey}#transient");
            }
            var v = ReKey(fresh, key);
            if (!isNew)
            {
                v.Ring = StableRing(best, v);
            }
            lock (this.Gate)
            {
                this.Catalogs[key] = v;
                if (v.RingSupported)
                {
                    // Once a site has a real page type, drop the thin ones recorded before (loading states, home screens).
                    foreach (var thin in variants.Where(c => !c.RingSupported && c.Key != key).Select(c => c.Key).ToList())
                    {
                        this.Catalogs.Remove(thin);
                    }
                }
            }
            this.SaveCache();
            if (isNew)
            {
                PluginLog.Info($"New page type for {v.Name} ({key}): {v.Actions.Count} controls, ring supported={v.RingSupported}" +
                    (best != null ? $", {score:P0} like the closest known one" : ""));
            }
            return v;
        }

        // Re-key a freshly built web catalog (and its action ids) to a page-type key like "web:site#2".
        private static AppCatalog ReKey(AppCatalog c, String key)
        {
            String Id(String old) => key + "::" + old.Substring(old.IndexOf("::", StringComparison.Ordinal) + 2);
            foreach (var a in c.Actions)
            {
                a.Id = Id(a.Id);
            }
            c.Ring = c.Ring.Select(Id).ToList();
            c.Key = key;
            return c;
        }

        private readonly System.Collections.Concurrent.ConcurrentDictionary<String, BitmapImage> _icons =
            new System.Collections.Concurrent.ConcurrentDictionary<String, BitmapImage>();

        // Icon for an action at a given size, rendered by the helper once and cached in memory.
        internal BitmapImage IconFor(MenuAction a, PluginImageSize size)
        {
            var px = size == PluginImageSize.Width60 ? 50 : size == PluginImageSize.Width90 ? 80 : 116;
            var key = $"{a.Id}@{px}";
            if (this._icons.TryGetValue(key, out var cached))
            {
                return cached;
            }
            var webKey = a.Kind == "web" ? a.Id.Split("::")[0].Substring(4).Split('#')[0] : null;
            var png = BridgeClient.GetIcon(a.BundleId, a.Symbol, a.Title, px, webKey);
            if (png == null || !BitmapImage.TryCreateFromArray(png, out var img))
            {
                return null;   // not cached, so it is retried once the helper is back
            }
            this._icons[key] = img;
            return img;
        }

        // Render the 8 ring icons up front so the first ring open after a switch is instant.
        private void PrefetchRing(AppCatalog cat)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var id in cat.Ring)
            {
                var a = this.FindAction(id);
                if (a != null)
                {
                    this.IconFor(a, PluginImageSize.Width116);
                }
            }
            PluginLog.Info($"Icons for {cat.Name} ring: {cat.Ring.Count} rendered in {sw.ElapsedMilliseconds} ms " +
                $"({cat.Ring.Select(this.FindAction).Count(a => a?.Symbol != null)} symbols, rest monograms)");
        }

        internal MenuAction FindAction(String id)
        {
            var bundle = id.Split("::")[0];
            lock (this.Gate)
            {
                return this.Catalogs.TryGetValue(bundle, out var c) ? c.Actions.FirstOrDefault(a => a.Id == id) : null;
            }
        }

        internal AppCatalog CurrentCatalog()
        {
            lock (this.Gate)
            {
                return this.CurrentKey != null && this.Catalogs.TryGetValue(this.CurrentKey, out var c) ? c : null;
            }
        }

        internal void Run(MenuAction a, String source)
        {
            String result;
            if (a.Kind == "web")
            {
                AppCatalog cat;
                lock (this.Gate)
                {
                    this.Catalogs.TryGetValue(a.Id.Split("::")[0], out cat);
                }
                result = BridgeClient.PressPage(a.BundleId, cat?.WebHost, a.DomId, a.Title, WebCatalog.PathPrefix(cat?.WebKey));
            }
            else
            {
                result = BridgeClient.Press(a.BundleId, a.Path);
            }
            PluginLog.Info($"{source}: {a.AppName} > {String.Join(" > ", a.Path)} -> {result}");
        }

        private void LoadCache()
        {
            try
            {
                if (File.Exists(this._cacheFile))
                {
                    var list = JsonSerializer.Deserialize<List<AppCatalog>>(File.ReadAllText(this._cacheFile));
                    lock (this.Gate)
                    {
                        foreach (var c in list)
                        {
                            this.Catalogs[c.Key ?? c.BundleId] = c;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "cache load failed");
            }
        }

        private void SaveCache()
        {
            try
            {
                List<AppCatalog> list;
                lock (this.Gate)
                {
                    list = this.Catalogs.Values.ToList();
                }
                File.WriteAllText(this._cacheFile, JsonSerializer.Serialize(list, JsonOpts));
            }
            catch (Exception ex)
            {
                PluginLog.Warning(ex, "cache save failed");
            }
        }
    }
}
