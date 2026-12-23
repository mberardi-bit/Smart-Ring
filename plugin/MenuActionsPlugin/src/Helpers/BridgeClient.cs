namespace Loupedeck.MenuActionsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Net.Http;
    using System.Text;
    using System.Text.Json;

    // Talks to the ActionBroker helper (helper) on 127.0.0.1:8791.
    // The helper owns the macOS Accessibility permission; in production this would be the Options+ agent.
    internal static class BridgeClient
    {
        private static readonly HttpClient Http = new HttpClient
        {
            BaseAddress = new Uri("http://127.0.0.1:8791"),
            Timeout = TimeSpan.FromSeconds(5),
        };

        public static JsonElement? GetFrontmost() => Get("/frontmost");

        public static JsonElement? GetMenus(String bundleId) => Get("/menus?bundle=" + Uri.EscapeDataString(bundleId));

        public static JsonElement? GetTab(String browserBundle) => Get("/tab?bundle=" + Uri.EscapeDataString(browserBundle));

        // pathPrefix tells apart apps that share a host (docs.google.com/document vs /presentation).
        public static JsonElement? GetPageCommands(String browserBundle, String host, String pathPrefix) =>
            Get($"/pagecmds?bundle={Uri.EscapeDataString(browserBundle)}&host={Uri.EscapeDataString(host ?? "")}&path={Uri.EscapeDataString(pathPrefix ?? "")}");

        public static String PressPage(String browserBundle, String host, String domId, String label, String pathPrefix)
        {
            var r = Post("/presspage", new { bundle = browserBundle, host, domId, label, path = pathPrefix });
            return r?.GetProperty("result").GetString() ?? "bridge_unreachable";
        }

        public static Byte[] GetIcon(String bundleId, String symbol, String text, Int32 size, String webKey = null)
        {
            try
            {
                var url = $"/icon?bundle={Uri.EscapeDataString(bundleId)}&symbol={Uri.EscapeDataString(symbol ?? "")}&text={Uri.EscapeDataString(text ?? "?")}&size={size}&web={Uri.EscapeDataString(webKey ?? "")}";
                var res = Http.GetAsync(url).GetAwaiter().GetResult();
                return res.IsSuccessStatusCode ? res.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static String Press(String bundleId, IReadOnlyList<String> path)
        {
            var r = Post("/press", new { bundle = bundleId, path });
            return r?.GetProperty("result").GetString() ?? "bridge_unreachable";
        }

        private static JsonElement? Get(String url)
        {
            try
            {
                var res = Http.GetAsync(url).GetAwaiter().GetResult();
                if (!res.IsSuccessStatusCode)
                {
                    return null;
                }
                return JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
            }
            catch (Exception ex)
            {
                _ = ex;
                return null;
            }
        }

        private static JsonElement? Post(String url, Object body)
        {
            try
            {
                var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
                var res = Http.PostAsync(url, content).GetAwaiter().GetResult();
                return JsonDocument.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement.Clone();
            }
            catch (Exception ex)
            {
                PluginLog.Warning($"bridge POST {url} failed: {ex.Message}");
                return null;
            }
        }
    }
}
