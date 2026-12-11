#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
output_dir="$1"
mkdir -p "$output_dir"
xcrun clang -O3 -Wall -Wextra -Werror -dynamiclib -arch arm64 -arch x86_64 \
    -mmacosx-version-min=13.3 -framework Accelerate \
    -Wl,-install_name,@rpath/libEchoAccelerate.dylib \
    Native/AccelerateBridge.c -o "$output_dir/libEchoAccelerate.dylib"
