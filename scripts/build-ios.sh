#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
if ! command -v xcodegen >/dev/null; then
    echo 'Install XcodeGen (brew install xcodegen) before building Echo iOS.' >&2
    exit 1
fi
bash "$repo_dir/scripts/build-mobile-engine.sh"
sips -z 1024 1024 "$repo_dir/assets/echo-icon.png" --out "$repo_dir/source/ios/Assets.xcassets/AppIcon.appiconset/Echo.png" >/dev/null
xcodegen generate --spec "$repo_dir/source/ios/project.yml"
xcodebuild -project "$repo_dir/source/ios/EchoMobile.xcodeproj" -scheme EchoMobile \
    -destination 'generic/platform=iOS Simulator' \
    -derivedDataPath "$repo_dir/source/ios/.derivedData" CODE_SIGNING_ALLOWED=NO build
