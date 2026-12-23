#!/usr/bin/env bash
# Smart Ring: one-shot install for macOS.
#   1. builds the ActionBroker helper and installs it in ~/Applications
#   2. builds the Smart Ring plugin and links it into the Logi Plugin Service
# Re-run any time to update. Nothing here needs admin rights.
set -euo pipefail
cd "$(dirname "$0")"
ROOT="$(pwd)"

say() { printf '\n\033[1m%s\033[0m\n' "$*"; }
fail() { printf '\n\033[31mError: %s\033[0m\n' "$*" >&2; exit 1; }

[[ "$(uname)" == "Darwin" ]] || fail "macOS only."

say "1/5 Checking prerequisites"
command -v swiftc >/dev/null || fail "Swift compiler not found. Install the Xcode Command Line Tools: xcode-select --install"
[[ -d "/Applications/Utilities/LogiPluginService.app" ]] || fail "Logi Plugin Service not found. Install or update Logi Options+ first."
LPS_VERSION=$(defaults read /Applications/Utilities/LogiPluginService.app/Contents/Info.plist CFBundleShortVersionString 2>/dev/null || echo "?")
echo "   Logi Plugin Service $LPS_VERSION"

export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH"
if ! command -v dotnet >/dev/null || ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    say "   .NET 10 SDK not found: installing it into ~/.dotnet (no admin rights needed)"
    TMP=$(mktemp -d)
    curl -sSL -o "$TMP/dotnet-install.sh" https://dot.net/v1/dotnet-install.sh
    bash "$TMP/dotnet-install.sh" --channel 10.0 --install-dir "$HOME/.dotnet"
    rm -rf "$TMP"
fi
export DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1
echo "   .NET $(dotnet --version)"

say "2/5 Building the ActionBroker helper"
( cd helper && ./build.sh )
mkdir -p "$HOME/Applications"
pkill -x ActionBrokerRing 2>/dev/null || true
rm -rf "$HOME/Applications/ActionBroker.app"
cp -R helper/ActionBroker.app "$HOME/Applications/"

say "3/5 Building the Smart Ring plugin"
( cd plugin/MenuActionsPlugin && dotnet build -c Release 2>&1 | grep -E "error|Build succeeded|plugin link" )

say "4/5 Starting the helper"
open -g "$HOME/Applications/ActionBroker.app" --args --background
sleep 2
if curl -s -m 3 127.0.0.1:8791/frontmost >/dev/null; then echo "   Helper is running on 127.0.0.1:8791"; else echo "   Helper did not answer yet; see the permission steps below."; fi

say "5/5 Done. Three one-time steps:"
cat <<'TXT'
   a) Accessibility: System Settings > Privacy & Security > Accessibility > turn on "ActionBroker".
      (If it isn't listed, click + and add ~/Applications/ActionBroker.app.) Then run:
         open -g ~/Applications/ActionBroker.app --args --background
   b) Chrome: the first time you use the ring in Chrome, macOS asks whether ActionBroker may control
      Google Chrome. Click OK. (Needed to know which web app is in the active tab.)
   c) Options+: open the Actions Ring customisation > All Actions > Installed Plugins >
      "Menu Actions (prototype)" > Smart Ring, and drag "Smart slot 1" ... "Smart slot 8" onto the 8 ring positions.
      If the plugin isn't listed: Options+ settings > Restart Logi Plugin Service.

   Optional: keep the helper running after restarts with
   System Settings > General > Login Items > + > ~/Applications/ActionBroker.app
TXT
