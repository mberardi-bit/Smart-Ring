# Status: what works and what doesn't (December 2026)

## Works

**Mac apps (menu bar):**
- Read on first focus and ranked into 8 slots with icons.
  - Rings checked by hand: Slack, Chrome, Finder, Claude, Notes, TextEdit.
  - Menu bars read in the first coverage test: Photoshop, Illustrator, VS Code, Acrobat, Safari, ChatGPT and 6 others.
- New apps are picked up automatically, with no plugin update.
- Background re-reads catch menus that finish loading late or change with the app's state. Slots stay stable when they do.

**Web apps in Chrome (page controls):**
- Each site, and each page type within a site, gets its own ring.
  - Coverage run over 13 open sites: rings for Gmail, Jira, Google Calendar, Slides, Drive and a BI dashboard (Tableau).
  - Checked by hand: Google Sheets, Docs and Slides.
- Pages that offer too few commands fall back to Chrome's own ring, which is the right result for marketing and landing pages.
- 89% of web ring slots got a real icon in the coverage run (42 of 47).

**Real Actions Ring:**
- Icons render inside the bubbles, the command name shows on hover, and pressing a slot runs the command.
- Empty states render: a crossed-out menu bar (app not supported), dots (waiting), an amber triangle (helper off), and dashed circles (empty slot).

**Privacy:**
- In the 13-site coverage run, no person, chat or document names reached the ring, including on people-heavy pages (Jira, Gmail).
- Everything stays on the Mac.

## Doesn't work (yet)

| Gap | Why | Possible fix |
|---|---|---|
| **Teams, Zoom, Figma (desktop)** | Their menu bars are almost empty. Teams' window is a WebView2 page that can't be read from outside. | Fall back to the existing Options+ presets for these apps, or test whether WebView2 opens up when VoiceOver is running |
| **Link-based web apps** (e.g. Expensify) | Their actions are links, which are excluded on purpose, because links are usually content | Include links from navigation bars only, checked against privacy |
| **Canvas apps** (Figma or Miro in the browser, the inside of charts) | Drawn as images, so there are no labelled controls | None without the app's own API |
| **Responsive toolbars** | When the window is narrow, sites hide buttons behind "More", so the ring sees fewer | Read the "More" menu too |
| **Spotify** | Exposes no menu bar | n/a |
| **Safari, Edge, Brave, Arc** | Coded but not tested | Test |
| **Windows** | macOS only. Windows would need UI Automation in place of Accessibility, and its own icon set, since SF Symbols are licensed for Apple platforms only | Port |
| **Word lists** | The verb and icon keyword lists are hand-made, so unknown words mean a dropped command or a letter icon | Bigger lists, measured with `harness/` |

## Known quirks
- **Chrome switches page accessibility off after a while.** The helper wakes it, and the first read of a page can then take about 3 s.
- **Permissions are tied to how the helper is signed.** If macOS stops letting ActionBroker see Chrome tabs after a rebuild, reset it and restart the helper:
  ```bash
  tccutil reset AppleEvents com.logitech.prototype.action-broker
  ```
  ```bash
  pkill -x ActionBrokerRing; open -g ~/Applications/ActionBroker.app --args --background
  ```
- **The SDK template's YamlDotNet package** (16.3.0) has a published high-severity advisory (NU1903). It comes from the SDK template, not this code.
