// Web spike: (1) which tab/web app is active in a browser, (2) what a window exposes through Accessibility
// beyond the menu bar (in-page menus, buttons, their labels and shortcuts). Used for Google Sheets in Chrome
// and for Teams, whose features live in a web-based window.
//
//   GET /tab?bundle=<browser id>        -> {"url","title","ms"}      (Apple Events; asks once for Automation permission)
//   GET /tree?bundle=<id>&enable=1      -> {"nodes","actionable":[...],"attributes":[...],"ms","truncated"}
//
// Output can contain page content (document names, people, chat titles). The probe never stores it; the
// caller decides what to keep.
import AppKit
import ApplicationServices

// MARK: - Active tab via Apple Events

let tabScripts: [String: String] = [
    "com.google.Chrome": "tell application id \"com.google.Chrome\" to get {URL, title} of active tab of front window",
    "com.microsoft.edgemac": "tell application id \"com.microsoft.edgemac\" to get {URL, title} of active tab of front window",
    "com.brave.Browser": "tell application id \"com.brave.Browser\" to get {URL, title} of active tab of front window",
    "company.thebrowser.Browser": "tell application id \"company.thebrowser.Browser\" to get {URL, title} of active tab of front window",
    "com.apple.Safari": "tell application id \"com.apple.Safari\" to get {URL, name} of current tab of front window",
]

func activeTab(_ bundle: String) -> [String: Any] {
    guard let src = tabScripts[bundle] else { return ["error": "not a supported browser"] }
    let t0 = Date()
    var err: NSDictionary?
    let out = NSAppleScript(source: src)?.executeAndReturnError(&err)
    let ms = Int(Date().timeIntervalSince(t0) * 1000)
    if let e = err { return ["error": (e[NSAppleScript.errorMessage] as? String) ?? "\(e)", "ms": ms] }
    guard let list = out, list.numberOfItems >= 2 else { return ["error": "no front window", "ms": ms] }
    return ["url": list.atIndex(1)?.stringValue ?? "", "title": list.atIndex(2)?.stringValue ?? "", "ms": ms]
}

// MARK: - Window tree probe

let actionableRoles: Set<String> = ["AXButton", "AXMenuItem", "AXMenuButton", "AXCheckBox", "AXRadioButton",
                                    "AXPopUpButton", "AXMenuBarItem", "AXLink", "AXTab", "AXToggle", "AXDisclosureTriangle"]

func axString(_ el: AXUIElement, _ name: String) -> String? {
    guard let v = ax(el, name) else { return nil }
    if let s = v as? String { return s.isEmpty ? nil : s }
    return nil
}

func probeTree(bundle: String, enable: Bool, enhanced: Bool = false, windowIndex: Int? = nil, pid: Int32? = nil, maxNodes: Int = 25000, budgetMs: Int = 4000) -> [String: Any] {
    guard let targetPid = pid ?? NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first?.processIdentifier
    else { return ["error": "not running"] }
    let axApp = AXUIElementCreateApplication(targetPid)
    AXUIElementSetMessagingTimeout(axApp, 2)
    var enabledNow = false
    if enable {
        // Chromium and Electron build their web accessibility tree only when an assistive client asks for it.
        enabledNow = AXUIElementSetAttributeValue(axApp, "AXManualAccessibility" as CFString, kCFBooleanTrue) == .success
        RunLoop.current.run(until: Date().addingTimeInterval(0.6))
    }
    var enhancedNow = false
    if enhanced {
        // What VoiceOver sets. Chrome builds its web accessibility tree when it sees it. Restored after the walk.
        enhancedNow = AXUIElementSetAttributeValue(axApp, "AXEnhancedUserInterface" as CFString, kCFBooleanTrue) == .success
        RunLoop.current.run(until: Date().addingTimeInterval(1.2))
    }
    defer { if enhancedNow { AXUIElementSetAttributeValue(axApp, "AXEnhancedUserInterface" as CFString, kCFBooleanFalse) } }
    let allWindows = (ax(axApp, kAXWindowsAttribute) as? [AXUIElement]) ?? []
    let windowInfo: [[String: Any]] = allWindows.map { w in
        var size = CGSize.zero
        if let v = ax(w, kAXSizeAttribute) { AXValueGetValue(v as! AXValue, .cgSize, &size) }
        return ["subrole": axString(w, kAXSubroleAttribute) ?? "", "children": kids(w).count, "w": Int(size.width), "h": Int(size.height)]
    }
    let chosen: AnyObject? = windowIndex.flatMap { $0 < allWindows.count ? allWindows[$0] as AnyObject : nil }
        ?? ax(axApp, kAXFocusedWindowAttribute) ?? allWindows.first as AnyObject?
    guard let winObj = chosen else { return ["error": "no window", "windows": windowInfo, "manualAccessibility": enabledNow] }

    let t0 = Date()
    var nodes = 0, truncated = false
    var actionable: [[String: Any]] = []
    var attrNames = Set<String>()
    var roleCounts: [String: Int] = [:]

    func walk(_ el: AXUIElement, _ trail: [String], depth: Int) {
        if nodes >= maxNodes || Int(Date().timeIntervalSince(t0) * 1000) > budgetMs { truncated = true; return }
        nodes += 1
        let role = axString(el, kAXRoleAttribute) ?? "?"
        roleCounts[role, default: 0] += 1
        let title = axString(el, kAXTitleAttribute)
        let desc = axString(el, kAXDescriptionAttribute)
        let help = axString(el, kAXHelpAttribute)
        let label = title ?? desc
        if actionableRoles.contains(role), label != nil || help != nil {
            var names: CFArray?
            if AXUIElementCopyAttributeNames(el, &names) == .success, let n = names as? [String] { n.forEach { attrNames.insert($0) } }
            var item: [String: Any] = ["role": role, "trail": trail.suffix(4).joined(separator: " › ")]
            if let t = title { item["title"] = t }
            if let d = desc { item["description"] = d }
            if let h = help { item["help"] = h }
            if let k = axString(el, "AXKeyShortcutsValue") { item["keyShortcuts"] = k }
            if let dom = axString(el, "AXDOMIdentifier") { item["domId"] = dom }
            if let sub = axString(el, kAXSubroleAttribute) { item["subrole"] = sub }
            item["enabled"] = isEnabled(el)
            actionable.append(item)
        }
        guard depth < 60 else { return }
        let next = (role == "AXGroup" || label == nil) ? trail : trail + ["\(role.replacingOccurrences(of: "AX", with: "")):\(label!.prefix(30))"]
        for k in kids(el) { walk(k, next, depth: depth + 1) }
    }
    walk(winObj as! AXUIElement, [], depth: 0)
    return ["nodes": nodes, "ms": Int(Date().timeIntervalSince(t0) * 1000), "truncated": truncated,
            "manualAccessibility": enabledNow, "enhancedUI": enhancedNow, "windows": windowInfo, "roles": roleCounts, "attributes": Array(attrNames).sorted(),
            "actionable": actionable]
}

// MARK: - Press a web element by its exact label, searching only inside the page (AXWebArea), not browser UI.

func pressInPage(bundle: String, label: String) -> [String: Any] {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first else { return ["result": "not_running"] }
    let axApp = AXUIElementCreateApplication(app.processIdentifier)
    AXUIElementSetMessagingTimeout(axApp, 2)
    guard let win = ax(axApp, kAXFocusedWindowAttribute) ?? (ax(axApp, kAXWindowsAttribute) as? [AXUIElement])?.first as AnyObject?
    else { return ["result": "no_window"] }
    let t0 = Date()
    var found: AXUIElement?
    var visited = 0
    func walk(_ el: AXUIElement, inPage: Bool, depth: Int) {
        if found != nil || depth > 60 || visited > 30000 { return }
        visited += 1
        let role = axString(el, kAXRoleAttribute) ?? ""
        let here = inPage || role == "AXWebArea"
        if here, actionableRoles.contains(role), (axString(el, kAXTitleAttribute) ?? axString(el, kAXDescriptionAttribute)) == label {
            found = el; return
        }
        for k in kids(el) { walk(k, inPage: here, depth: depth + 1) }
    }
    walk(win as! AXUIElement, inPage: false, depth: 0)
    let findMs = Int(Date().timeIntervalSince(t0) * 1000)
    guard let el = found else { return ["result": "not_found", "findMs": findMs] }
    let before = (ax(el, kAXValueAttribute) as? Int)
    let err = AXUIElementPerformAction(el, kAXPressAction as CFString)
    RunLoop.current.run(until: Date().addingTimeInterval(0.4))
    let after = (ax(el, kAXValueAttribute) as? Int)
    return ["result": err == .success ? "ok" : "ax_error", "axError": Int(err.rawValue), "findMs": findMs,
            "valueBefore": before as Any, "valueAfter": after as Any]
}

// MARK: - Generic page commands (production-shaped): only inside the page's AXWebArea, only command-like controls.

let pageCommandRoles: Set<String> = ["AXButton", "AXCheckBox", "AXPopUpButton", "AXMenuButton", "AXToggle"]
// Containers whose children are content (chat rows, file lists, cells, sheet tabs), not commands.
let contentContainers: Set<String> = ["AXList", "AXTable", "AXRow", "AXCell", "AXOutline", "AXGrid", "AXTabGroup", "AXBrowser", "AXRadioGroup"]

/// The page's web area: the one whose URL matches `host` if given, otherwise the first one found.
func findWebArea(_ win: AXUIElement, host: String?, pathPrefix: String? = nil) -> AXUIElement? {
    var areas: [AXUIElement] = []
    func walk(_ el: AXUIElement, depth: Int) {
        if depth > 30 || areas.count > 8 { return }
        if axString(el, kAXRoleAttribute) == "AXWebArea" { areas.append(el); return }
        for k in kids(el) { walk(k, depth: depth + 1) }
    }
    walk(win, depth: 0)
    if let h = host, let match = areas.first(where: { a in
        let u = ax(a, "AXURL")
        let url = (u as? URL) ?? (u as? NSURL).map { $0 as URL }
        guard let url = url, url.host == h else { return false }
        return pathPrefix.map { url.path.hasPrefix($0) } ?? true   // docs.google.com/document vs /presentation
    }) {
        return match
    }
    // With a host given, never guess: reading another pane (split view) would mix sites.
    return host == nil ? areas.first : nil
}

func focusedWindow(_ pid: pid_t) -> AXUIElement? {
    let axApp = AXUIElementCreateApplication(pid)
    AXUIElementSetMessagingTimeout(axApp, 2)
    let w = ax(axApp, kAXFocusedWindowAttribute) ?? (ax(axApp, kAXWindowsAttribute) as? [AXUIElement])?.first as AnyObject?
    return w.map { $0 as! AXUIElement }
}

func webAreaInfo(bundle: String) -> [[String: Any]] {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first,
          let win = focusedWindow(app.processIdentifier) else { return [] }
    var areas: [AXUIElement] = []
    func walk(_ el: AXUIElement, depth: Int) {
        if depth > 30 || areas.count > 8 { return }
        if axString(el, kAXRoleAttribute) == "AXWebArea" { areas.append(el); return }
        for k in kids(el) { walk(k, depth: depth + 1) }
    }
    walk(win, depth: 0)
    return areas.map { a in
        let u = ax(a, "AXURL")
        let host = (u as? URL)?.host ?? (u as? NSURL)?.host ?? ""
        let focused = (ax(a, kAXFocusedAttribute) as? Bool) ?? false
        return ["host": host, "urlType": u.map { String(describing: type(of: $0)) } ?? "nil", "children": kids(a).count, "focused": focused]
    }
}

func pageCommands(bundle: String, host: String?, pathPrefix: String? = nil) -> [String: Any] {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first,
          let win = focusedWindow(app.processIdentifier) else { return ["error": "no window"] }
    let t0 = Date()
    // Chrome builds the page tree lazily: if the first look finds an empty web area, wait and look again.
    var area = findWebArea(win, host: host, pathPrefix: pathPrefix)
    if area == nil || kids(area!).isEmpty {
        RunLoop.current.run(until: Date().addingTimeInterval(0.5))
        area = findWebArea(win, host: host, pathPrefix: pathPrefix)
    }
    guard let page = area else {
        // Chrome switches page accessibility off after a while without assistive-tech use. Wake it; the caller
        // retries in a few seconds (the page tree comes back after ~3 s).
        _ = wakeWebAccessibility(bundle: bundle)
        return ["error": "not_readable", "woke": true, "ms": Int(Date().timeIntervalSince(t0) * 1000)]
    }
    var out: [[String: Any]] = []
    var visited = 0
    func walk(_ el: AXUIElement, inToolbar: Bool, depth: Int) {
        if depth > 60 || visited > 20000 { return }
        visited += 1
        let role = axString(el, kAXRoleAttribute) ?? ""
        if contentContainers.contains(role) { return }   // skip content entirely
        let toolbar = inToolbar || role == "AXToolbar" || role == "AXMenuBar"
        if pageCommandRoles.contains(role), let label = axString(el, kAXTitleAttribute) ?? axString(el, kAXDescriptionAttribute) {
            var item: [String: Any] = ["label": label, "role": role, "toolbar": toolbar, "enabled": isEnabled(el)]
            if let id = axString(el, "AXDOMIdentifier") { item["domId"] = id }
            if let h = axString(el, kAXHelpAttribute) { item["help"] = h }
            out.append(item)
        }
        for k in kids(el) { walk(k, inToolbar: toolbar, depth: depth + 1) }
    }
    walk(page, inToolbar: false, depth: 0)
    return ["controls": out, "visited": visited, "ms": Int(Date().timeIntervalSince(t0) * 1000)]
}

/// Press a control inside the page by DOM id (preferred, stable across languages) or exact label.
func pressPageControl(bundle: String, host: String?, domId: String?, label: String?, pathPrefix: String? = nil) -> [String: Any] {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first,
          let win = focusedWindow(app.processIdentifier), let page = findWebArea(win, host: host, pathPrefix: pathPrefix) else { return ["result": "not_found"] }
    let t0 = Date()
    var found: AXUIElement?
    var visited = 0
    func walk(_ el: AXUIElement, depth: Int) {
        if found != nil || depth > 60 || visited > 20000 { return }
        visited += 1
        let role = axString(el, kAXRoleAttribute) ?? ""
        if pageCommandRoles.contains(role) {
            if let d = domId, axString(el, "AXDOMIdentifier") == d { found = el; return }
            if domId == nil, let l = label, (axString(el, kAXTitleAttribute) ?? axString(el, kAXDescriptionAttribute)) == l { found = el; return }
        }
        for k in kids(el) { walk(k, depth: depth + 1) }
    }
    walk(page, depth: 0)
    if found == nil, domId != nil, let l = label {   // id changed (e.g. app update): fall back to the label
        return pressPageControl(bundle: bundle, host: host, domId: nil, label: l, pathPrefix: pathPrefix)
    }
    guard let el = found else { return ["result": "not_found", "findMs": Int(Date().timeIntervalSince(t0) * 1000)] }
    guard isEnabled(el) else { return ["result": "disabled"] }
    if NSWorkspace.shared.frontmostApplication?.processIdentifier != app.processIdentifier { app.activate() }
    let err = AXUIElementPerformAction(el, kAXPressAction as CFString)
    return ["result": err == .success ? "ok" : "ax_error", "findMs": Int(Date().timeIntervalSince(t0) * 1000)]
}

// MARK: - Web-app colour: a short brand table for well-known web apps, else a stable colour from the host name.

let webBrandColors: [String: String] = [
    "docs.google.com/spreadsheets": "#0F9D58", "docs.google.com/document": "#4285F4", "docs.google.com/presentation": "#F4B400",
    "docs.google.com/forms": "#7248B9", "mail.google.com": "#D93025", "calendar.google.com": "#1A73E8",
    "drive.google.com": "#1E8E3E", "meet.google.com": "#00897B", "github.com": "#24292F",
    "www.notion.so": "#2F2F2F", "www.figma.com": "#A259FF", "chatgpt.com": "#10A37F", "claude.ai": "#D97757",
    "gemini.google.com": "#4E7CF6", "app.slack.com": "#4A154B", "outlook.office.com": "#0F6CBD",
]

func webColor(key: String) -> NSColor {
    let host = String(key.split(separator: "/").first ?? "")
    if let hexStr = webBrandColors[key] ?? webBrandColors[host], let v = UInt32(hexStr.dropFirst(), radix: 16) {
        return NSColor(deviceRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: 1)
    }
    // Unknown site: a stable, readable colour derived from the host name.
    let h = host.unicodeScalars.reduce(UInt32(5381)) { ($0 &* 33) &+ $1.value }
    return NSColor(deviceHue: CGFloat(h % 360) / 360, saturation: 0.55, brightness: 0.62, alpha: 1)
}


// MARK: - Wake Chrome's page accessibility (it switches it off after a period without assistive-tech use).

func wakeWebAccessibility(bundle: String) -> [String: Any] {
    guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bundle).first else { return ["error": "not running"] }
    let axApp = AXUIElementCreateApplication(app.processIdentifier)
    var out: [String: Any] = [:]
    for attr in ["AXEnhancedUserInterface", "AXManualAccessibility"] {
        var settable: DarwinBoolean = false
        let e1 = AXUIElementIsAttributeSettable(axApp, attr as CFString, &settable)
        let e2 = AXUIElementSetAttributeValue(axApp, attr as CFString, kCFBooleanTrue)
        out[attr] = ["settableErr": Int(e1.rawValue), "settable": settable.boolValue, "setErr": Int(e2.rawValue)]
    }
    return out
}
