namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Collections.Generic;

    // Session keys that you put directly on a page in Options+ (no folder, no extra push).
    // "Claude session 1" to "Claude session 8" each show one session.
    public class SessionSlotCommand : PluginDynamicCommand
    {
        private readonly Int64[] _lastAskedTicks = new Int64[SessionMonitor.SlotCount];
        private readonly Int64[] _lastToldTicks = new Int64[SessionMonitor.SlotCount];

        public SessionSlotCommand()
            : base()
        {
            for (var i = 0; i < SessionMonitor.SlotCount; i++)
            {
                this.AddParameter(SlotName(i), $"Claude session {i + 1}", "Session keys for a page");
            }
        }

        protected override Boolean OnLoad()
        {
            SessionMonitor.SlotsChanged += this.OnSlotsChanged;
            return true;
        }

        protected override Boolean OnUnload()
        {
            SessionMonitor.SlotsChanged -= this.OnSlotsChanged;
            return true;
        }

        private void OnSlotsChanged(IReadOnlyList<Int32> slots)
        {
            // The service asks for a picture only when the key is on the page that the keypad shows.
            // A key that nobody asked for in the last 1.5 seconds is not visible: report it only one time
            // each second (to see when it is visible again), so that its animation costs almost nothing.
            var now = DateTime.UtcNow.Ticks;
            foreach (var slot in slots)
            {
                if (slot < 0 || slot >= SessionMonitor.SlotCount)
                {
                    continue;
                }

                var visible = now - System.Threading.Interlocked.Read(ref this._lastAskedTicks[slot]) < TimeSpan.TicksPerSecond * 3 / 2;
                if (!visible && now - this._lastToldTicks[slot] < TimeSpan.TicksPerSecond)
                {
                    continue;
                }

                this._lastToldTicks[slot] = now;
                this.ActionImageChanged(SlotName(slot));
            }
        }

        protected override void RunCommand(String actionParameter)
        {
            var session = SessionMonitor.GetSlot(SlotIndex(actionParameter));
            if (session != null)
            {
                SessionMonitor.Focus(session.Id);
                SessionMonitor.Glow(KeyRenderer.ProjectHex(session));
            }
        }

        // The key shows only the picture, with no text.
        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            try
            {
                var asked = SlotIndex(actionParameter);
                if (asked >= 0 && asked < SessionMonitor.SlotCount)
                {
                    System.Threading.Interlocked.Exchange(ref this._lastAskedTicks[asked], DateTime.UtcNow.Ticks);
                }

                using (var b = new BitmapBuilder(imageSize))
                {
                    KeyRenderer.Draw(b, SessionMonitor.GetSlot(SlotIndex(actionParameter)), SessionMonitor.Frame);

                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Could not draw the key {actionParameter}");
                return null;
            }
        }

        private static String SlotName(Int32 index) => $"key{index}";

        private static Int32 SlotIndex(String actionParameter) =>
            actionParameter != null && actionParameter.StartsWith("key") && Int32.TryParse(actionParameter.Substring(3), out var i) ? i : -1;
    }
}
