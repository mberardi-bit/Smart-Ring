namespace Loupedeck.MenuActionsPlugin
{
    using System;

    // 8 "Smart Ring" slots. Assign them once to the Actions Ring's 8 positions; each slot then shows and
    // runs the frontmost app's Nth ring command, picked by the no-AI rule in MenuCatalog.
    public class SmartRingCommand : PluginDynamicCommand
    {
        public SmartRingCommand()
            : base()
        {
            this.DisplayName = "Smart Ring slot";
            this.Description = "Follows the frontmost app: shows and runs its Nth most useful menu command";
            this.GroupName = "Smart Ring";
            for (var i = 1; i <= 8; i++)
            {
                this.AddParameter($"slot{i}", $"Smart slot {i}", "Smart Ring (follows the app)");
            }
        }

        protected override Boolean OnLoad()
        {
            if (MenuActionsPlugin.Instance != null)
            {
                MenuActionsPlugin.Instance.SmartRing = this;
            }
            return true;
        }

        internal void Refresh() => this.ActionImageChanged();

        private static Int32 SlotIndex(String actionParameter) =>
            actionParameter != null && actionParameter.StartsWith("slot") && Int32.TryParse(actionParameter.Substring(4), out var n) ? n - 1 : -1;

        // What this slot should show right now, and the command behind it if any.
        private static (RingState State, MenuAction Action, String AppName) Resolve(String actionParameter)
        {
            var p = MenuActionsPlugin.Instance;
            if (p == null || p.HelperDown)
            {
                return (RingState.HelperOff, null, null);
            }
            var cat = p.CurrentCatalog();
            if (cat == null)
            {
                return (RingState.Waiting, null, null);
            }
            if (!cat.RingSupported)
            {
                return (RingState.Unsupported, null, cat.Name);
            }
            var n = SlotIndex(actionParameter);
            var a = n >= 0 && n < cat.Ring.Count ? p.FindAction(cat.Ring[n]) : null;
            return a != null ? (RingState.Ready, a, cat.Name) : (RingState.EmptySlot, null, cat.Name);
        }

        private static MenuAction SlotAction(String actionParameter) => Resolve(actionParameter).Action;

        // The display name becomes the ring's hover tooltip.
        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            var (state, a, app) = Resolve(actionParameter);
            return a != null ? a.Title : EmptyStateIcons.Tooltip(state, app);
        }

        // Icon in the bubble: the command's icon in the app colour, or an empty-state icon.
        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var (state, a, _) = Resolve(actionParameter);
            if (a != null)
            {
                var img = MenuActionsPlugin.Instance.IconFor(a, imageSize);
                if (img != null)
                {
                    return img;
                }
            }
            var svg = EmptyStateIcons.Svg(a != null ? RingState.EmptySlot : state, firstSlot: SlotIndex(actionParameter) == 0);
            if (BitmapImage.TryCreateFromSvg(svg, out var empty))
            {
                return empty;
            }
            PluginLog.Warning($"empty-state SVG failed to parse ({state}, {actionParameter})");
            return null;
        }

        protected override void RunCommand(String actionParameter)
        {
            var a = SlotAction(actionParameter);
            if (a != null)
            {
                MenuActionsPlugin.Instance.Run(a, $"smart {actionParameter}");
            }
        }
    }
}
