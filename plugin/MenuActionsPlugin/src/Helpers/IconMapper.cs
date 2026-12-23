namespace Loupedeck.MenuActionsPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    // No-AI icon choice: a keyword table from command wording to SF Symbol names.
    // Phrase rules win over single words; title words win over the parent menu's words.
    // Unmatched commands fall back to a monogram (first letter), drawn by the helper.
    public static class IconMapper
    {
        private static readonly (String Phrase, String Symbol)[] Phrases =
        {
            ("new folder", "folder.badge.plus"), ("new tab", "plus.square.on.square"), ("new window", "macwindow.badge.plus"),
            ("new finder window", "macwindow.badge.plus"), ("new message", "square.and.pencil"), ("new note", "square.and.pencil"),
            ("new chat", "square.and.pencil"), ("new session", "square.and.pencil"), ("new channel", "number.square"),
            ("new canvas", "doc.richtext"), ("incognito", "eye.slash"), ("private window", "eye.slash"),
            ("reopen closed", "arrow.uturn.backward"), ("split view", "rectangle.split.2x1"), ("split", "rectangle.split.2x1"),
            ("next tab", "arrow.right.square"), ("previous tab", "arrow.left.square"), ("find next", "chevron.down"),
            ("find previous", "chevron.up"), ("search the web", "globe"), ("open file", "doc"), ("open folder", "folder"),
            ("enclosing folder", "arrow.turn.left.up"), ("go to folder", "folder.badge.questionmark"),
            ("copy as link", "link"), ("add link", "link"), ("paste item", "doc.on.clipboard"), ("move item", "arrow.right.doc.on.clipboard"),
            ("switch to channel", "arrow.left.arrow.right"), ("all unreads", "tray.full"), ("all dms", "person.2"),
            ("direct messages", "person.2"), ("previous session", "clock.arrow.circlepath"), ("as icons", "square.grid.2x2"),
            ("as list", "list.bullet"), ("as columns", "rectangle.split.3x1"), ("as gallery", "photo.on.rectangle"),
            ("show sidebar", "sidebar.left"), ("toggle sidebar", "sidebar.left"), ("get info", "info.circle"),
            ("command palette", "command"), ("go to definition", "arrow.right.circle"), ("find in files", "doc.text.magnifyingglass"),
            ("start debugging", "ant"), ("run without", "play"), ("select subject", "person.crop.rectangle"),
            ("screen share", "rectangle.on.rectangle"), ("font size", "textformat.size"), ("strikethrough", "strikethrough"),
            ("hide the menus", "menubar.rectangle"), ("paint format", "paintbrush.pointed"), ("currency", "dollarsign.circle"),
            ("percent", "percent"), ("decrease decimal", "arrow.left.to.line"), ("increase decimal", "arrow.right.to.line"), ("decimal", "number"), ("merge", "arrow.right.and.line.vertical.and.arrow.left"),
            ("chart", "chart.bar"), ("filter", "line.3.horizontal.decrease.circle"), ("summarize", "sparkles"),
            ("text color", "textformat"), ("fill color", "paintbrush"), ("borders", "square.dashed"),
            ("align", "align.horizontal.left"), ("wrapping", "text.alignleft"), ("rotation", "rotate.right"),
            ("functions", "function"), ("side panel", "sidebar.right"), ("ask gemini", "sparkles"), ("share screen", "rectangle.on.rectangle"), ("check spelling", "textformat.abc"),
        };

        private static readonly Dictionary<String, String> Words = new Dictionary<String, String>(StringComparer.OrdinalIgnoreCase)
        {
            ["new"] = "plus", ["create"] = "plus", ["add"] = "plus", ["search"] = "magnifyingglass", ["find"] = "magnifyingglass",
            ["back"] = "chevron.left", ["forward"] = "chevron.right", ["previous"] = "chevron.left", ["next"] = "chevron.right",
            ["threads"] = "bubble.left.and.bubble.right", ["thread"] = "bubble.left.and.bubble.right", ["message"] = "message",
            ["chat"] = "bubble.left", ["session"] = "bubble.left", ["conversation"] = "bubble.left", ["channel"] = "number",
            ["folder"] = "folder", ["file"] = "doc", ["document"] = "doc", ["tab"] = "square.on.square", ["window"] = "macwindow",
            ["link"] = "link", ["paste"] = "doc.on.clipboard", ["copy"] = "doc.on.doc", ["duplicate"] = "plus.square.on.square",
            ["attach"] = "paperclip", ["attachment"] = "paperclip", ["title"] = "textformat.size", ["heading"] = "textformat",
            ["subheading"] = "textformat", ["body"] = "text.alignleft", ["bold"] = "bold", ["italic"] = "italic",
            ["underline"] = "underline", ["list"] = "list.bullet", ["checklist"] = "checklist", ["table"] = "tablecells",
            ["image"] = "photo", ["photo"] = "photo", ["rename"] = "pencil", ["edit"] = "pencil", ["compress"] = "archivebox",
            ["archive"] = "archivebox", ["info"] = "info.circle", ["tag"] = "tag", ["star"] = "star", ["favorite"] = "star",
            ["bookmark"] = "bookmark", ["history"] = "clock", ["downloads"] = "arrow.down.circle", ["download"] = "arrow.down.circle",
            ["upload"] = "arrow.up.circle", ["share"] = "square.and.arrow.up", ["export"] = "square.and.arrow.up",
            ["import"] = "square.and.arrow.down", ["print"] = "printer", ["reload"] = "arrow.clockwise", ["refresh"] = "arrow.clockwise",
            ["sidebar"] = "sidebar.left", ["inspector"] = "sidebar.right", ["terminal"] = "terminal", ["run"] = "play",
            ["start"] = "play", ["stop"] = "stop", ["pause"] = "pause", ["debug"] = "ant", ["comment"] = "text.bubble",
            ["comments"] = "text.bubble", ["mute"] = "mic.slash", ["microphone"] = "mic", ["camera"] = "video", ["video"] = "video",
            ["calendar"] = "calendar", ["send"] = "paperplane", ["mail"] = "envelope", ["lock"] = "lock", ["select"] = "cursorarrow.rays",
            ["sort"] = "arrow.up.arrow.down", ["home"] = "house", ["desktop"] = "menubar.dock.rectangle", ["documents"] = "doc.text",
            ["applications"] = "app", ["activity"] = "bell", ["notifications"] = "bell", ["people"] = "person.2", ["user"] = "person",
            ["canvas"] = "doc.richtext", ["unreads"] = "tray.full", ["dms"] = "person.2", ["huddle"] = "headphones",
            ["mention"] = "at", ["mentions"] = "at", ["emoji"] = "face.smiling", ["reaction"] = "face.smiling", ["code"] = "chevron.left.forwardslash.chevron.right",
            ["format"] = "textformat", ["align"] = "align.horizontal.center", ["crop"] = "crop", ["rotate"] = "rotate.right",
            ["flip"] = "arrow.left.and.right.righttriangle.left.righttriangle.right", ["layer"] = "square.3.layers.3d",
            ["mask"] = "theatermasks", ["fill"] = "drop", ["color"] = "paintpalette", ["brush"] = "paintbrush", ["text"] = "textformat",
            ["page"] = "doc", ["pages"] = "doc.on.doc", ["redact"] = "eye.slash", ["combine"] = "square.stack", ["ocr"] = "doc.viewfinder",
            ["scan"] = "doc.viewfinder", ["sign"] = "signature", ["zoom"] = "plus.magnifyingglass", ["save"] = "square.and.arrow.down",
            ["open"] = "arrow.up.forward.app", ["close"] = "xmark", ["minimize"] = "minus", ["settings"] = "gearshape",
            ["preferences"] = "gearshape", ["help"] = "questionmark.circle", ["enclosing"] = "arrow.turn.left.up",
            ["incognito"] = "eye.slash", ["private"] = "eye.slash", ["voice"] = "mic", ["audio"] = "waveform",
            ["skills"] = "wand.and.stars", ["assistants"] = "person.crop.circle", ["presets"] = "slider.horizontal.3",
            ["theme"] = "circle.lefthalf.filled", ["advice"] = "lightbulb", ["replay"] = "arrow.counterclockwise",
            ["animation"] = "play.circle", ["watch"] = "eye", ["details"] = "info.circle", ["data"] = "tablecells",
            ["sheet"] = "tablecells", ["tasks"] = "checklist", ["hidden"] = "eye.slash", ["explore"] = "binoculars",
            ["overlay"] = "rectangle.on.rectangle", ["gallery"] = "square.grid.2x2", ["library"] = "books.vertical", ["reader"] = "doc.plaintext", ["translate"] = "character.book.closed",
        };

        // Commands that destroy or discard content never go on the Smart Ring (they stay assignable by hand).
        private static readonly String[] Destructive = { "delete", "erase", "remove", "empty trash", "discard", "clear", "revert", "sign out", "log out", "uninstall", "reset" };

        public static Boolean IsDestructive(MenuAction a) =>
            Destructive.Any(d => a.Title.Contains(d, StringComparison.OrdinalIgnoreCase));

        public static String SymbolFor(MenuAction a)
        {
            var title = a.Title.ToLowerInvariant();
            foreach (var (phrase, symbol) in Phrases)
            {
                if (title.Contains(phrase))
                {
                    return symbol;
                }
            }
            // The object of a command picks the best icon ("Create image" -> image, "Start voice recording" -> voice),
            // so match words from the end; the verb is the last resort.
            foreach (var w in Tokens(a.Title).Reverse())
            {
                if (Words.TryGetValue(w, out var s))
                {
                    return s;
                }
            }
            for (var i = a.Path.Count - 2; i >= 0; i--)   // parent menus, nearest first (e.g. "Go", "Tab")
            {
                foreach (var w in Tokens(a.Path[i]))
                {
                    if (Words.TryGetValue(w, out var s))
                    {
                        return s;
                    }
                }
            }
            return null;   // helper draws a monogram
        }

        private static IEnumerable<String> Tokens(String s) =>
            s.Split(new[] { ' ', '-', '/', '&', '…', '.', ',', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
    }
}
