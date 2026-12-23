# Smart Ring (prototype)

**An Actions Ring that fills itself for whatever you're working in, with no AI and no per-app setup.**

Switch to Slack and the ring shows *Switch to Channel, All Unreads, Threads, New Message…*. Switch to a Google Sheet and it shows *Paint format, Format as currency, Merge cells, Insert chart, Create a filter…*. Each slot has an icon in the app's own colour, and the command name appears on hover. Open an app or website it has never seen, and it builds a ring for it on the spot, in about 0.2 seconds.

It's built on the public [Logi Actions SDK](https://logitech.github.io/actions-sdk-docs/) and runs on the real Options+ Actions Ring.

> **Prototype.** macOS only, tested on one Mac with Chrome. See [docs/status.md](docs/status.md) for what works and what doesn't, and [docs/how-it-works.md](docs/how-it-works.md) for the pipeline and timings.

## What's in here

| Folder | What it is |
|---|---|
| `plugin/` | The **Smart Ring plugin** (C#, Logi Actions SDK). It exposes 8 "Smart slot" actions and picks what goes in them. |
| `helper/` | **ActionBroker**, a small background Mac app (Swift). It reads app menus and web pages through macOS Accessibility, runs commands, and draws the icons. The plugin talks to it on `127.0.0.1:8791`. |
| `harness/` | An optional **coverage harness** that measures how well web rings work across your open Chrome tabs. |
| `docs/` | How it works, and what works and what doesn't. |

## Install (about 5 minutes)

**You need:**
- macOS
- Logi Options+ with an MX device that has the Actions Ring
- Xcode Command Line Tools (`xcode-select --install`)

The script installs the .NET 10 SDK into your home folder if it's missing.

```bash
git clone https://github.com/mberardi-bit/Smart-Ring.git
```

```bash
cd Smart-Ring && ./install.sh
```

Then three one-time steps (the script prints them too):

1. **Allow Accessibility:** System Settings → Privacy & Security → **Accessibility** → turn on **ActionBroker**. If it isn't listed, click **+** and add `~/Applications/ActionBroker.app`. Then restart the helper:
   ```bash
   open -g ~/Applications/ActionBroker.app --args --background
   ```
2. **Allow Chrome control:** the first time you use the ring in Chrome, macOS asks whether ActionBroker may control Google Chrome. Click **OK**. This lets it see which web app is in the active tab.
3. **Assign the slots:** in Options+, open the **Actions Ring** customisation → **All Actions** → **Installed Plugins** → **Menu Actions (prototype)** → **Smart Ring**. Drag **Smart slot 1** to **Smart slot 8** onto the 8 ring positions. You only do this once: from then on the slots follow the app you're in.
   - If the plugin isn't listed: Options+ settings → **Restart Logi Plugin Service**.

**Optional:** to keep the helper running after a restart, add it under System Settings → General → **Login Items** → **+** → `~/Applications/ActionBroker.app`.

## Try it

- **Mac apps:** Slack, Finder, Notes, Claude, Chrome, VS Code, Preview and Mail. Any app with a real menu bar works.
- **Web apps in Chrome:** Google Sheets, Docs, Slides, Drive, Calendar, Gmail, Jira, and most SaaS tools with labelled toolbars.
- **New apps:** open an app or site the ring hasn't seen, wait about a second, then open the ring.

## Troubleshooting

| Symptom | Fix |
|---|---|
| Slot 1 shows an **amber triangle** | The helper isn't running: `open -g ~/Applications/ActionBroker.app --args --background` |
| Ring shows **Chrome's commands** on a web app | The page has too few labelled commands (see status). Or Chrome control wasn't allowed: System Settings → Privacy & Security → **Automation** → ActionBroker → Google Chrome. |
| Slot 1 shows a **crossed-out menu bar** | That app's menus have too few commands for a ring (e.g. Teams, Zoom, Figma). |
| Nothing changes after an update | Options+ settings → Restart Logi Plugin Service |

**Logs:**
- Plugin: `~/Library/Application Support/Logi/LogiPluginService/Logs/plugin_logs/MenuActions.log`
- Helper: `~/Library/Logs/ActionBroker.log`
- Every command run: `~/Library/Application Support/ActionBroker/executions.csv`

## Uninstall

```bash
pkill -x ActionBrokerRing; rm -rf ~/Applications/ActionBroker.app ~/Library/Application\ Support/Logi/LogiPluginService/Plugins/MenuActionsPlugin.link
```

Then restart the Logi Plugin Service from Options+ settings, and remove ActionBroker from Accessibility and Automation in System Settings.
