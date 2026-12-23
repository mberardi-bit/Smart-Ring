// ActionBroker bridge: a tiny localhost HTTP API so the Logi Plugin Service plugin (C#) can read
// app menus and press menu items without its own Accessibility permission.
// In production this would live inside the Options+ agent, which already has AX access.
//
//   GET  /frontmost                 -> {"bundleId","name","version","pid"}
//   GET  /menus?bundle=<id>         -> {"bundleId","name","version","topMenus":[...],"items":[{path,title,shortcut,enabled,hasSubmenu}]}
//   POST /press  {"bundle","path":[...]}  -> {"result":"ok|disabled|not_found|ax_error|not_running","ms":n}
//   POST /enabled {"bundle","paths":[[...],...]} -> {"enabled":[true,false,...]}
//
// Bound to 127.0.0.1 only.
import AppKit
import ApplicationServices
import Network

let BRIDGE_PORT: UInt16 = 8791

// MARK: - Menu walk (same logic as the M0 probe)

let glyphMap: [Int: String] = [
    0x02: "⇥", 0x04: "⌅", 0x0B: "↩", 0x17: "⌫", 0x1B: "⎋", 0x1C: "⌧", 0x64: "←", 0x65: "→",
    0x68: "↑", 0x6A: "↓", 0x09: "Space", 0x6F: "F1", 0x70: "F2", 0x71: "F3", 0x72: "F4", 0x73: "F5",
    0x74: "F6", 0x75: "F7", 0x76: "F8", 0x77: "F9", 0x78: "F10", 0x79: "F11", 0x7A: "F12",
]

func shortcutString(_ el: AXUIElement) -> String? {
    let ch = (ax(el, kAXMenuItemCmdCharAttribute) as? String).flatMap { $0.isEmpty ? nil : $0 }
    let glyph = (ax(el, kAXMenuItemCmdGlyphAttribute) as? Int).flatMap { $0 == 0 ? nil : $0 }
    guard ch != nil || glyph != nil else { return nil }
    let m = (ax(el, kAXMenuItemCmdModifiersAttribute) as? Int) ?? 0
    var s = ""
    if m & 4 != 0 { s += "⌃" }
    if m & 2 != 0 { s += "⌥" }
    if m & 1 != 0 { s += "⇧" }
    if m & 8 == 0 { s += "⌘" }
    return s + (ch ?? glyphMap[glyph!] ?? "?")
}

func walkMenus(_ el: AXUIElement, _ path: [String], _ out: inout [[String: Any]], depth: Int = 0) {
    guard depth < 8 else { return }
    for k in kids(el) {
        let role = (ax(k, kAXRoleAttribute) as? String) ?? ""
        let t = title(k)
        if role == (kAXMenuBarItemRole as String) {
            if path.isEmpty && t == "Apple" { continue }
            walkMenus(k, path + [t], &out, depth: depth + 1)
        } else if role == (kAXMenuItemRole as String) {
            guard !t.isEmpty else { continue }
            let sub = !kids(k).isEmpty
            var item: [String: Any] = ["path": path + [t], "title": t, "enabled": isEnabled(k), "hasSubmenu": sub]
            if let sc = shortcutString(k) { item["shortcut"] = sc }
            out.append(item)
            if sub { walkMenus(k, path + [t], &out, depth: depth + 1) }
        } else {
            walkMenus(k, path, &out, depth: depth + 1)
        }
    }
}

func appInfo(_ app: NSRunningApplication) -> [String: Any] {
    let b = app.bundleURL.flatMap { Bundle(url: $0) }
    return ["bundleId": app.bundleIdentifier ?? "", "name": app.localizedName ?? "",
            "version": (b?.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "?",
            "pid": Int(app.processIdentifier)]
}

// MARK: - Handlers (run on main thread: AX + NSWorkspace)

func handle(method: String, path: String, query: [String: String], body: Data) -> (Int, [String: Any]) {
    switch (method, path) {
    case ("GET", "/frontmost"):
        guard let a = FocusTracker.shared.target else { return (404, ["error": "no frontmost app"]) }
        return (200, appInfo(a))

    case ("GET", "/menus"):
        guard let bid = query["bundle"], let app = NSRunningApplication.runningApplications(withBundleIdentifier: bid).first
        else { return (404, ["error": "not running"]) }
        let axApp = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(axApp, 3)
        guard let bar = ax(axApp, kAXMenuBarAttribute) else { return (409, ["error": "no menu bar"]) }
        let t0 = Date()
        var items: [[String: Any]] = []
        walkMenus(bar as! AXUIElement, [], &items)
        let tops = kids(bar as! AXUIElement).map(title).filter { $0 != "Apple" }
        var r = appInfo(app)
        r["topMenus"] = tops; r["items"] = items; r["readMs"] = Int(Date().timeIntervalSince(t0) * 1000)
        Log.line("bridge menus \(bid): \(items.count) items in \(r["readMs"]!) ms")
        return (200, r)

    case ("POST", "/press"):
        guard let j = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let bid = j["bundle"] as? String, let p = j["path"] as? [String] else { return (400, ["error": "bad body"]) }
        guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bid).first
        else { return (200, ["result": "not_running"]) }
        let t0 = Date()
        let (el, why) = resolve(pid: app.processIdentifier, path: p)
        guard let item = el else {
            Log.execution([bid, p.joined(separator: " > "), p.last ?? "", "plugin", "not_found", "", "", why])
            return (200, ["result": "not_found", "detail": why])
        }
        // AXPress reports success even for disabled items, so check first.
        guard isEnabled(item) else {
            Log.execution([bid, p.joined(separator: " > "), p.last ?? "", "plugin", "skipped_disabled", "", "", ""])
            return (200, ["result": "disabled"])
        }
        if NSWorkspace.shared.frontmostApplication?.processIdentifier != app.processIdentifier { app.activate() }
        let err = AXUIElementPerformAction(item, kAXPressAction as CFString)
        let ms = Int(Date().timeIntervalSince(t0) * 1000)
        let res = err == .success ? "ok" : "ax_error"
        Log.execution([bid, p.joined(separator: " > "), p.last ?? "", "plugin", res, "", "\(ms)", "\(err.rawValue)"])
        return (200, ["result": res, "ms": ms])

    case ("POST", "/enabled"):
        guard let j = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let bid = j["bundle"] as? String, let paths = j["paths"] as? [[String]] else { return (400, ["error": "bad body"]) }
        guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bid).first
        else { return (200, ["enabled": paths.map { _ in false }]) }
        return (200, ["enabled": paths.map { p in resolve(pid: app.processIdentifier, path: p).0.map(isEnabled) ?? false }])

    case ("GET", "/tab"):
        guard let bid = query["bundle"] else { return (400, ["error": "bundle required"]) }
        return (200, activeTab(bid))

    case ("GET", "/tree"):
        guard let bid = query["bundle"] else { return (400, ["error": "bundle required"]) }
        return (200, probeTree(bundle: bid, enable: query["enable"] == "1", enhanced: query["enhanced"] == "1", windowIndex: query["win"].flatMap { Int($0) }, pid: query["pid"].flatMap { Int32($0) }))

    case ("POST", "/pressweb"):
        guard let j = try? JSONSerialization.jsonObject(with: body) as? [String: Any],
              let bid = j["bundle"] as? String, let label = j["label"] as? String else { return (400, ["error": "bad body"]) }
        return (200, pressInPage(bundle: bid, label: label))

    case ("GET", "/wake"):
        return (200, wakeWebAccessibility(bundle: query["bundle"] ?? ""))

    case ("GET", "/webareas"):
        return (200, ["areas": webAreaInfo(bundle: query["bundle"] ?? "")])

    case ("GET", "/pagecmds"):
        guard let bid = query["bundle"] else { return (400, ["error": "bundle required"]) }
        return (200, pageCommands(bundle: bid, host: query["host"], pathPrefix: query["path"].flatMap { $0.isEmpty ? nil : $0 }))

    case ("POST", "/presspage"):
        guard let j = try? JSONSerialization.jsonObject(with: body) as? [String: Any], let bid = j["bundle"] as? String
        else { return (400, ["error": "bad body"]) }
        let r = pressPageControl(bundle: bid, host: j["host"] as? String, domId: j["domId"] as? String, label: j["label"] as? String,
                                 pathPrefix: (j["path"] as? String).flatMap { $0.isEmpty ? nil : $0 })
        Log.execution([bid, (j["domId"] as? String) ?? "", (j["label"] as? String) ?? "", "plugin-web", (r["result"] as? String) ?? "", "", "", ""])
        return (200, r)

    case ("GET", "/appcolor"):
        guard let bid = query["bundle"] else { return (400, ["error": "bundle required"]) }
        let t0 = Date()
        let c = appAccentColor(bid)
        return (200, ["hex": hex(c), "ms": Int(Date().timeIntervalSince(t0) * 1000)])

    case ("GET", "/icon"):
        guard let bid = query["bundle"] else { return (400, ["error": "bundle required"]) }
        let size = Int(query["size"] ?? "") ?? 116
        guard let png = renderIcon(bundleId: bid, symbol: query["symbol"].flatMap { $0.isEmpty ? nil : $0 },
                                   text: query["text"] ?? "?", size: max(32, min(size, 512)),
                                   webKey: query["web"].flatMap { $0.isEmpty ? nil : $0 }) else { return (500, ["error": "render failed"]) }
        return (200, ["_png": png])

    default:
        return (404, ["error": "unknown route \(method) \(path)"])
    }
}

// MARK: - Minimal HTTP/1.1 server

final class BridgeServer {
    private var listener: NWListener?

    func start() {
        do {
            let params = NWParameters.tcp
            params.requiredLocalEndpoint = NWEndpoint.hostPort(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: BRIDGE_PORT)!)
            params.allowLocalEndpointReuse = true
            let l = try NWListener(using: params)
            l.newConnectionHandler = { [weak self] c in self?.serve(c) }
            l.stateUpdateHandler = { s in Log.line("bridge listener: \(s)") }
            l.start(queue: .global())
            listener = l
        } catch { Log.line("bridge failed to start: \(error)") }
    }

    private func serve(_ c: NWConnection) {
        c.start(queue: .global())
        var buf = Data()
        func readMore() {
            c.receive(minimumIncompleteLength: 1, maximumLength: 1 << 20) { data, _, done, err in
                if let d = data { buf.append(d) }
                if let req = Self.parse(buf) {
                    DispatchQueue.main.async {
                        let (code, obj) = handle(method: req.method, path: req.path, query: req.query, body: req.body)
                        let png = obj["_png"] as? Data
                        let json = png ?? (try? JSONSerialization.data(withJSONObject: obj)) ?? Data("{}".utf8)
                        var head = "HTTP/1.1 \(code) \(code == 200 ? "OK" : "ERR")\r\nContent-Type: \(png == nil ? "application/json" : "image/png")\r\n"
                        head += "Content-Length: \(json.count)\r\nConnection: close\r\n\r\n"
                        c.send(content: Data(head.utf8) + json, completion: .contentProcessed { _ in c.cancel() })
                    }
                } else if done || err != nil {
                    c.cancel()
                } else {
                    readMore()
                }
            }
        }
        readMore()
    }

    struct Req { let method: String; let path: String; let query: [String: String]; let body: Data }

    static func parse(_ d: Data) -> Req? {
        guard let sep = d.range(of: Data("\r\n\r\n".utf8)),
              let head = String(data: d[..<sep.lowerBound], encoding: .utf8) else { return nil }
        let lines = head.components(separatedBy: "\r\n")
        let parts = lines[0].split(separator: " ")
        guard parts.count >= 2 else { return nil }
        let len = lines.compactMap { l -> Int? in
            let kv = l.split(separator: ":", maxSplits: 1)
            return kv.count == 2 && kv[0].lowercased() == "content-length" ? Int(kv[1].trimmingCharacters(in: .whitespaces)) : nil
        }.first ?? 0
        let body = d[sep.upperBound...]
        guard body.count >= len else { return nil }
        let comps = URLComponents(string: String(parts[1]))
        var q: [String: String] = [:]
        comps?.queryItems?.forEach { q[$0.name] = $0.value ?? "" }
        return Req(method: String(parts[0]), path: comps?.path ?? "/", query: q, body: Data(body.prefix(len)))
    }
}
