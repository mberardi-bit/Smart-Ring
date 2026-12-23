# How Smart Ring works

## In one paragraph (for the video)

Every Mac app already describes what it can do in its menu bar, and most web apps describe their buttons for screen readers. Smart Ring reads that description the moment you switch to an app or a web page. It throws away anything personal, ranks the commands with a few simple rules, and puts the best 8 on your Actions Ring, each with an icon in the app's own colour. The whole thing takes about 0.2 seconds for a new app and is instant after that. There's no AI and nothing leaves your Mac, and Logitech never has to build an integration for that app.

## The pipeline

```mermaid
flowchart LR
    A["You switch app<br/>or Chrome tab"] --> B["Detect<br/>which app / web app"]
    B --> C["Read<br/>menu bar or page controls"]
    C --> D["Filter<br/>drop personal data and basics"]
    D --> E["Rank<br/>pick the best 8"]
    E --> F["Icons<br/>symbol + app colour"]
    F --> G["Actions Ring<br/>8 Smart slots"]
    G -- "you press a slot" --> H["Run<br/>press the real menu item or button"]
```

**Two pieces do the work:**
- **The plugin** (C#, Logi Actions SDK, running inside the Logi Plugin Service) holds the product logic: filter, rank, icons, ring.
- **The ActionBroker helper** (a small background Mac app) is the hands and eyes. It reads menus and pages through macOS Accessibility and presses items. In a product, this part would live inside the Options+ agent, which already has Accessibility access.

## Step by step

### 1. Detect what you're working in
- **Mac app:** the frontmost app (its bundle id and version), checked every 0.75 s.
- **Web app:** if the frontmost app is a browser, the helper asks Chrome for the active tab's address and title. The address only picks the site: `mail.google.com`, or `docs.google.com/spreadsheets`. It's never stored or sent. The title gives the name: "Q4 plan - Google Sheets" becomes "Google Sheets".

### 2. Read what it can do
- **Mac apps: the menu bar.** Every command name, where it sits (*File › Export › PDF*), its keyboard shortcut, and whether it's currently available.
- **Web apps: the page's own controls.** Buttons, toggles and dropdowns with their labels, read from inside the page only, never the browser's own tabs or toolbar. Shortcuts written in labels are picked up too ("Bold (⌘B)").
- **Page types:** a site can have several kinds of pages (a chat tool vs a budgets tool). Each kind gets its own ring. They're told apart by **what the page offers**, not by its address: two pages that share at least half their commands are the same page type.

### 3. Filter
- **Personal data out:**
  - History, bookmarks, open windows, recent files, accounts, email addresses, file names, and titles that quote your current selection.
  - On web pages, anything that doesn't look like a command. A label must start with a verb (Insert, Send, Create…), have a shortcut, or sit in a toolbar. This keeps people, chats and document names out.
- **Basics out:** Copy, Paste, Undo, Quit, Zoom. Options+ already has these.
- **Destructive commands stay off the ring:** Delete, Erase, Clear, Reset, Sign out.

### 4. Rank (no AI)
The ranking uses signals the app's own designers already gave us:
- **Mac apps:**
  - +2 if the command lives in an app-specific menu (Go, Tab, Conversation, Layer…) rather than File/Edit/View.
  - +1 if it has a keyboard shortcut, because designers give shortcuts to commands people use often.
- **Web apps:**
  - +2 for toolbar commands.
  - +1 on a toolbar if it has *no* shortcut, since ⌘B-style commands are already one keystroke away.
  - +1 for a verb-led label.
  - +1 for a direct button over a dropdown.
- **Variety:** at most 2 to 3 commands from the same menu or with the same first word.
- **Muscle memory:** once a ring exists, commands keep their slot. Only a slot whose command disappeared gets refilled.
- **Too few commands:** if an app offers too few commands, the ring says so (slot 1 shows a crossed-out menu bar) instead of showing a weak ring. Web pages fall back to the browser's own ring.

### 5. Icons
- **Symbol:** a keyword table maps the command's wording to an Apple SF Symbol. It looks at the object of the command first: "Create image" gets a photo, "Start voice recording" a microphone. With no match, it uses the first letter.
- **Colour:**
  - **Mac apps:** the main colour sampled from the app's own icon.
  - **Web apps:** a short brand-colour table for well-known sites, or a stable colour derived from the site name.
- **Drawing:** the helper draws a circle in that colour with a white symbol (116 px PNG). The plugin hands it to the Actions Ring and caches it. The command name becomes the ring's hover tooltip.

### 6. Run
Pressing a slot presses the **real** menu item or page button through Accessibility. It doesn't fake a keystroke, so it works regardless of keyboard layout. Commands that are currently unavailable are skipped. For web buttons, the toggle state confirms the press worked.

### 7. Keep it fresh
- Menus and pages change: apps finish loading, documents switch mode, Zoom adds meeting controls during a call.
- The plugin re-reads in the background every time you switch to an app, at most every 10 s. After a new page address, it waits about 1.5 s first.
- None of this delays the ring.

## Timings (measured on an M-series MacBook Pro)

| Step | Time | Notes |
|---|---|---|
| Notice you switched app or tab | 0–750 ms | Polling interval |
| Read active Chrome tab address | **12–26 ms** | |
| Read a Mac app's menu bar | **54–118 ms** typical (Slack 54, Claude 55, Finder 111, Notes 118) | Up to 650–720 ms for huge or busy menus (Illustrator, Zoom) |
| Read a web page's controls | **30–100 ms** (Sheets 66–77, Tableau 60, internal AI portal 30) | About 3 s extra the first time if Chrome had page accessibility switched off |
| Filter + rank | **< 5 ms** | |
| App colour from icon | **12–94 ms** | Once per app, then cached |
| Draw the 8 ring icons | **27–100 ms** (typically 30–60) | Then cached: 0 ms |
| **New app or site, end to end** | **≈ 0.1–0.2 s** of work | Plus up to 0.75 s until the switch is noticed |
| Known app or site | **instant** | From cache, refreshed in the background |
| Press a slot | **1–17 ms** | Finding the web button takes 4–11 ms |

## What information it uses, and what it doesn't

| Uses | Never uses |
|---|---|
| Menu command names, menu paths, shortcuts, enabled state | Window contents, documents, messages, cells |
| Web button, toggle and dropdown labels (inside the page only) | Page text, links, lists, tables, chat rows |
| App bundle id, version and icon colour | Screenshots |
| Active tab's site and title (to pick and name the web app) | Full addresses (not stored), browsing history |

Everything runs locally between the plugin and the helper on `127.0.0.1`. Nothing is sent over the network.
