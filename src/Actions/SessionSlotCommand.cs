namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Collections.Generic;

    // Session keys that you put directly on a page in Options+ (no folder, no extra push).
    // "Claude session 1" to "Claude session 8" each show one session.
    public class SessionSlotCommand : PluginDynamicCommand
    {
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
            foreach (var slot in slots)
            {
                this.ActionImageChanged(SlotName(slot));
            }
        }

        protected override void RunCommand(String actionParameter)
        {
            var session = SessionMonitor.GetSlot(SlotIndex(actionParameter));
            if (session != null)
            {
                SessionMonitor.Focus(session.Id);
            }
        }

        // The key shows only the picture, with no text.
        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            try
            {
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
