#!/usr/bin/env bash
set -euo pipefail
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/xcode-environment.sh"
output_dir="$1"
mkdir -p "$output_dir"
for architecture in arm64 x86_64; do
    xcrun clang++ -std=c++17 -O3 -DNDEBUG -DFAST_COMPILE -DSANITIZED_PR \
        -arch "$architecture" -mmacosx-version-min=13.0 \
        -Wno-deprecated -Wno-invalid-offsetof -Wno-dangling-else \
        -fPIC -c Native/EchoPoisson.cpp -o "$output_dir/poisson-$architecture.o"
    xcrun clang++ -std=c++17 -arch "$architecture" -mmacosx-version-min=13.0 \
        Native/PoissonMain.cpp "$output_dir/poisson-$architecture.o" -o "$output_dir/echo-poisson-$architecture"
    xcrun clang++ -dynamiclib -arch "$architecture" -mmacosx-version-min=13.0 \
        "$output_dir/poisson-$architecture.o" -o "$output_dir/libEchoPoisson-$architecture.dylib"
done
xcrun lipo -create "$output_dir/echo-poisson-arm64" "$output_dir/echo-poisson-x86_64" -output "$output_dir/echo-poisson"

xcrun lipo -create "$output_dir/libEchoPoisson-arm64.dylib" "$output_dir/libEchoPoisson-x86_64.dylib" -output "$output_dir/libEchoPoisson.dylib"
