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
        public Int32 BackgroundTasks { get; set; } // The number of background tasks (subagents, shells, monitors) that run.
        public Int32 Subagents { get; set; } // The part of BackgroundTasks that are subagents (from the ClaudeDeck hook).

        // The background tasks that are not subagents: shells and monitors.
        public Int32 OtherTasks => Math.Max(this.BackgroundTasks - this.Subagents, 0);

        // The status for the key. iTerm says "background" when a background task runs.
        // While the turn is open, that is "working". After the turn, the key shows "background" only when subagents run:
        // Claude comes back when they finish, so the session is not finished yet.
        // Shells and monitors alone do not keep the session busy: the key shows "done" (with a second badge).
        // A finished turn whose last message is a question shows as "waiting": the session needs you.
        public String KeyStatus =>
            this.Status == "background" ? (this.TurnOpen ? "working" : this.Subagents > 0 ? "background" : "done")
            : this.Status == "done" && EndsWithQuestion(this.Detail) ? "waiting"
            : this.Status;

        // True when the text ends with a question mark. Markdown and closing marks after it are ignored.
        // iTerm cuts a long text with "…", so the end of a long message is not visible here.
        private static Boolean EndsWithQuestion(String text)
        {
            var trimmed = text?.TrimEnd(' ', '\n', '\r', '\t', '*', '_', '`', ')', '"', '\'', '\u201d', '\u2019');
            return !String.IsNullOrEmpty(trimmed) && trimmed[trimmed.Length - 1] == '?';
        }
    }

    // Reads the Claude Code sessions from iTerm (through its "it2" command-line tool)
    // and keeps each session in a fixed slot (0..SlotCount-1).
    public static class SessionMonitor
    {
        public const Int32 SlotCount = 8;
        private const String It2 = "/Applications/iTerm.app/Contents/Resources/utilities/it2";
        private const Int32 PollMs = 2000;

        // The ClaudeDeck hook (hooks/claude-deck-hook) keeps one file for each running subagent here, in a folder for each iTerm session.
        private static readonly String SubagentRoot = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "logi-desk", "subagents");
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

        // Shows a short glow in the given colour around the iTerm window that is in front.
        // A small helper program draws it, because a plugin cannot draw on the Mac screen.
        public static void Glow(String colorHex)
        {
            try
            {
                // The helper is stored inside the plugin. Write it to disk when it is not there or is old.
                var bytes = PluginResources.ReadBinaryFile("claudedeck-glow");
                var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "ClaudeDeck");
                var helper = System.IO.Path.Combine(dir, "claudedeck-glow");
                if (!System.IO.File.Exists(helper) || new System.IO.FileInfo(helper).Length != bytes.Length)
                {
                    System.IO.Directory.CreateDirectory(dir);
                    System.IO.File.WriteAllBytes(helper, bytes);
                    System.IO.File.SetUnixFileMode(helper, System.IO.UnixFileMode.UserRead | System.IO.UnixFileMode.UserWrite | System.IO.UnixFileMode.UserExecute);
                }

                var info = new ProcessStartInfo(helper) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                info.ArgumentList.Add(colorHex);
                Process.Start(info)?.Dispose(); // Do not wait. The helper stops by itself.
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Could not show the glow");
            }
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
                        if (status == "working" || status == "waiting" || status == "background")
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

            // One call gives the list, the path and the status of every session.
            // "session.status" is the same status that "get-status" reports. It is empty for a session that does not run Claude Code.
            var listJson = Run(It2, "session", "list", "--json", "--format", "\\(session.status)\t\\(session.path)");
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

                    var formatted = GetString(item, "formatted") ?? "";
                    var tab = formatted.IndexOf('\t');
                    var status = tab >= 0 ? formatted.Substring(0, tab) : formatted;
                    var path = tab >= 0 ? formatted.Substring(tab + 1) : "";
                    if (String.IsNullOrEmpty(status))
                    {
                        continue; // Not a Claude Code session.
                    }

                    var session = new SessionInfo
                    {
                        Id = id,
                        Name = GetString(item, "name"),
                        Path = path,
                        Status = status,
                    };

                    // "background" and "done" need more. For "background", the key depends on "turn_open" and on the number of tasks.
                    // For "done", the key depends on the last message ("detail"): a question needs you.
                    // The list does not have these values, so ask for them, for this session only.
                    if (status == "background" || status == "done")
                    {
                        var statusJson = Run(It2, "session", "get-status", "-s", id);
                        // When this call fails, a "done" session stays "done". A "background" session is skipped for this poll.
                        if (String.IsNullOrWhiteSpace(statusJson) || !statusJson.TrimStart().StartsWith("{"))
                        {
                            if (status == "done")
                            {
                                found.Add(session);
                            }

                            continue;
                        }

                        using var statusDoc = JsonDocument.Parse(statusJson);
                        var detailed = GetString(statusDoc.RootElement, "status");
                        if (String.IsNullOrEmpty(detailed))
                        {
                            if (status == "done")
                            {
                                found.Add(session);
                            }

                            continue;
                        }

                        session.Status = detailed;
                        session.DotColor = GetString(statusDoc.RootElement, "dot_color");
                        session.Detail = GetString(statusDoc.RootElement, "detail");
                        session.TurnOpen = statusDoc.RootElement.TryGetProperty("turn_open", out var turn) && turn.ValueKind == JsonValueKind.True;
                        session.BackgroundTasks = statusDoc.RootElement.TryGetProperty("background_tasks", out var tasks) && tasks.TryGetInt32(out var count) ? count : 0;
                        session.Subagents = Math.Min(CountSubagents(id, session.Status == "done"), session.BackgroundTasks);
                    }

                    found.Add(session);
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
                        if (now.KeyStatus != Slots[i].KeyStatus || now.BackgroundTasks != Slots[i].BackgroundTasks || now.Subagents != Slots[i].Subagents || now.Path != Slots[i].Path || now.Name != Slots[i].Name)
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

        // The number of subagents that run in an iTerm session, as the ClaudeDeck hook wrote them.
        // When the session is done, no subagent can run: old files (from a subagent that stopped without its hook) are removed.
        private static Int32 CountSubagents(String sessionId, Boolean done)
        {
            try
            {
                var dir = System.IO.Path.Combine(SubagentRoot, sessionId);
                if (!System.IO.Directory.Exists(dir))
                {
                    return 0;
                }

                if (done)
                {
                    System.IO.Directory.Delete(dir, true);
                    return 0;
                }

                return System.IO.Directory.GetFiles(dir).Length;
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Could not count the subagents");
                return 0;
            }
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
