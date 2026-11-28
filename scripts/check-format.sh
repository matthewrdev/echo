#!/usr/bin/env bash
set -euo pipefail
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
cd "$repo_dir"
dotnet format whitespace Echo.slnx --no-restore --verify-no-changes
dotnet run --project source/tools/Echo.CodeStyle --no-restore -- "$repo_dir"
xcrun swift-format lint --strict --recursive source/macos/Sources source/macos/Tests source/shared/Sources source/shared/Tests source/ios/Sources source/ios/Tests source/engine/Echo.Compute.Metal/Native source/engine/Echo.Depth.Metal/Native source/engine/Echo.Texturing.Metal/Native source/tools/MetalDepthPrototype
