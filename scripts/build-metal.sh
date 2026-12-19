#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
output_dir="$1"
library="$2"
shift 2
mkdir -p "$output_dir"
for architecture in arm64 x86_64; do
    xcrun swiftc -O -emit-library -module-cache-path "$output_dir/module-cache" \
        -target "$architecture-apple-macos13.0" \
        "$@" \
        -o "$output_dir/${library}-$architecture.dylib"
done
xcrun lipo -create "$output_dir/${library}-arm64.dylib" \
    "$output_dir/${library}-x86_64.dylib" -output "$output_dir/${library}.dylib"
