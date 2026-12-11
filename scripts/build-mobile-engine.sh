#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
project="$repo_dir/source/engine/Echo.Mobile.Native/Echo.Mobile.Native.csproj"
work="$repo_dir/source/ios/Build/Engine"
output="$repo_dir/source/ios/Frameworks/EchoMobileEngine.xcframework"
mkdir -p "$work" "$(dirname "$output")"
bash "$repo_dir/scripts/build-mobile-metal.sh"
bash "$repo_dir/scripts/build-mobile-poisson.sh"
for rid in ios-arm64 iossimulator-arm64 iossimulator-x64; do
    dotnet publish "$project" -c Release -r "$rid" --source https://api.nuget.org/v3/index.json
done
for platform in ios iossimulator; do
    framework="$work/$platform/EchoMobileEngine.framework"
    mkdir -p "$framework/Headers" "$framework/Modules"
    binary="$repo_dir/source/engine/Echo.Mobile.Native/bin/Release/net11.0/$platform-arm64/publish/libEcho.Mobile.Native.dylib"
    if [[ "$platform" == iossimulator ]]; then
        xcrun lipo -create "$binary" "$repo_dir/source/engine/Echo.Mobile.Native/bin/Release/net11.0/iossimulator-x64/publish/libEcho.Mobile.Native.dylib" -output "$framework/EchoMobileEngine"
        supported_platform="iPhoneSimulator"
    else
        cp "$binary" "$framework/EchoMobileEngine"
        supported_platform="iPhoneOS"
    fi
    xcrun install_name_tool -id @rpath/EchoMobileEngine.framework/EchoMobileEngine "$framework/EchoMobileEngine"
    cp "$repo_dir/source/ios/Native/EchoMobileEngine.h" "$framework/Headers/EchoMobileEngine.h"
    cat > "$framework/Modules/module.modulemap" <<'MODULE'
framework module EchoMobileEngine {
    umbrella header "EchoMobileEngine.h"
    export *
}
MODULE
    cat > "$framework/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>EchoMobileEngine</string>
<key>CFBundleIdentifier</key><string>com.alphaoutdoors.echo.engine</string>
<key>CFBundleExecutable</key><string>EchoMobileEngine</string>
<key>CFBundlePackageType</key><string>FMWK</string>
<key>CFBundleVersion</key><string>1</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>MinimumOSVersion</key><string>17.0</string>
<key>CFBundleSupportedPlatforms</key><array><string>$supported_platform</string></array>
</dict></plist>
PLIST
done
# Replace only the generated framework output. Originals and project data are never touched.
rm -rf "$output"
xcodebuild -create-xcframework -framework "$work/ios/EchoMobileEngine.framework" \
    -framework "$work/iossimulator/EchoMobileEngine.framework" -output "$output"

skia_root="${NUGET_PACKAGES:-$HOME/.nuget/packages}/skiasharp.nativeassets.ios/3.119.2/runtimes"
for platform in ios iossimulator; do
    framework="$work/$platform/libSkiaSharp.framework"
    mkdir -p "$framework"
    cp "$skia_root/$platform/native/libSkiaSharp.framework/Info.plist" "$framework/Info.plist"
    if [[ "$platform" == ios ]]; then
        xcrun lipo "$skia_root/$platform/native/libSkiaSharp.framework/libSkiaSharp" -thin arm64 -output "$framework/libSkiaSharp"
    else
        cp "$skia_root/$platform/native/libSkiaSharp.framework/libSkiaSharp" "$framework/libSkiaSharp"
    fi
done
skia_output="$repo_dir/source/ios/Frameworks/libSkiaSharp.xcframework"
rm -rf "$skia_output"
xcodebuild -create-xcframework -framework "$work/ios/libSkiaSharp.framework" \
    -framework "$work/iossimulator/libSkiaSharp.framework" -output "$skia_output"
