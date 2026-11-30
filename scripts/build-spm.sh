#!/usr/bin/env bash
# Build and bundle Jot AI Mouse.app purely with SwiftPM + CommandLineTools
# (no full Xcode.app required).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
APP_NAME="Jot AI Mouse"
EXECUTABLE="JotAiMouse"
BUNDLE_ID="com.famousmonsterr.jot-aimouse"
VERSION="1.1.0"
BUILD_NUM="${BUILD_NUM:-1}"
OUT_DIR="$ROOT/build"
APP_BUNDLE="$OUT_DIR/${APP_NAME}.app"

echo "==> Building $EXECUTABLE (release) with SwiftPM..."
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

# Render Info.plist substituting Xcode build variables
sed \
    -e "s/\$(DEVELOPMENT_LANGUAGE)/en/g" \
    -e "s/\$(EXECUTABLE_NAME)/$EXECUTABLE/g" \
    -e "s/\$(PRODUCT_BUNDLE_IDENTIFIER)/$BUNDLE_ID/g" \
    -e "s/\$(PRODUCT_NAME)/$APP_NAME/g" \
    -e "s/\$(MARKETING_VERSION)/$VERSION/g" \
    -e "s/\$(CURRENT_PROJECT_VERSION)/$BUILD_NUM/g" \
    "$ROOT/App/Info.plist" > "$APP_BUNDLE/Contents/Info.plist"

echo -n "APPL????" > "$APP_BUNDLE/Contents/PkgInfo"

echo "==> Ad-hoc signing $APP_BUNDLE..."
codesign --force --deep --sign - --entitlements "$ROOT/App/Jot.entitlements" "$APP_BUNDLE"

echo "==> Done! App bundle ready at:"
echo "    $APP_BUNDLE"
