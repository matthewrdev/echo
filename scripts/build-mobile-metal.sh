#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
work="$repo_dir/source/ios/Build/Metal"
output="$repo_dir/source/ios/Frameworks/EchoMetal.xcframework"
mkdir -p "$work" "$(dirname "$output")"
for rid in ios-arm64 iossimulator-arm64 iossimulator-x64; do
    case "$rid" in
        ios-arm64) sdk=iphoneos; target=arm64-apple-ios17.0 ;;
        iossimulator-arm64) sdk=iphonesimulator; target=arm64-apple-ios17.0-simulator ;;
        iossimulator-x64) sdk=iphonesimulator; target=x86_64-apple-ios17.0-simulator ;;
    esac
    mkdir -p "$work/$rid"
    xcrun --sdk "$sdk" swiftc -O -emit-library -module-name EchoMetal \
        -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" -target "$target" \
        -module-cache-path "$work/module-cache" \
        "$repo_dir"/source/engine/Echo.Compute.Metal/Native/*.swift \
        "$repo_dir"/source/engine/Echo.Depth.Metal/Native/*.swift \
        -Xlinker -install_name -Xlinker @rpath/EchoMetal.framework/EchoMetal \
        -o "$work/$rid/EchoMetal"
done
for platform in ios iossimulator; do
    framework="$work/$platform/EchoMetal.framework"
    mkdir -p "$framework"
    if [[ "$platform" == iossimulator ]]; then
        xcrun lipo -create "$work/iossimulator-arm64/EchoMetal" "$work/iossimulator-x64/EchoMetal" -output "$framework/EchoMetal"
        supported_platform=iPhoneSimulator
    else
        cp "$work/ios-arm64/EchoMetal" "$framework/EchoMetal"
        supported_platform=iPhoneOS
    fi
    cat > "$framework/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>EchoMetal</string>
<key>CFBundleIdentifier</key><string>com.alphaoutdoors.echo.metal</string>
<key>CFBundleExecutable</key><string>EchoMetal</string>
<key>CFBundlePackageType</key><string>FMWK</string>
<key>CFBundleVersion</key><string>1</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>MinimumOSVersion</key><string>17.0</string>
<key>CFBundleSupportedPlatforms</key><array><string>$supported_platform</string></array>
</dict></plist>
PLIST
done
# Only replace generated framework output.
rm -rf "$output"
xcodebuild -create-xcframework -framework "$work/ios/EchoMetal.framework" \
    -framework "$work/iossimulator/EchoMetal.framework" -output "$output"
