#!/usr/bin/env bash
set -euo pipefail
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
cd "$repo_dir"
dotnet build Echo.slnx -c Release --nologo -m:1
dotnet tests/Echo.Tests/bin/Release/net11.0/Echo.Tests.dll
if [[ "$(uname -s)" == "Darwin" ]]; then
  ECHO_TEST_CLI="$repo_dir/source/engine/Echo.Cli/bin/Release/net11.0/echo" ECHO_TEST_FIXTURES="$repo_dir/tests/Echo.Tests/bin/Release/net11.0/Echo.Tests" swift test --package-path source/shared
  swift build --package-path source/macos -c release
  swift test --package-path source/macos
fi
