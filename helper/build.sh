#!/usr/bin/env bash
# Build, bundle and sign the ActionBroker ring (M2).
# Same bundle id and certificate as the M0 probe, so the Accessibility grant carries over.
set -euo pipefail
cd "$(dirname "$0")"

# Signing identity: a stable certificate keeps the Accessibility grant across rebuilds. Without one, ad-hoc
# signing ("-") works but macOS may ask for Accessibility again after each rebuild.
CERT="${SIGN_IDENTITY:--}"
APP="ActionBroker.app"
BIN="ActionBrokerRing"
M1_OUT="$(cd ../m1/out 2>/dev/null && pwd || echo "")"   # optional: rings for the --overlay test mode

pkill -x "$BIN" 2>/dev/null || true
pkill -x ActionBrokerM0 2>/dev/null || true
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleExecutable</key><string>ActionBrokerRing</string>
    <key>CFBundleIdentifier</key><string>com.logitech.prototype.action-broker</string>
    <key>CFBundleName</key><string>ActionBroker</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>0.2</string>
    <key>CFBundleVersion</key><string>2</string>
    <key>LSUIElement</key><true/>
    <key>NSAppleEventsUsageDescription</key><string>ActionBroker reads the active tab's address to pick the right Smart Ring for the web app you are using. The address stays on this Mac.</string>
</dict>
</plist>
PLIST
printf '{"m1Out": "%s"}\n' "$M1_OUT" > "$APP/Contents/Resources/config.json"

swiftc -O -o "$APP/Contents/MacOS/$BIN" main.swift Bridge.swift Icons.swift WebProbe.swift -framework AppKit -framework ApplicationServices -framework Carbon -framework Network
codesign --force --sign "$CERT" --identifier com.logitech.prototype.action-broker "$APP"
codesign -dvv "$APP" 2>&1 | grep -E "Identifier|Authority" || true
echo "Built $APP"
