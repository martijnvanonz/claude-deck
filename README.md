<img src="src/package/metadata/Icon256x256.png" width="96" align="right" alt="">

# ClaudeDeck

A plugin for the Logitech MX Creative Console keypad (Logi Options+) that puts your Claude Code sessions on the LCD keys.

- Each Claude Code session that runs in iTerm2 gets a key, with the colour and image (or two letters) of its project.
- A light on the edge of the key shows what the session does:

  | Light | Meaning |
  |---|---|
  | white light that runs around the key | Claude is working |
  | amber pulse with a "!" badge | the session needs you (a question or a permission) |
  | green with a check mark | the turn is finished |
  | red with a cross | an error |
  | dark key | idle |

- A push on a key brings that iTerm2 window or tab to the front, and a short glow in the project colour shows around the window. With several monitors, you see at once where to look.
- A **plus** key opens a list of your projects. A push on a project opens a new iTerm2 window in that folder and starts `claude`.
- Sessions that you start by hand show up too. When a session closes, the keys after it move up.

## Requirements

- macOS
- [iTerm2](https://iterm2.com), a recent version that includes the `it2` command-line tool and its Claude Code status tracking. The plugin reads the session status from iTerm2; it installs no hooks of its own.
- [Claude Code](https://claude.com/claude-code), with `claude` on the `PATH` of your shell
- Logi Options+ with the Logi Plugin Service (6.4 or later)
- A device with LCD keys. It is developed and tested on the MX Creative Keypad only.

## Install

1. Install [Logi Options+](https://www.logitech.com/software/logi-options-plus.html) and connect your device.
2. Download `ClaudeDeck.lplug4` from the [latest release](https://github.com/martijnvanonz/claude-deck/releases/latest).
3. Open the file (double-click). Logi Options+ installs the plugin.
4. In Logi Options+, select your device, and find **ClaudeDeck** in the list of actions.

## Build from source

1. Install Logi Options+ and connect your device.
2. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
3. Clone this repository and build:

   ```sh
   cd src
   dotnet build
   ```

   The build writes a `.link` file to `~/Library/Application Support/Logi/LogiPluginService/Plugins/` and asks the service to load the plugin. If that folder does not exist yet, create it first.
4. Open Logi Options+, select your device, and find **ClaudeDeck** in the list of actions.

If the keys stop updating after several rebuilds, restart the service: `pkill -x LogiPluginService` (it starts again by itself).

## Use

In Logi Options+, open the **ClaudeDeck** plugin, group **Session keys for a page**:

- Drag **Claude session 1** to **Claude session 8** onto the keys of a page. Session 1 is the oldest open session.
- Drag **New Claude session** onto one key. This is the plus key.

On the project list, **back** returns to your page and **...** shows the next projects.

## Projects file

The plugin works with no configuration: a project gets two letters and a colour that is calculated from its name, and the plus key lists the folders where you used Claude Code most recently.

To choose names, colours, images, and the order, create `~/.config/logi-desk/projects.json`:

```jsonc
[
  // Only "path" is necessary. The order here is the order on the plus screen.
  { "name": "My App", "path": "~/code/my-app", "color": "#3b4a9c", "icon": "~/code/my-app/public/icon.png" },
  { "name": "Infra",  "path": "~/code/infra",  "letters": "IN" }
]
```

| Field | Meaning |
|---|---|
| `path` | The project folder. A session in this folder or below it belongs to the project. |
| `name` | The name on the plus screen. |
| `color` | `#rrggbb`. |
| `icon` | A PNG, JPG, or SVG file. It fills the key. A relative path starts in `~/.config/logi-desk/`. |
| `letters` | Two letters, used when there is no icon. |

The plugin reads the file again when you save it. On the plus screen, the projects from this file come first; after them come recent Claude Code folders (from `~/.claude.json`), up to 28 projects in total.

## How it works

- Every two seconds the plugin runs `it2 session list` (which also gives the status of each session) and maps the result to the keys. Only a session with a background task needs one extra `it2 session get-status` call.
- The service asks for a key picture only when the key is on the page that the keypad shows. The plugin uses this: a key that is not visible is not animated, so the animations cost almost nothing while you are on a different page.
- The glow is drawn by a small Swift helper (`helper/glow.swift`). It is stored inside the plugin and written to `~/Library/Caches/ClaudeDeck` at first use. Build it with `helper/build.sh` (needs the Xcode command line tools); the built helper is in the repository, so a normal `dotnet build` does not need Swift.
- Each key picture is an SVG that the plugin builds and the service renders. Animated keys update 10 times per second.
- A plugin-level icon template (`package/metadata/DefaultIconTemplate.ict`) gives the picture the full key, with no text label.
- Everything stays on your Mac. The plugin sends nothing to a server.

## Known limits

- **macOS and iTerm2 only.**
- **Eight sessions at most.**
- A status change shows on the key after up to about three seconds.
- With tabs or split panes, the glow goes around the full window, not around the one session.
- **No subagents** on the keys, only the sessions themselves.
- You cannot approve a permission from a key; the key only takes you to the session.
- If you hold the back key for more than one second, the project list can open again.
- `supportedDevices` in `LoupedeckPackage.yaml` still has the default value of the Logitech plugin tool.

## Licence

MIT. See [LICENSE](LICENSE).

This is a personal project. It is not made or endorsed by Anthropic, Logitech, or iTerm2. "Claude" is a trademark of Anthropic.
