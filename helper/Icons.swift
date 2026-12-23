// Icon rendering for the Menu Actions plugin (no AI):
//  - app accent colour: dominant saturated hue of the app's own icon
//  - glyph: an SF Symbol chosen by the plugin's keyword table, or a monogram fallback
//  - output: PNG, filled circle in the app colour with a white glyph
//
//   GET /appcolor?bundle=<id>                         -> {"hex":"#4A154B","ms":n}
//   GET /icon?bundle=<id>&symbol=<sf name>&text=<fallback letter>&size=116  -> image/png
import AppKit

var colorCache: [String: NSColor] = [:]

func appAccentColor(_ bundleId: String) -> NSColor {
    if let c = colorCache[bundleId] { return c }
    let fallback = NSColor(calibratedWhite: 0.22, alpha: 1)
    guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundleId) else { return fallback }
    let icon = NSWorkspace.shared.icon(forFile: url.path)
    let n = 48
    guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: n, pixelsHigh: n, bitsPerSample: 8,
                                     samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                     colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return fallback }
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    icon.draw(in: NSRect(x: 0, y: 0, width: n, height: n))
    NSGraphicsContext.restoreGraphicsState()

    // 12 hue buckets weighted by saturation; ignore transparent, near-white, near-black and grey pixels.
    var weight = [Double](repeating: 0, count: 12)
    var sums = [(Double, Double, Double)](repeating: (0, 0, 0), count: 12)
    for x in 0..<n {
        for y in 0..<n {
            guard let c = rep.colorAt(x: x, y: y)?.usingColorSpace(.deviceRGB), c.alphaComponent > 0.6 else { continue }
            var h: CGFloat = 0, s: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
            c.getHue(&h, saturation: &s, brightness: &b, alpha: &a)
            guard s > 0.3, b > 0.2, b < 0.97 else { continue }
            let bin = min(11, Int(h * 12))
            weight[bin] += Double(s)
            sums[bin].0 += Double(c.redComponent) * Double(s)
            sums[bin].1 += Double(c.greenComponent) * Double(s)
            sums[bin].2 += Double(c.blueComponent) * Double(s)
        }
    }
    var color = fallback
    if let best = weight.indices.max(by: { weight[$0] < weight[$1] }), weight[best] > 8 {
        let w = weight[best]
        color = NSColor(deviceRed: sums[best].0 / w, green: sums[best].1 / w, blue: sums[best].2 / w, alpha: 1)
        // Keep white glyphs readable: cap brightness for very light accents (e.g. Notes yellow).
        var h: CGFloat = 0, s: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        color.getHue(&h, saturation: &s, brightness: &b, alpha: &a)
        if b > 0.82 { color = NSColor(deviceHue: h, saturation: max(s, 0.55), brightness: 0.78, alpha: 1) }
    }
    colorCache[bundleId] = color
    return color
}

func hex(_ c: NSColor) -> String {
    let d = c.usingColorSpace(.deviceRGB) ?? c
    return String(format: "#%02X%02X%02X", Int(d.redComponent * 255), Int(d.greenComponent * 255), Int(d.blueComponent * 255))
}

func renderIcon(bundleId: String, symbol: String?, text: String, size: Int, webKey: String? = nil) -> Data? {
    let color = webKey.map(webColor) ?? appAccentColor(bundleId)
    guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                                     samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                     colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0) else { return nil }
    let s = CGFloat(size)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    // Filled circle in the app colour, inset so the ring's own bubble shows a thin edge.
    let inset = s * 0.08
    color.setFill()
    NSBezierPath(ovalIn: NSRect(x: inset, y: inset, width: s - 2 * inset, height: s - 2 * inset)).fill()

    if let name = symbol,
       let base = NSImage(systemSymbolName: name, accessibilityDescription: nil),
       let img = base.withSymbolConfiguration(.init(pointSize: s * 0.36, weight: .semibold)
                                                .applying(.init(paletteColors: [.white]))) {
        let r = img.size
        let scale = min((s * 0.46) / r.width, (s * 0.46) / r.height, 1.6)
        let w = r.width * scale, h = r.height * scale
        img.draw(in: NSRect(x: (s - w) / 2, y: (s - h) / 2, width: w, height: h))
    } else {
        let letter = String(text.prefix(1)).uppercased()
        let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: s * 0.42, weight: .bold),
                                                    .foregroundColor: NSColor.white]
        let str = NSAttributedString(string: letter, attributes: attrs)
        let sz = str.size()
        str.draw(at: NSPoint(x: (s - sz.width) / 2, y: (s - sz.height) / 2))
    }
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])
}
