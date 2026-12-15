#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
output_dir="$1"
mkdir -p "$output_dir"
xcrun clang -O2 -Wall -Wextra -Werror -fobjc-arc -dynamiclib -arch arm64 -arch x86_64 \
    -mmacosx-version-min=13.3 -framework Foundation -framework IOKit \
    -Wl,-install_name,@rpath/libEchoPower.dylib \
    Native/PowerBridge.m -o "$output_dir/libEchoPower.dylib"
