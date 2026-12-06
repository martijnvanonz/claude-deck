namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;

    // The plus key. A push opens a screen that the plugin controls fully: one key for each
    // project. A push on a project starts Claude Code in a new iTerm window and closes the screen.
    //
    // With 8 projects or fewer:   [p][p][p] [p][p][p] [p][p][back]
    // With more than 8 projects:  [p][p][p] [p][p][p] [p][more][back]
    public class ProjectPickerFolder : PluginDynamicFolder
    {
        private const Int32 More = 7;
        private const Int32 Back = 8;

        private readonly Object _gate = new Object();
        private List<String> _paths = new List<String>();
        private Int32 _page;
        private DateTime _closedAt = DateTime.MinValue;

        public ProjectPickerFolder()
        {
            this.DisplayName = "New Claude session";
            this.Description = "Shows your projects. A push on a project starts Claude Code in a new iTerm window.";
            this.GroupName = "Session keys for a page";
        }

        public override Boolean Activate()
        {
            // The release of the push that closed the list must not open the list again.
            if ((DateTime.UtcNow - this._closedAt).TotalMilliseconds < 1000)
            {
                return false;
            }

            lock (this._gate)
            {
                this._paths = ProjectConfig.PickerPaths();
                this._page = 0;
            }

            this.RedrawAll();
            return true;
        }

        public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType deviceType) =>
            PluginDynamicFolderNavigation.EncoderArea;

        public override IEnumerable<String> GetButtonPressActionNames(DeviceType deviceType)
        {
            var names = new List<String>();
            for (var i = 0; i < 9; i++)
            {
                names.Add(this.CreateCommandName($"k{i}"));
            }

            return names;
        }

        public override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) => String.Empty;

        public override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            try
            {
                var index = KeyIndex(actionParameter);
                using (var b = new BitmapBuilder(116, 116))
                {
                    if (index == Back)
                    {
                        KeyRenderer.DrawSymbol(b, "back");
                    }
                    else if (index == More && this.HasPages())
                    {
                        KeyRenderer.DrawSymbol(b, "more");
                    }
                    else
                    {
                        var path = this.PathForKey(index);
                        if (path == null)
                        {
                            KeyRenderer.Draw(b, null, 0);
                        }
                        else
                        {
                            KeyRenderer.DrawProject(b, path);
                        }
                    }

                    return b.ToImage();
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Could not draw the project key {actionParameter}");
                return null;
            }
        }

        public override void RunCommand(String actionParameter)
        {
            var index = KeyIndex(actionParameter);
            if (index == Back)
            {
                this.CloseSoon();
                return;
            }

            if (index == More && this.HasPages())
            {
                lock (this._gate)
                {
                    this._page = (this._page + 1) % this.PageCount();
                }

                this.RedrawAll();
                return;
            }

            var path = this.PathForKey(index);
            if (path == null)
            {
                return;
            }

            PluginLog.Info($"Start a Claude Code session in {path}");
            Task.Run(() => SessionMonitor.StartSession(path));
            this.CloseSoon();
        }

        // The plus key itself.
        public override String GetButtonDisplayName(PluginImageSize imageSize) => String.Empty;

        public override BitmapImage GetButtonImage(PluginImageSize imageSize)
        {
            using (var b = new BitmapBuilder(116, 116))
            {
                KeyRenderer.DrawSymbol(b, "plus");
                return b.ToImage();
            }
        }

        // Closes the list a short moment after the push, and blocks a new opening for one second.
        private void CloseSoon()
        {
            this._closedAt = DateTime.UtcNow.AddMilliseconds(150);
            Task.Run(async () =>
            {
                await Task.Delay(150).ConfigureAwait(false);
                this.Close();
            });
        }

        private Boolean HasPages()
        {
            lock (this._gate)
            {
                return this._paths.Count > 8;
            }
        }

        private Int32 PageCount()
        {
            lock (this._gate)
            {
                return Math.Max(1, (Int32)Math.Ceiling(this._paths.Count / 7.0));
            }
        }

        private String PathForKey(Int32 index)
        {
            lock (this._gate)
            {
                var perPage = this._paths.Count > 8 ? 7 : 8;
                if (index < 0 || index >= perPage)
                {
                    return null;
                }

                var i = (this._page * perPage) + index;
                return i < this._paths.Count ? this._paths[i] : null;
            }
        }

        private void RedrawAll()
        {
            for (var i = 0; i < 9; i++)
            {
                // The raw key name is necessary here, not the full command name.
                this.CommandImageChanged($"k{i}");
            }
        }

        // "ProjectPickerFolder/k3" gives 3.
        private static Int32 KeyIndex(String actionParameter)
        {
            if (actionParameter == null || actionParameter.Length < 2)
            {
                return -1;
            }

            var key = actionParameter.Substring(actionParameter.Length - 2);
            return key[0] == 'k' && Char.IsDigit(key[1]) ? key[1] - '0' : -1;
        }
    }
}
