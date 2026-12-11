#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
work="$repo_dir/source/ios/Build/Poisson"
for rid in ios-arm64 iossimulator-arm64 iossimulator-x64; do
    case "$rid" in
        ios-arm64) sdk=iphoneos; target=arm64-apple-ios17.0 ;;
        iossimulator-arm64) sdk=iphonesimulator; target=arm64-apple-ios17.0-simulator ;;
        iossimulator-x64) sdk=iphonesimulator; target=x86_64-apple-ios17.0-simulator ;;
    esac
    mkdir -p "$work/$rid"
    xcrun --sdk "$sdk" clang++ -std=c++17 -O3 -DNDEBUG -DFAST_COMPILE -DSANITIZED_PR \
        -target "$target" -isysroot "$(xcrun --sdk "$sdk" --show-sdk-path)" \
        -Wno-deprecated -Wno-invalid-offsetof -Wno-dangling-else -fPIC \
        -c "$repo_dir/source/engine/Echo.SurfaceCompletion/Native/EchoPoisson.cpp" -o "$work/$rid/EchoPoisson.o"
    xcrun ar rcs "$work/$rid/libEchoPoisson.a" "$work/$rid/EchoPoisson.o"
done
