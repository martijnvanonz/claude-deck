namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text.Json;

    // One project from ~/.config/logi-desk/projects.json.
    public class ProjectEntry
    {
        public String Name { get; set; }    // Shown name. Optional: the folder name is the default.
        public String Path { get; set; }    // Project folder. "~" is permitted.
        public String Color { get; set; }   // "#rrggbb". Optional: a fixed colour from the name is the default.
        public String Icon { get; set; }    // PNG or SVG file. A relative path starts at the config folder. Optional.
        public String Letters { get; set; } // Two letters. Optional: made from the name.
    }

    // Reads the projects file. It reads the file again when the file changes.
    public static class ProjectConfig
    {
        private static readonly Object Gate = new Object();
        private static readonly Dictionary<String, BitmapImage> Icons = new Dictionary<String, BitmapImage>();
        private static readonly Dictionary<String, String> DataUris = new Dictionary<String, String>();
        private static List<ProjectEntry> _projects = new List<ProjectEntry>();
        private static DateTime _loadedStamp = DateTime.MinValue;
        private static DateTime _lastCheck = DateTime.MinValue;

        public static String ConfigDir =>
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "logi-desk");

        public static String ConfigFile => System.IO.Path.Combine(ConfigDir, "projects.json");

        // Increases each time the projects file is read again.
        public static Int32 Version { get; private set; }

        public static IReadOnlyList<ProjectEntry> Projects
        {
            get
            {
                Reload();
                lock (Gate)
                {
                    return _projects;
                }
            }
        }

        // Finds the project that contains this folder. The longest matching path wins.
        public static ProjectEntry Find(String sessionPath)
        {
            if (String.IsNullOrEmpty(sessionPath))
            {
                return null;
            }

            var path = sessionPath.TrimEnd('/');
            return Projects
                .Where(p => !String.IsNullOrEmpty(p.Path))
                .Select(p => (Project: p, Root: Expand(p.Path)))
                .Where(x => path == x.Root || path.StartsWith(x.Root + "/", StringComparison.Ordinal))
                .OrderByDescending(x => x.Root.Length)
                .Select(x => x.Project)
                .FirstOrDefault();
        }

        public static BitmapImage GetIcon(ProjectEntry project)
        {
            if (String.IsNullOrEmpty(project?.Icon))
            {
                return null;
            }

            var file = Expand(project.Icon);
            if (!System.IO.Path.IsPathRooted(file))
            {
                file = System.IO.Path.Combine(ConfigDir, file);
            }

            lock (Gate)
            {
                if (Icons.TryGetValue(file, out var cached))
                {
                    return cached;
                }

                BitmapImage image = null;
                try
                {
                    if (File.Exists(file))
                    {
                        image = file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                            ? BitmapImage.FromSvg(File.ReadAllText(file))
                            : BitmapImage.FromFile(file);
                    }
                    else
                    {
                        PluginLog.Warning($"Project icon not found: {file}");
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, $"Could not read the project icon {file}");
                }

                Icons[file] = image;
                return image;
            }
        }

        // The project image as a data URI, for use in an SVG picture. Null if there is no image.
        public static String GetIconDataUri(ProjectEntry project)
        {
            if (String.IsNullOrEmpty(project?.Icon))
            {
                return null;
            }

            var file = Expand(project.Icon);
            if (!System.IO.Path.IsPathRooted(file))
            {
                file = System.IO.Path.Combine(ConfigDir, file);
            }

            lock (Gate)
            {
                if (DataUris.TryGetValue(file, out var cached))
                {
                    return cached;
                }

                String uri = null;
                try
                {
                    if (File.Exists(file))
                    {
                        var ext = System.IO.Path.GetExtension(file).ToLowerInvariant();
                        var mime = ext == ".svg" ? "image/svg+xml" : ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png";
                        uri = $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}";
                    }
                    else
                    {
                        PluginLog.Warning($"Project icon not found: {file}");
                    }
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, $"Could not read the project icon {file}");
                }

                DataUris[file] = uri;
                return uri;
            }
        }

        // The project folders for the plus key: first the projects from the projects file (in file
        // order), then the folders where Claude Code ran most recently.
        public static List<String> PickerPaths()
        {
            var result = new List<String>();
            foreach (var project in Projects)
            {
                if (!String.IsNullOrEmpty(project.Path))
                {
                    var path = Expand(project.Path);
                    if (Directory.Exists(path) && !result.Contains(path))
                    {
                        result.Add(path);
                    }
                }
            }

            try
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var claudeFile = System.IO.Path.Combine(home, ".claude.json");
                if (File.Exists(claudeFile))
                {
                    var recent = new List<(DateTime Stamp, String Path)>();
                    using var doc = JsonDocument.Parse(File.ReadAllText(claudeFile));
                    if (doc.RootElement.TryGetProperty("projects", out var projects) && projects.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var entry in projects.EnumerateObject())
                        {
                            var path = entry.Name.TrimEnd('/');
                            if (path.Length == 0 || path == home || !Directory.Exists(path))
                            {
                                continue;
                            }

                            // Claude Code keeps the history of a folder in ~/.claude/projects/<name>,
                            // where each character that is not a letter or a digit is a "-".
                            var encoded = new String(path.Select(c => Char.IsLetterOrDigit(c) ? c : '-').ToArray());
                            var history = System.IO.Path.Combine(home, ".claude", "projects", encoded);
                            if (Directory.Exists(history))
                            {
                                recent.Add((Directory.GetLastWriteTimeUtc(history), path));
                            }
                        }
                    }

                    foreach (var item in recent.OrderByDescending(r => r.Stamp))
                    {
                        if (result.Count >= 28)
                        {
                            break;
                        }

                        if (!result.Contains(item.Path))
                        {
                            result.Add(item.Path);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                PluginLog.Error(ex, "Could not read the recent Claude Code projects");
            }

            return result;
        }

        public static String Expand(String path) =>
            path.StartsWith("~/", StringComparison.Ordinal)
                ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Substring(2)).TrimEnd('/')
                : path.TrimEnd('/');

        private static void Reload()
        {
            lock (Gate)
            {
                // Look at the file one time each 2 seconds at most.
                if ((DateTime.UtcNow - _lastCheck).TotalSeconds < 2)
                {
                    return;
                }

                _lastCheck = DateTime.UtcNow;
                try
                {
                    if (!File.Exists(ConfigFile))
                    {
                        _projects = new List<ProjectEntry>();
                        return;
                    }

                    var stamp = File.GetLastWriteTimeUtc(ConfigFile);
                    if (stamp == _loadedStamp)
                    {
                        return;
                    }

                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true,
                    };
                    _projects = JsonSerializer.Deserialize<List<ProjectEntry>>(File.ReadAllText(ConfigFile), options) ?? new List<ProjectEntry>();
                    _loadedStamp = stamp;
                    Version++;
                    Icons.Clear();
                    DataUris.Clear();
                    PluginLog.Info($"Loaded {_projects.Count} projects from {ConfigFile}");
                }
                catch (Exception ex)
                {
                    PluginLog.Error(ex, $"Could not read {ConfigFile}");
                }
            }
        }
    }
}
