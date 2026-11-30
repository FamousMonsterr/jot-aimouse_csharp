#!/usr/bin/env bash
# Build, sign, and optionally install Jot AI Mouse.app purely with SwiftPM + CommandLineTools
# (no full Xcode.app required).
#
# Usage:
#   ./scripts/build-spm.sh             # builds ./build/Jot AI Mouse.app
#   ./scripts/build-spm.sh --install   # builds and updates /Applications/Jot AI Mouse.app
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP_NAME="Jot AI Mouse"
EXECUTABLE="JotAiMouse"
BUNDLE_ID="com.famousmonsterr.jot-aimouse"
VERSION="$(tr -d '[:space:]' < "$ROOT/VERSION")"
BUILD_NUM="${BUILD_NUM:-$(git -C "$ROOT" rev-list --count HEAD 2>/dev/null || echo 1)}"
OUT_DIR="$ROOT/build"
APP_BUNDLE="$OUT_DIR/${APP_NAME}.app"
INSTALL_TO_APPS=false

for arg in "$@"; do
    case "$arg" in
        --install) INSTALL_TO_APPS=true ;;
    esac
done

echo "==> Building $APP_NAME v$VERSION (build $BUILD_NUM) with SwiftPM..."
cd "$ROOT"

# macOS 27 CommandLineTools (without Xcode) lacks the SwiftUIMacros plugin used by
# MacOSX27.sdk's @State macro. Auto-select MacOSX26.sdk when Xcode is absent.
if [[ -z "${SDKROOT:-}" ]] && [[ ! -d "/Applications/Xcode.app" ]]; then
    if [[ -d "/Library/Developer/CommandLineTools/SDKs/MacOSX26.sdk" ]]; then
        export SDKROOT="/Library/Developer/CommandLineTools/SDKs/MacOSX26.sdk"
        echo "==> Using $SDKROOT (CommandLineTools without Xcode)"
    fi
fi

swift build -c release --product "$EXECUTABLE"

BIN_PATH="$(swift build -c release --show-bin-path)/$EXECUTABLE"
if [[ ! -f "$BIN_PATH" ]]; then
    echo "ERROR: built binary not found at $BIN_PATH" >&2
    exit 1
fi

echo "==> Assembling $APP_BUNDLE..."
rm -rf "$APP_BUNDLE"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources"

cp "$BIN_PATH" "$APP_BUNDLE/Contents/MacOS/$EXECUTABLE"
chmod +x "$APP_BUNDLE/Contents/MacOS/$EXECUTABLE"

# Copy bundled icon, fonts, and earcon sounds preserving exact subdirectory structure
cp "$ROOT/App/Resources/Jot.icns" "$APP_BUNDLE/Contents/Resources/Jot.icns"
cp -R "$ROOT/App/Resources/Fonts" "$APP_BUNDLE/Contents/Resources/Fonts"
cp -R "$ROOT/App/Resources/Sounds" "$APP_BUNDLE/Contents/Resources/Sounds"

# Render Info.plist substituting build variables from VERSION + git commit count
sed \
    -e "s/\$(DEVELOPMENT_LANGUAGE)/en/g" \
    -e "s/\$(EXECUTABLE_NAME)/$EXECUTABLE/g" \
    -e "s/\$(PRODUCT_BUNDLE_IDENTIFIER)/$BUNDLE_ID/g" \
    -e "s/\$(PRODUCT_NAME)/$APP_NAME/g" \
    -e "s/\$(MARKETING_VERSION)/$VERSION/g" \
    -e "s/\$(CURRENT_PROJECT_VERSION)/$BUILD_NUM/g" \
    "$ROOT/App/Info.plist" > "$APP_BUNDLE/Contents/Info.plist"

echo -n "APPL????" > "$APP_BUNDLE/Contents/PkgInfo"

# Prefer persistent local code-signing identity so macOS TCC permissions
# (Input Monitoring / Accessibility / Mic) survive rebuilds without resetting.
SIGN_ID="${SIGN_IDENTITY:-}"
if [[ -z "$SIGN_ID" ]]; then
    if security find-identity -p codesigning 2>/dev/null | grep -q "Jot AI Mouse Local Signer"; then
        SIGN_ID="Jot AI Mouse Local Signer"
    elif security find-identity -v -p codesigning 2>/dev/null | grep -q "Apple Development"; then
        SIGN_ID="$(security find-identity -v -p codesigning 2>/dev/null | awk -F'"' '/Apple Development/{print $2; exit}')"
    else
        SIGN_ID="-"
    fi
fi

if [[ "$SIGN_ID" == "-" ]]; then
    echo "==> Ad-hoc signing $APP_BUNDLE (run scripts/setup-local-signing.sh for persistent TCC permissions)..."
    codesign --force --deep --sign - --entitlements "$ROOT/App/Jot.entitlements" "$APP_BUNDLE"
else
    echo "==> Signing $APP_BUNDLE with persistent identity: $SIGN_ID..."
    codesign --force --deep --sign "$SIGN_ID" --entitlements "$ROOT/App/Jot.entitlements" "$APP_BUNDLE"
fi

echo "==> Signature designated requirement:"
codesign -d -r- "$APP_BUNDLE" 2>&1 | sed 's/^/    /'

if [[ "$INSTALL_TO_APPS" == true ]]; then
    DEST="/Applications/${APP_NAME}.app"
    echo "==> Installing to $DEST..."
    pkill -x "$EXECUTABLE" 2>/dev/null || true
    sleep 0.4
    rm -rf "$DEST"
    cp -R "$APP_BUNDLE" "$DEST"
    echo "==> Installed $DEST (v$VERSION build $BUILD_NUM)"
fi

echo "==> Done! App bundle ready at:"
echo "    $APP_BUNDLE"
