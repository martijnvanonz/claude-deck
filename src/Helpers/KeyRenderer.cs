namespace Loupedeck.ClaudeDeckPlugin
{
    using System;
    using System.Globalization;
    using System.Text;

    // Draws the pictures for the keys.
    // Each picture is made as SVG, so that it has smooth edges, gradients and a bold font.
    public static class KeyRenderer
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly BitmapColor Black = new BitmapColor(12, 13, 16);
        private static readonly BitmapColor White = new BitmapColor(255, 255, 255);

        private const String SvgStart = "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='{0}' height='{1}' viewBox='0 0 116 116'>";

        // Draws one session key. The project fills the full key (its colour, and letters or an image).
        // A black track runs along the edge of the key. The status is a light in that track,
        // so a status colour never touches the project colour.
        public static void Draw(BitmapBuilder b, SessionInfo session, Int32 frame)
        {
            var svg = new StringBuilder();
            svg.Append(String.Format(Inv, SvgStart, b.Width, b.Height));
            svg.Append("<rect width='116' height='116' fill='#08080a'/>");

            if (session == null)
            {
                svg.Append("<rect x='9' y='9' width='98' height='98' rx='14' fill='#131419'/>");
                svg.Append("<rect x='9' y='9' width='98' height='98' rx='14' fill='none' stroke='#2a2c35' stroke-width='2'/></svg>");
                DrawSvg(b, svg.ToString());
                return;
            }

            var project = ProjectConfig.Find(session.Path);
            var name = !String.IsNullOrEmpty(project?.Name) ? project.Name : ProjectName(session);
            var color = ParseColor(project?.Color, ProjectColor(name));
            var letters = !String.IsNullOrEmpty(project?.Letters) ? project.Letters : Monogram(name);
            var icon = ProjectConfig.GetIconDataUri(project);
            var status = session.KeyStatus;
            var idle = status != "working" && status != "waiting" && status != "done" && status != "error" && status != "background";
            var pulse = (Math.Sin(frame * 0.6) + 1) / 2; // 0..1

            svg.Append(String.Format(Inv, "<defs><linearGradient id='tile' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='{0}'/><stop offset='1' stop-color='{1}'/></linearGradient></defs>",
                Hex(idle ? Blend(color, Black, 0.6) : Blend(color, White, 0.2)), Hex(idle ? Blend(color, Black, 0.72) : Blend(color, Black, 0.22))));

            // The project: it fills the key inside the track.
            svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='url(#tile)'/>");
            if (icon != null)
            {
                // The image fills the full tile. The black track covers its corners.
                svg.Append(String.Format(Inv, "<image x='7' y='7' width='102' height='102' preserveAspectRatio='xMidYMid slice' xlink:href='{0}' href='{0}'/>", icon));
                if (idle)
                {
                    // An idle key is darker.
                    svg.Append("<rect x='7' y='7' width='102' height='102' fill='#08080a' fill-opacity='0.5'/>");
                }
            }
            else
            {
                svg.Append(String.Format(Inv, "<text x='58' y='75' text-anchor='middle' font-family='Helvetica Neue' font-weight='bold' font-size='48' fill='{1}'>{0}</text>", Escape(letters), idle ? "#8b8d99" : "#ffffff"));
            }

            if (status == "waiting")
            {
                svg.Append(String.Format(Inv, "<rect x='7' y='7' width='102' height='102' rx='15' fill='#ffb020' fill-opacity='{0:0.##}'/>", pulse * 0.3));
            }

            // The track along the edge. Its length is 400.
            const String Track = "x='4.5' y='4.5' width='107' height='107' rx='17.5' fill='none'";
            svg.Append(String.Format(Inv, "<rect {0} stroke='#08080a' stroke-width='9'/>", Track));

            if (idle)
            {
                // This faint ring is necessary. Without an element after the black track, the service
                // draws the track and the background white when the key has an image.
                svg.Append(String.Format(Inv, "<rect {0} stroke='#1c1d24' stroke-width='3'/>", Track));
            }

            switch (status)
            {
                case "working":
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#ffffff' stroke-opacity='0.16' stroke-width='5'/>", Track));
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#ffffff' stroke-width='5' stroke-linecap='round' stroke-dasharray='95 305' stroke-dashoffset='{1:0.#}'/>", Track, -((frame * 18) % 400)));
                    break;
                case "waiting":
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#ffb020' stroke-width='6' stroke-opacity='{1:0.##}'/>", Track, 0.4 + (pulse * 0.6)));
                    break;
                case "background":
                    // The turn is finished, but subagents or other background tasks still run: a slow purple light.
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#af5fff' stroke-opacity='0.22' stroke-width='5'/>", Track));
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#af5fff' stroke-width='5' stroke-linecap='round' stroke-dasharray='70 130' stroke-dashoffset='{1:0.#}'/>", Track, -((frame * 5) % 400)));
                    break;
                case "done":
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#3ddc68' stroke-width='5'/>", Track));
                    break;
                case "error":
                    svg.Append(String.Format(Inv, "<rect {0} stroke='#ff5347' stroke-width='5'/>", Track));
                    break;
            }

            // The badge at the top right corner.
            switch (status)
            {
                case "waiting":
                    svg.Append("<circle cx='91' cy='25' r='17' fill='#08080a'/><circle cx='91' cy='25' r='13.5' fill='#ffb020'/>");
                    svg.Append("<rect x='88.8' y='16.5' width='4.4' height='10.5' rx='2.2' fill='#1a1200'/><circle cx='91' cy='31.6' r='2.4' fill='#1a1200'/>");
                    break;
                case "background":
                    // The number of background tasks that run.
                    // The number of subagents that run.
                    svg.Append(CountBadge(91, session.Subagents, "#af5fff", "#1b0630"));
                    break;
                case "done":
                    svg.Append("<circle cx='91' cy='25' r='17' fill='#08080a'/><circle cx='91' cy='25' r='13.5' fill='#3ddc68'/>");
                    svg.Append("<path d='M84.8 25.5 l4.4 4.4 l7.8 -9' fill='none' stroke='#06260f' stroke-width='3.4' stroke-linecap='round' stroke-linejoin='round'/>");
                    break;
                case "error":
                    svg.Append("<circle cx='91' cy='25' r='17' fill='#08080a'/><circle cx='91' cy='25' r='13.5' fill='#ff5347'/>");
                    svg.Append("<path d='M86 20 l10 10 M96 20 l-10 10' fill='none' stroke='#2b0906' stroke-width='3.4' stroke-linecap='round'/>");
                    break;
            }

            // The second badge, at the top left corner: the shells and monitors that run in the background.
            if ((status == "background" || status == "done") && session.OtherTasks > 0)
            {
                svg.Append(CountBadge(25, session.OtherTasks, "#3ec6e0", "#04232a"));
            }

            svg.Append("</svg>");
            DrawSvg(b, svg.ToString());
        }

        // A round badge with a number (1 to 9, or "9+") at the top of the key.
        private static String CountBadge(Double cx, Int32 count, String fill, String textColor)
        {
            var text = count > 9 ? "9+" : Math.Max(count, 1).ToString(Inv);
            return String.Format(Inv, "<circle cx='{0}' cy='25' r='17' fill='#08080a'/><circle cx='{0}' cy='25' r='13.5' fill='{1}'/>", cx, fill)
                + String.Format(Inv, "<text x='{0}' y='{1}' text-anchor='middle' font-family='Helvetica Neue' font-weight='bold' font-size='{2}' fill='{3}'>{4}</text>",
                    cx, text.Length > 1 ? "29.5" : "31", text.Length > 1 ? "12" : "17", textColor, text);
        }

        // The colour of the project of a session, as "#rrggbb".
        public static String ProjectHex(SessionInfo session)
        {
            var project = ProjectConfig.Find(session.Path);
            var name = !String.IsNullOrEmpty(project?.Name) ? project.Name : ProjectName(session);
            return Hex(ParseColor(project?.Color, ProjectColor(name)));
        }

        // Draws a project key for the project list: the project colour, its image or letters, and its name.
        public static void DrawProject(BitmapBuilder b, String path)
        {
            var project = ProjectConfig.Find(path);
            var info = new SessionInfo { Path = path };
            var name = !String.IsNullOrEmpty(project?.Name) ? project.Name : ProjectName(info);
            var color = ParseColor(project?.Color, ProjectColor(name));
            var letters = !String.IsNullOrEmpty(project?.Letters) ? project.Letters : Monogram(name);
            var icon = ProjectConfig.GetIconDataUri(project);
            var label = name.Length > 13 ? name.Substring(0, 12) + "…" : name;

            var svg = new StringBuilder();
            svg.Append(String.Format(Inv, SvgStart, b.Width, b.Height));
            svg.Append("<rect width='116' height='116' fill='#08080a'/>");
            svg.Append(String.Format(Inv, "<defs><linearGradient id='tile' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='{0}'/><stop offset='1' stop-color='{1}'/></linearGradient></defs>",
                Hex(Blend(color, White, 0.2)), Hex(Blend(color, Black, 0.22))));
            svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='url(#tile)'/>");
            svg.Append(String.Format(Inv, "<rect x='7' y='82' width='102' height='27' fill='{0}'/>", Hex(Blend(color, Black, 0.55))));
            if (icon != null)
            {
                svg.Append(String.Format(Inv, "<image x='31' y='16' width='54' height='54' xlink:href='{0}' href='{0}'/>", icon));
            }
            else
            {
                svg.Append(String.Format(Inv, "<text x='58' y='62' text-anchor='middle' font-family='Helvetica Neue' font-weight='bold' font-size='42' fill='#ffffff'>{0}</text>", Escape(letters)));
            }

            svg.Append(String.Format(Inv, "<text x='58' y='100' text-anchor='middle' font-family='Helvetica Neue' font-weight='bold' font-size='13' fill='#ffffff'>{0}</text>", Escape(label)));
            svg.Append("<rect x='4.5' y='4.5' width='107' height='107' rx='17.5' fill='none' stroke='#08080a' stroke-width='9'/>");
            svg.Append("</svg>");
            DrawSvg(b, svg.ToString());
        }

        // Draws a key that is not a session: the plus key, the back key, and the key that opens the folder.
        public static void DrawSymbol(BitmapBuilder b, String symbol)
        {
            var svg = new StringBuilder();
            svg.Append(String.Format(Inv, SvgStart, b.Width, b.Height));
            svg.Append("<rect width='116' height='116' fill='#08080a'/>");
            switch (symbol)
            {
                case "plus":
                    svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='#17181e'/>");
                    svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='none' stroke='#3a3d49' stroke-width='2.5' stroke-dasharray='7 7' stroke-linecap='round'/>");
                    svg.Append("<path d='M58 38 v40 M38 58 h40' fill='none' stroke='#e9eaee' stroke-width='7' stroke-linecap='round'/>");
                    break;
                case "back":
                    svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='#17181e'/>");
                    svg.Append("<path d='M66 36 l-22 22 l22 22' fill='none' stroke='#9a9daa' stroke-width='7' stroke-linecap='round' stroke-linejoin='round'/>");
                    break;
                case "more":
                    svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='#17181e'/>");
                    svg.Append("<circle cx='36' cy='58' r='6.5' fill='#e9eaee'/><circle cx='58' cy='58' r='6.5' fill='#e9eaee'/><circle cx='80' cy='58' r='6.5' fill='#e9eaee'/>");
                    break;
                default:
                    // The key that opens the folder: a small picture of the keypad on a clay tile.
                    svg.Append("<defs><linearGradient id='t' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='#e58a68'/><stop offset='1' stop-color='#b95d3f'/></linearGradient></defs>");
                    svg.Append("<rect x='7' y='7' width='102' height='102' rx='15' fill='url(#t)'/>");
                    for (var r = 0; r < 3; r++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            svg.Append(String.Format(Inv, "<rect x='{0}' y='{1}' width='19' height='19' rx='5' fill='#ffffff' fill-opacity='{2}'/>", 24 + (c * 24.5), 24 + (r * 24.5), (r + c) % 2 == 0 ? "1" : "0.55"));
                        }
                    }

                    break;
            }

            svg.Append("</svg>");
            DrawSvg(b, svg.ToString());
        }

        private static void DrawSvg(BitmapBuilder b, String svg)
        {
            b.Clear(new BitmapColor(8, 8, 10));
            b.DrawImage(BitmapImage.FromSvg(svg), 0, 0, b.Width, b.Height, BitmapRotation.None);
        }

        private static String Hex(BitmapColor c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

        private static String Escape(String text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static BitmapColor ParseColor(String hex, BitmapColor fallback)
        {
            if (!String.IsNullOrEmpty(hex) && hex.Length == 7 && hex[0] == '#'
                && UInt32.TryParse(hex.Substring(1), NumberStyles.HexNumber, null, out var rgb))
            {
                return new BitmapColor((Int32)((rgb >> 16) & 0xFF), (Int32)((rgb >> 8) & 0xFF), (Int32)(rgb & 0xFF));
            }

            return fallback;
        }

        private static String ProjectName(SessionInfo session)
        {
            var path = session.Path?.TrimEnd('/');
            var name = String.IsNullOrEmpty(path) ? session.Name : System.IO.Path.GetFileName(path);
            return String.IsNullOrEmpty(name) ? "claude" : name;
        }

        // Two letters for a project: "my-app" gives MA, "website" gives WE.
        private static String Monogram(String name)
        {
            var parts = name.Split(new[] { '-', '_', ' ', '.' }, StringSplitOptions.RemoveEmptyEntries);
            var letters = parts.Length >= 2
                ? $"{parts[0][0]}{parts[1][0]}"
                : (name.Length >= 2 ? name.Substring(0, 2) : name);
            return letters.ToUpperInvariant();
        }

        // A fixed colour for a project name: the same name always gives the same colour.
        private static BitmapColor ProjectColor(String name)
        {
            var hash = 2166136261u;
            foreach (var c in name.ToLowerInvariant())
            {
                hash = (hash ^ c) * 16777619u;
            }

            return FromHsl(hash % 360, 0.55, 0.40);
        }

        private static BitmapColor FromHsl(Double hue, Double saturation, Double lightness)
        {
            var c = (1 - Math.Abs((2 * lightness) - 1)) * saturation;
            var x = c * (1 - Math.Abs(((hue / 60) % 2) - 1));
            var m = lightness - (c / 2);
            var (r, g, bl) = hue < 60 ? (c, x, 0d) : hue < 120 ? (x, c, 0d) : hue < 180 ? (0d, c, x)
                : hue < 240 ? (0d, x, c) : hue < 300 ? (x, 0d, c) : (c, 0d, x);
            return new BitmapColor((Int32)((r + m) * 255), (Int32)((g + m) * 255), (Int32)((bl + m) * 255));
        }

        private static BitmapColor Blend(BitmapColor a, BitmapColor b, Double amountOfB) => new BitmapColor(
            (Int32)(a.R + ((b.R - a.R) * amountOfB)),
            (Int32)(a.G + ((b.G - a.G) * amountOfB)),
            (Int32)(a.B + ((b.B - a.B) * amountOfB)));
    }
}
