namespace Loupedeck.MenuActionsPlugin
{
    using System;

    // Icons for slots that have no command: drawn as SVG inside the plugin, so they work even when the
    // ActionBroker helper is not running. Slot 1 carries a glyph explaining why; slots 2-8 show a quiet
    // dashed "empty" ring. The reason is spelled out in the hover tooltip.
    internal enum RingState
    {
        Ready,        // app supported, slot filled
        EmptySlot,    // app supported, but fewer than 8 commands
        Unsupported,  // too few menu commands (Teams, Zoom, Figma)
        Waiting,      // no app seen yet / reading menus
        HelperOff,    // ActionBroker helper not reachable
    }

    internal static class EmptyStateIcons
    {
        private const String Ring =
            "<circle cx='58' cy='58' r='44' fill='#FFFFFF' fill-opacity='0.05' stroke='#8E8E93' stroke-width='3.5' stroke-dasharray='7 6'/>";

        // Menu bar with a slash: "this app's menus don't give us enough to build a ring".
        private const String NoMenuGlyph =
            "<rect x='28' y='36' width='60' height='44' rx='8' fill='none' stroke='#E5E5EA' stroke-width='5.5'/>" +
            "<line x1='28' y1='51' x2='88' y2='51' stroke='#E5E5EA' stroke-width='5.5'/>" +
            "<line x1='26' y1='90' x2='90' y2='26' stroke='#3A3A3C' stroke-width='12' stroke-linecap='round'/>" +
            "<line x1='26' y1='90' x2='90' y2='26' stroke='#E5E5EA' stroke-width='5.5' stroke-linecap='round'/>";

        // Three dots: "waiting / reading menus".
        private const String WaitingGlyph =
            "<circle cx='38' cy='58' r='7' fill='#E5E5EA'/><circle cx='58' cy='58' r='7' fill='#E5E5EA'/>" +
            "<circle cx='78' cy='58' r='7' fill='#E5E5EA'/>";

        // Warning triangle: "the helper is off".
        private const String HelperOffGlyph =
            "<path d='M58 28 L90 84 H26 Z' fill='none' stroke='#FFB340' stroke-width='5.5' stroke-linejoin='round'/>" +
            "<line x1='58' y1='48' x2='58' y2='66' stroke='#FFB340' stroke-width='6' stroke-linecap='round'/>" +
            "<circle cx='58' cy='75' r='3.6' fill='#FFB340'/>";

        private const String Solid = "<circle cx='58' cy='58' r='46' fill='#3A3A3C'/>";

        public static String Svg(RingState state, Boolean firstSlot)
        {
            if (firstSlot && state != RingState.EmptySlot && state != RingState.Ready)
            {
                var g = state == RingState.Unsupported ? NoMenuGlyph : state == RingState.Waiting ? WaitingGlyph : HelperOffGlyph;
                return $"<svg xmlns='http://www.w3.org/2000/svg' width='116' height='116' viewBox='0 0 116 116'>{Solid}{g}</svg>";
            }
            return $"<svg xmlns='http://www.w3.org/2000/svg' width='116' height='116' viewBox='0 0 116 116'>{Ring}</svg>";
        }

        public static String Tooltip(RingState state, String appName) => state switch
        {
            RingState.Unsupported => $"No Smart Ring for {appName}: too few menu commands",
            RingState.Waiting => appName != null ? $"Reading {appName} menus…" : "Smart Ring: switch to an app",
            RingState.HelperOff => "Smart Ring paused: start ActionBroker",
            _ => "Empty slot",
        };
    }
}
