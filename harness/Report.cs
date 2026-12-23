namespace Loupedeck.MenuActionsPlugin.Harness
{
    using System.Net;
    using System.Text;

    // Self-contained HTML report using Options+ tokens (brand/options-plus-tokens.css).
    internal static class Report
    {
        public static String Html(List<SiteResult> rs, String stamp)
        {
            var measured = rs.Where(r => r.Status != "not a web page").ToList();
            var rings = measured.Where(r => r.Status == "ring").ToList();
            Int32 N(String s) => measured.Count(r => r.Status == s);
            String E(String s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder();
            sb.Append($@"<!doctype html><html lang=""en""><head><meta charset=""utf-8""><title>Web Smart Ring coverage {stamp}</title>
<link rel=""stylesheet"" href=""../../../../brand/options-plus-tokens.css"">
<style>
body{{font-family:var(--font-family-body,sans-serif);color:var(--color-text-default);background:var(--color-background-default);margin:0;padding:32px;font-size:14px}}
h1{{font-family:var(--font-family-heading,sans-serif);font-size:24px;margin:0 0 4px}} .sub{{color:var(--color-text-subtle);margin:0 0 24px}}
.kpis{{display:flex;gap:16px;flex-wrap:wrap;margin-bottom:24px}} .kpi{{border:1px solid var(--color-border-default);border-radius:8px;padding:16px;min-width:140px;background:var(--color-surface-raised-default)}}
.kpi b{{display:block;font-size:24px}} table{{border-collapse:collapse;width:100%}} th,td{{text-align:left;padding:8px;border-bottom:1px solid var(--color-border-default);vertical-align:top}}
th{{font-size:12px;color:var(--color-text-subtle);font-weight:normal}} .pill{{display:inline-block;padding:2px 8px;border-radius:4px;font-size:12px}}
.ring{{background:var(--color-surface-status-success)}} .fallback{{background:var(--color-surface-status-neutral)}} .unreadable,.login{{background:var(--color-surface-status-warning)}}
.flag{{color:var(--color-text-status-error)}} .muted{{color:var(--color-text-subtle)}} details summary{{cursor:pointer;color:var(--color-text-link-default)}}
</style></head><body>
<h1>Web Smart Ring coverage</h1><p class=""sub"">{stamp} · plugin's own WebCatalog rules · read-only · labels below are page content: this file stays on this Mac (git-ignored)</p>
<div class=""kpis"">
<div class=""kpi""><b>{measured.Count}</b>sites measured</div>
<div class=""kpi""><b>{rings.Count}</b>got a ring ({(measured.Count > 0 ? 100 * rings.Count / measured.Count : 0)}%)</div>
<div class=""kpi""><b>{N("fallback")}</b>fall back to Chrome ring</div>
<div class=""kpi""><b>{N("unreadable") + N("login page")}</b>unreadable or login page</div>
<div class=""kpi""><b>{rings.Sum(r => r.RealIcons)}/{rings.Sum(r => r.Ring.Count)}</b>real icons on rings</div>
<div class=""kpi""><b>{measured.Sum(r => r.PrivacyFlags.Count)}</b>labels to review</div>
</div>
<table><tr><th>Site</th><th>Result</th><th>Page controls → kept</th><th>Ring (icon)</th><th>Review</th></tr>");
            foreach (var r in measured.OrderBy(r => r.Status).ThenBy(r => r.Name))
            {
                var cls = r.Status == "login page" ? "login" : r.Status;
                var ring = r.Ring.Count == 0 ? "<span class=\"muted\">–</span>"
                    : String.Join(" · ", r.Ring.Select(s => $"{E(s.Title)} <span class=\"muted\">({E(s.Symbol ?? "letter")})</span>"));
                var dropped = r.RawLabels.Where(l => !r.KeptLabels.Contains(l)).ToList();
                sb.Append($@"<tr><td><b>{E(r.Name)}</b><br><span class=""muted"">{E(r.Key)}</span></td>
<td><span class=""pill {cls}"">{E(r.Status)}</span>{(r.Retried ? "<br><span class=\"muted\">retried after wake</span>" : "")}<br><span class=""muted"">{r.ReadMs} ms</span></td>
<td>{r.RawControls} → {r.Kept}<details><summary>labels</summary><b>Kept:</b> {E(String.Join(" · ", r.KeptLabels))}<br><b>Dropped:</b> {E(String.Join(" · ", dropped))}</details></td>
<td>{ring}</td><td class=""flag"">{E(String.Join(", ", r.PrivacyFlags))}</td></tr>");
            }
            sb.Append("</table></body></html>");
            return sb.ToString();
        }
    }
}
