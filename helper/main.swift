// ActionBroker M2: a simulated Actions Ring that follows the focused app and runs discovered
// menu commands through the Accessibility API (AXPress on the live menu item).
//
// Triggers:
//   - Options+ button set to "Open application" -> ActionBroker.app (comes in as a reopen event)
//   - Global hotkey ⌃⌥Space (no extra permission needed)
// Rings come from M1 (m1/out/rings/<bundle>.ai.json + m1/out/catalog/<bundle>.json).
// Every execution is logged to ~/Library/Application Support/ActionBroker/executions.csv.
//
// Self-test (no UI, resolves every ring slot in running apps, presses nothing):
//   open -W ActionBroker.app --args --selftest
import AppKit
import ApplicationServices
import Carbon.HIToolbox

// MARK: - Paths, config, logging

let fm = FileManager.default
let support = URL(fileURLWithPath: NSHomeDirectory() + "/Library/Application Support/ActionBroker")
try? fm.createDirectory(at: support, withIntermediateDirectories: true)

struct Config: Codable { let m1Out: String }
let config: Config = {
    if let url = Bundle.main.url(forResource: "config", withExtension: "json"),
       let d = try? Data(contentsOf: url), let c = try? JSONDecoder().decode(Config.self, from: d) { return c }
    return Config(m1Out: NSHomeDirectory() + "/Claude Workspace/prototypes/action-broker/m1/out")
}()

final class Log {
    static let url = URL(fileURLWithPath: NSHomeDirectory() + "/Library/Logs/ActionBroker.log")
    static func line(_ s: String) {
        let l = "\(ISO8601DateFormatter().string(from: Date())) \(s)\n"
        FileHandle.standardError.write(l.data(using: .utf8)!)
        if let h = try? FileHandle(forWritingTo: url) { h.seekToEndOfFile(); h.write(l.data(using: .utf8)!); try? h.close() }
        else { try? l.write(to: url, atomically: true, encoding: .utf8) }
    }
    static let csv = support.appendingPathComponent("executions.csv")
    static func execution(_ fields: [String]) {
        if !fm.fileExists(atPath: csv.path) {
            try? "time,bundle_id,action_id,label,trigger,result,resolve_ms,press_ms,ax_error\n".write(to: csv, atomically: true, encoding: .utf8)
        }
        let row = ([ISO8601DateFormatter().string(from: Date())] + fields)
            .map { "\"\($0.replacingOccurrences(of: "\"", with: "'"))\"" }.joined(separator: ",") + "\n"
        if let h = try? FileHandle(forWritingTo: csv) { h.seekToEndOfFile(); h.write(row.data(using: .utf8)!); try? h.close() }
    }
}

// MARK: - Ring data (from M1)

struct Slot: Codable { let id: String; let label: String; let icon: String?; let rationale: String? }
struct RingFile: Codable { let slots: [Slot]; let persona: String? }
struct CatalogAction: Codable { let id: String; let path: [String]; let shortcut: String? }
struct Catalog: Codable { let name: String; let version: String; let actions: [CatalogAction] }

struct LoadedSlot { let slot: Slot; let path: [String]; let shortcut: String? }

func loadRing(_ bundle: String) -> (name: String, slots: [LoadedSlot])? {
    let base = URL(fileURLWithPath: config.m1Out)
    guard let rd = try? Data(contentsOf: base.appendingPathComponent("rings/\(bundle).ai.json")),
          let ring = try? JSONDecoder().decode(RingFile.self, from: rd),
          let cd = try? Data(contentsOf: base.appendingPathComponent("catalog/\(bundle).json")),
          let cat = try? JSONDecoder().decode(Catalog.self, from: cd) else { return nil }
    let byId = Dictionary(cat.actions.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
    let slots = ring.slots.compactMap { s in byId[s.id].map { LoadedSlot(slot: s, path: $0.path, shortcut: $0.shortcut) } }
    return (cat.name, slots)
}

// MARK: - AX menu resolution and execution

func ax(_ el: AXUIElement, _ name: String) -> AnyObject? {
    var v: AnyObject?
    return AXUIElementCopyAttributeValue(el, name as CFString, &v) == .success ? v : nil
}
func kids(_ el: AXUIElement) -> [AXUIElement] { (ax(el, kAXChildrenAttribute) as? [AXUIElement]) ?? [] }
func title(_ el: AXUIElement) -> String { (ax(el, kAXTitleAttribute) as? String) ?? "" }

/// Walks the live menu bar by title path. Returns the menu item, or nil plus the step that failed.
func resolve(pid: pid_t, path: [String]) -> (AXUIElement?, String) {
    let app = AXUIElementCreateApplication(pid)
    AXUIElementSetMessagingTimeout(app, 2)
    guard let barObj = ax(app, kAXMenuBarAttribute) else { return (nil, "no menu bar") }
    var level: [AXUIElement] = kids(barObj as! AXUIElement)
    var found: AXUIElement? = nil
    for (i, step) in path.enumerated() {
        guard let hit = level.first(where: { title($0) == step }) else {
            return (nil, "not found: \(path[0...i].joined(separator: " > "))")
        }
        found = hit
        // Descend: bar item / menu item -> AXMenu -> items
        level = kids(hit).flatMap { (ax($0, kAXRoleAttribute) as? String) == (kAXMenuRole as String) ? kids($0) : [$0] }
    }
    return (found, "ok")
}

func isEnabled(_ el: AXUIElement) -> Bool { (ax(el, kAXEnabledAttribute) as? Bool) ?? false }

// MARK: - Focus tracking (the target is the last app that wasn't us)

final class FocusTracker {
    static let shared = FocusTracker()
    private(set) var lastApp: NSRunningApplication? = NSWorkspace.shared.frontmostApplication
    init() {
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didActivateApplicationNotification,
                                                          object: nil, queue: .main) { [weak self] n in
            guard let app = n.userInfo?[NSWorkspace.applicationUserInfoKey] as? NSRunningApplication,
                  !FocusTracker.ignored(app) else { return }
            self?.lastApp = app
            // Keep browsers' page accessibility on, so web-app rings can be read the moment the user arrives.
            if let id = app.bundleIdentifier, tabScripts[id] != nil { _ = wakeWebAccessibility(bundle: id) }
        }
    }
    /// Our own process and Logitech overlays (Options+, Plugin Service, Actions Ring) are never the target.
    static func ignored(_ a: NSRunningApplication) -> Bool {
        if a.processIdentifier == ProcessInfo.processInfo.processIdentifier { return true }
        let id = (a.bundleIdentifier ?? "").lowercased()
        return id.hasPrefix("com.logi") || id.contains("loupedeck") || id.contains("logiplugin")
    }
    var target: NSRunningApplication? {
        if let f = NSWorkspace.shared.frontmostApplication, !FocusTracker.ignored(f) { return f }
        return lastApp
    }
}

// MARK: - Ring UI

let RING: CGFloat = 400, RX: CGFloat = 138, RY: CGFloat = 128, BTN_W: CGFloat = 108, BTN_H: CGFloat = 56

final class KeyPanel: NSPanel {
    override var canBecomeKey: Bool { true }
    var onKey: ((NSEvent) -> Void)?
    override func keyDown(with e: NSEvent) { onKey?(e) }
}

final class SlotButton: NSView {
    let index: Int, enabled: Bool
    var onTap: (() -> Void)?, onHover: ((Bool) -> Void)?
    private let bg = NSView()
    init(frame: NSRect, index: Int, label: String, icon: String?, enabled: Bool) {
        self.index = index; self.enabled = enabled
        super.init(frame: frame)
        wantsLayer = true
        bg.frame = bounds; bg.wantsLayer = true
        bg.layer?.cornerRadius = 12
        bg.layer?.backgroundColor = NSColor.white.withAlphaComponent(enabled ? 0.10 : 0.04).cgColor
        addSubview(bg)
        let img = NSImageView(frame: NSRect(x: (frame.width - 20) / 2, y: frame.height - 26, width: 20, height: 20))
        let sym = icon.flatMap { NSImage(systemSymbolName: $0, accessibilityDescription: label) }
            ?? NSImage(systemSymbolName: "circle.dashed", accessibilityDescription: label)
        img.image = sym; img.contentTintColor = enabled ? .white : .gray
        addSubview(img)
        let t = NSTextField(labelWithString: "\(index + 1)  \(label)")
        t.font = .systemFont(ofSize: 11, weight: .medium); t.alignment = .center
        t.textColor = enabled ? .white : .gray; t.lineBreakMode = .byTruncatingTail
        t.frame = NSRect(x: 2, y: 6, width: frame.width - 4, height: 16)
        addSubview(t)
        addTrackingArea(NSTrackingArea(rect: bounds, options: [.mouseEnteredAndExited, .activeAlways], owner: self))
    }
    required init?(coder: NSCoder) { fatalError() }
    func highlight(_ on: Bool) {
        bg.layer?.backgroundColor = on ? NSColor(red: 0.506, green: 0.306, blue: 0.980, alpha: 0.85).cgColor  // Options+ purple #814EFA
            : NSColor.white.withAlphaComponent(enabled ? 0.10 : 0.04).cgColor
    }
    override func mouseEntered(with e: NSEvent) { highlight(true); onHover?(true) }
    override func mouseExited(with e: NSEvent) { highlight(false); onHover?(false) }
    override func mouseUp(with e: NSEvent) { onTap?() }
}

final class RingSession {
    let target: NSRunningApplication, trigger: String
    var panel: KeyPanel?, center: NSTextField?, clickMonitor: Any?
    var onClose: (() -> Void)?
    var resolved: [(LoadedSlot, AXUIElement?, Bool, Int)] = []   // slot, element, enabled, resolve ms

    init(target: NSRunningApplication, trigger: String) { self.target = target; self.trigger = trigger }

    func show() {
        let bid = target.bundleIdentifier ?? "?"
        let appName = target.localizedName ?? bid
        let ring = loadRing(bid)
        if let ring = ring {
            for s in ring.slots {
                let t0 = Date()
                let (el, _) = resolve(pid: target.processIdentifier, path: s.path)
                resolved.append((s, el, el.map(isEnabled) ?? false, Int(Date().timeIntervalSince(t0) * 1000)))
            }
        }
        Log.line("open ring \(bid) trigger=\(trigger) slots=\(resolved.count) found=\(resolved.filter { $0.1 != nil }.count) enabled=\(resolved.filter { $0.2 }.count)")

        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main!
        var origin = NSPoint(x: mouse.x - RING / 2, y: mouse.y - RING / 2)
        let vf = screen.visibleFrame
        origin.x = min(max(origin.x, vf.minX + 12), vf.maxX - RING - 12)
        origin.y = min(max(origin.y, vf.minY + 12), vf.maxY - RING - 12)

        let p = KeyPanel(contentRect: NSRect(origin: origin, size: NSSize(width: RING, height: RING)),
                         styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        p.level = .popUpMenu; p.isOpaque = false; p.backgroundColor = .clear; p.hasShadow = true
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let blur = NSVisualEffectView(frame: NSRect(x: 0, y: 0, width: RING, height: RING))
        blur.material = .hudWindow; blur.state = .active; blur.blendingMode = .behindWindow
        blur.wantsLayer = true; blur.layer?.cornerRadius = RING / 2; blur.layer?.masksToBounds = true
        p.contentView = blur

        let c = NSTextField(wrappingLabelWithString: ring == nil ? "No ring for \(appName) yet.\nRun M0 + M1 for this app." : appName)
        c.alignment = .center; c.textColor = .white; c.font = .systemFont(ofSize: 13, weight: .semibold)
        c.frame = NSRect(x: RING / 2 - 80, y: RING / 2 - 40, width: 160, height: 80)
        blur.addSubview(c); center = c

        for (i, r) in resolved.prefix(8).enumerated() {
            let a = (90 - Double(i) * 45) * .pi / 180  // slot 1 at top, clockwise
            let cx = RING / 2 + RX * CGFloat(cos(a)), cy = RING / 2 + RY * CGFloat(sin(a))
            let b = SlotButton(frame: NSRect(x: cx - BTN_W / 2, y: cy - BTN_H / 2, width: BTN_W, height: BTN_H),
                               index: i, label: r.0.slot.label, icon: r.0.slot.icon, enabled: r.2)
            b.onTap = { [weak self] in self?.run(i) }
            b.onHover = { [weak self] on in
                guard let self = self else { return }
                let s = self.resolved[i]
                let state = s.1 == nil ? "not found in menu" : (s.2 ? "" : "unavailable right now")
                self.center?.stringValue = on ? "\(s.0.path.joined(separator: " › "))\(s.0.shortcut.map { "\n\($0)" } ?? "")\(state.isEmpty ? "" : "\n(\(state))")" : appName
            }
            blur.addSubview(b)
        }
        p.onKey = { [weak self] e in
            if e.keyCode == UInt16(kVK_Escape) { self?.close(reason: "esc") }
            else if let ch = e.charactersIgnoringModifiers, let n = Int(ch), (1...8).contains(n) { self?.run(n - 1) }
        }
        p.makeKeyAndOrderFront(nil)
        clickMonitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            self?.close(reason: "click outside")
        }
        panel = p
    }

    func run(_ i: Int) {
        guard i < resolved.count else { return }
        let (s, el, enabled, rms) = resolved[i]
        let bid = target.bundleIdentifier ?? "?"
        close(reason: "run")
        guard let item = el else {
            Log.execution([bid, s.slot.id, s.slot.label, trigger, "not_found", "\(rms)", "", ""]); return
        }
        // AXPress returns .success even for disabled items (verified on Photoshop "Select Subject"
        // with no document), so its result can't confirm execution. Don't press disabled items.
        if !enabled {
            Log.execution([bid, s.slot.id, s.slot.label, trigger, "skipped_disabled", "\(rms)", "", ""])
            NSSound.beep(); return
        }
        // Give focus back to the target app before pressing (menu commands act on its key window).
        target.activate()
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.12) {
            let t0 = Date()
            let err = AXUIElementPerformAction(item, kAXPressAction as CFString)
            let ms = Int(Date().timeIntervalSince(t0) * 1000)
            let result = err == .success ? "ok" : "ax_error"
            Log.execution([bid, s.slot.id, s.slot.label, self.trigger, result, "\(rms)", "\(ms)", "\(err.rawValue)"])
            Log.line("run \(bid) \(s.slot.label): \(result) (\(err.rawValue)) press=\(ms)ms")
        }
    }

    func close(reason: String) {
        if let m = clickMonitor { NSEvent.removeMonitor(m); clickMonitor = nil }
        panel?.orderOut(nil); panel = nil
        onClose?()
    }
}

// MARK: - Self-test (resolve only; never presses)

func selfTest() -> Int32 {
    let base = URL(fileURLWithPath: config.m1Out).appendingPathComponent("rings")
    let files = ((try? fm.contentsOfDirectory(atPath: base.path)) ?? []).filter { $0.hasSuffix(".ai.json") }
    var report = "| App | Running | Slots | Found | Enabled now | Invalid SF Symbols | Resolve ms (max) |\n|---|---|---|---|---|---|---|\n"
    var missing: [String] = []
    for f in files.sorted() {
        let bid = String(f.dropLast(".ai.json".count))
        guard let ring = loadRing(bid) else { continue }
        let badIcons = ring.slots.filter { s in s.slot.icon.flatMap { NSImage(systemSymbolName: $0, accessibilityDescription: nil) } == nil }
        guard let app = NSRunningApplication.runningApplications(withBundleIdentifier: bid).first else {
            report += "| \(ring.name) | no | \(ring.slots.count) | – | – | \(badIcons.count) | – |\n"; continue
        }
        var found = 0, enabled = 0, maxMs = 0
        for s in ring.slots {
            let t0 = Date()
            let (el, why) = resolve(pid: app.processIdentifier, path: s.path)
            maxMs = max(maxMs, Int(Date().timeIntervalSince(t0) * 1000))
            if let el = el { found += 1; if isEnabled(el) { enabled += 1 } } else { missing.append("\(ring.name): \(why)") }
        }
        report += "| \(ring.name) | yes | \(ring.slots.count) | \(found) | \(enabled) | \(badIcons.count)\(badIcons.isEmpty ? "" : " (" + badIcons.map { $0.slot.icon ?? "" }.joined(separator: ", ") + ")") | \(maxMs) |\n"
    }
    if !missing.isEmpty { report += "\nNot found:\n" + missing.map { "- \($0)" }.joined(separator: "\n") + "\n" }
    try? report.write(to: support.appendingPathComponent("selftest.md"), atomically: true, encoding: .utf8)
    print(report)
    return 0
}

// MARK: - App delegate, hotkey

final class AppDelegate: NSObject, NSApplicationDelegate {
    var session: RingSession?
    var hotKeyRef: EventHotKeyRef?
    let bridge = BridgeServer()

    func applicationDidFinishLaunching(_ n: Notification) {
        _ = FocusTracker.shared
        if !AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String: true] as CFDictionary) {
            Log.line("NO_AX_PERMISSION")
        }
        if CommandLine.arguments.contains("--selftest") { exit(selfTest()) }
        // Test hook: --press <bundle-id> <slot 1-8>  (runs one ring slot exactly as a click would)
        if let i = CommandLine.arguments.firstIndex(of: "--press"), CommandLine.arguments.count > i + 2,
           let n = Int(CommandLine.arguments[i + 2]),
           let target = NSRunningApplication.runningApplications(withBundleIdentifier: CommandLine.arguments[i + 1]).first {
            let s = RingSession(target: target, trigger: "test")
            if let ring = loadRing(CommandLine.arguments[i + 1]) {
                for sl in ring.slots { let (el, _) = resolve(pid: target.processIdentifier, path: sl.path); s.resolved.append((sl, el, el.map(isEnabled) ?? false, 0)) }
            }
            s.run(n - 1)
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { exit(0) }
            return
        }
        // The ⌃⌥Space test overlay (AI rings from M1) is opt-in; the Smart Ring plugin only needs the bridge.
        let overlay = CommandLine.arguments.contains("--overlay")
        if overlay { registerHotKey() }
        bridge.start()
        Log.line("ActionBroker ring ready (rings: \(config.m1Out))")
        if overlay && !CommandLine.arguments.contains("--background") { trigger("launch") }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        if CommandLine.arguments.contains("--overlay") { trigger("reopen") }
        return false
    }

    func trigger(_ how: String) {
        if session != nil { session?.close(reason: "retrigger"); return }  // a second press closes the ring
        guard let target = FocusTracker.shared.target else { Log.line("no target app"); return }
        let s = RingSession(target: target, trigger: how)
        s.onClose = { [weak self] in self?.session = nil }
        session = s
        s.show()
    }

    func registerHotKey() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, _ in
            DispatchQueue.main.async { (NSApp.delegate as? AppDelegate)?.trigger("hotkey") }
            return noErr
        }, 1, &spec, nil, nil)
        let id = EventHotKeyID(signature: OSType(0x4142524E), id: 1)  // 'ABRN'
        RegisterEventHotKey(UInt32(kVK_Space), UInt32(controlKey | optionKey), id, GetApplicationEventTarget(), 0, &hotKeyRef)
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
