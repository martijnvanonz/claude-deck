namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Text.Json;
    using System.Threading;
    using System.Threading.Tasks;

    // One Claude Code session, as iTerm reports it.
    public class SessionInfo
    {
        public String Id { get; set; }
        public String Name { get; set; }
        public String Path { get; set; }
        public String Status { get; set; }   // waiting, done, error, working, idle, background
        public String DotColor { get; set; } // #rrggbb from iTerm
        public String Detail { get; set; }
        public Boolean TurnOpen { get; set; } // True while Claude works on a turn.

        // The status for the key. iTerm says "background" when a background task runs.
        // That is "working" only while the turn is open. After the turn, the session is done.
        public String KeyStatus => this.Status == "background" ? (this.TurnOpen ? "working" : "done") : this.Status;
    }

    // Reads the Claude Code sessions from iTerm (through its "it2" command-line tool)
    // and keeps each session in a fixed slot (0..SlotCount-1).
    public static class SessionMonitor
    {
        public const Int32 SlotCount = 8;
        private const String It2 = "/Applications/iTerm.app/Contents/Resources/utilities/it2";
        private const Int32 PollMs = 1000;
        private const Int32 FrameMs = 100;

        private static readonly Object Gate = new Object();
        private static readonly SessionInfo[] Slots = new SessionInfo[SlotCount];
        private static CancellationTokenSource _cts;
        private static Int32 _configVersion;

        // The animation frame counter. It increases each FrameMs.
        public static Int32 Frame { get; private set; }

        // Raised each frame with the slots that must be drawn again.
        public static event Action<IReadOnlyList<Int32>> SlotsChanged;

        public static SessionInfo GetSlot(Int32 slot)
        {
            lock (Gate)
            {
                return slot >= 0 && slot < SlotCount ? Slots[slot] : null;
            }
        }

        public static void Start()
        {
            Stop();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            Task.Run(() => PollLoop(token));
            Task.Run(() => FrameLoop(token));
        }

        public static void Stop()
        {
            _cts?.Cancel();
            _cts = null;
        }

        public static void Focus(String sessionId)
        {
            Run(It2, "session", "focus", sessionId);
            Run("/usr/bin/open", "-a", "iTerm");
        }

        // Opens a new iTerm window, goes to the project folder, and starts Claude Code there.
        public static void StartSession(String path)
        {
            try
            {
                var created = Run(It2, "window", "new");
                var match = System.Text.RegularExpressions.Regex.Match(created ?? "", @"window:\s*(\S+)");
                if (!match.Success)
                {
                    PluginLog.Error($"Could not open a new iTerm window: {created}");
                    return;
                }

                var windowId = match.Groups[1].Value;
                String sessionId = null;
                for (var attempt = 0; attempt < 10 && sessionId == null; attempt++)
                {
                    var listJson = Run(It2, "session", "list", "--json");
                    if (!String.IsNullOrWhiteSpace(listJson))
                    {
                        using var doc = JsonDocument.Parse(listJson);
                        foreach (var item in doc.RootElement.EnumerateArray())
                        {
                            if (GetString(item, "window_id") == windowId)
                            {
                                sessionId = GetString(item, "id");
                            }
                        }
                    }

                    if (sessionId == null)
                    {
                        Thread.Sleep(200);
                    }
                }

                if (sessionId == null)
                {
                    PluginLog.Error($"Could not find the session of the new iTerm window {windowId}");
                    return;
                }

                var quoted = "'" + path.Replace("'", "'\\''") + "'";
                Run(It2, "session", "run", $"cd {quoted} && claude", "--session", sessionId);
                Focus(sessionId);
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Could not start a session in {path}");
            }
        }

        private static async Task FrameLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(FrameMs).ConfigureAwait(false);
                Frame++;
                var animated = new List<Int32>();
                lock (Gate)
                {
                    for (var i = 0; i < SlotCount; i++)
                    {
                        var status = Slots[i]?.KeyStatus;
                        if (status == "working" || status == "waiting")
                        {
                            animated.Add(i);
                        }
                    }
                }

                if (animated.Count > 0)
                {
                    SlotsChanged?.Invoke(animated);
                }
            }
        }

        private static async Task PollLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var changed = Refresh();

                    // Draw all keys again when the projects file changed.
                    var loaded = ProjectConfig.Projects.Count;
                    if (ProjectConfig.Version != _configVersion)
                    {
                        _configVersion = ProjectConfig.Version;
                        changed = Enumerable.Range(0, SlotCount).ToList();
                    }

                    if (changed.Count > 0)
                    {
                        SlotsChanged?.Invoke(changed);
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, "Session poll failed");
                }

                await Task.Delay(PollMs).ConfigureAwait(false);
            }
        }

        private static List<Int32> Refresh()
        {
            var found = new List<SessionInfo>();
            var listJson = Run(It2, "session", "list", "--json", "--format", "\\(session.path)");
            if (!String.IsNullOrWhiteSpace(listJson))
            {
                using var doc = JsonDocument.Parse(listJson);
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    var id = GetString(item, "id");
                    if (String.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    var statusJson = Run(It2, "session", "get-status", "-s", id);
                    if (String.IsNullOrWhiteSpace(statusJson) || !statusJson.TrimStart().StartsWith("{"))
                    {
                        continue;
                    }

                    using var statusDoc = JsonDocument.Parse(statusJson);
                    var status = GetString(statusDoc.RootElement, "status");
                    if (String.IsNullOrEmpty(status))
                    {
                        continue; // Not a Claude Code session.
                    }

                    found.Add(new SessionInfo
                    {
                        Id = id,
                        Name = GetString(item, "name"),
                        Path = GetString(item, "formatted"),
                        Status = status,
                        DotColor = GetString(statusDoc.RootElement, "dot_color"),
                        Detail = GetString(statusDoc.RootElement, "detail"),
                        TurnOpen = statusDoc.RootElement.TryGetProperty("turn_open", out var turn) && turn.ValueKind == JsonValueKind.True,
                    });
                }
            }

            var changed = new List<Int32>();
            lock (Gate)
            {
                // Update or remove the sessions that have a slot.
                for (var i = 0; i < SlotCount; i++)
                {
                    if (Slots[i] == null)
                    {
                        continue;
                    }

                    var now = found.FirstOrDefault(s => s.Id == Slots[i].Id);
                    if (now == null)
                    {
                        Slots[i] = null;
                        changed.Add(i);
                    }
                    else
                    {
                        if (now.KeyStatus != Slots[i].KeyStatus || now.Path != Slots[i].Path || now.Name != Slots[i].Name)
                        {
                            changed.Add(i);
                        }

                        Slots[i] = now;
                        found.Remove(now);
                    }
                }

                // Give each new session the first free slot.
                foreach (var session in found)
                {
                    var free = Array.IndexOf(Slots, null);
                    if (free < 0)
                    {
                        break;
                    }

                    Slots[free] = session;
                    changed.Add(free);
                }

                // Move the sessions up, so that a closed session leaves no empty key between the others.
                var packed = Slots.Where(x => x != null).ToArray();
                for (var i = 0; i < SlotCount; i++)
                {
                    var value = i < packed.Length ? packed[i] : null;
                    if (!ReferenceEquals(Slots[i], value))
                    {
                        Slots[i] = value;
                        if (!changed.Contains(i))
                        {
                            changed.Add(i);
                        }
                    }
                }
            }

            return changed;
        }

        private static String GetString(JsonElement element, String name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        private static String Run(String file, params String[] args)
        {
            try
            {
                var info = new ProcessStartInfo(file)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                foreach (var arg in args)
                {
                    info.ArgumentList.Add(arg);
                }

                using var process = Process.Start(info);
                var output = process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(3000))
                {
                    process.Kill();
                    return null;
                }

                return process.ExitCode == 0 ? output : null;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, $"Could not run {file}");
                return null;
            }
        }
    }
}
