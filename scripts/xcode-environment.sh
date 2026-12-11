#!/usr/bin/env bash
# Source before invoking Apple tools. Keep selection local to this build.
if [[ "$(uname -s)" != "Darwin" ]]; then
    return 0
fi

echo_select_xcode() {
    local developer_dir version major candidate
    developer_dir="${DEVELOPER_DIR:-$(xcode-select -p 2>/dev/null || true)}"
    version="$(DEVELOPER_DIR="$developer_dir" /usr/bin/xcodebuild -version 2>/dev/null || true)"
    version="$(printf '%s\n' "$version" | sed -n 's/^Xcode //p')"
    major="${version%%.*}"
    if [[ "$major" =~ ^[0-9]+$ ]] && (( major >= 27 )); then
        export DEVELOPER_DIR="$developer_dir"
        return 0
    fi

    # Respect an explicit override, including when it names an unsupported Xcode.
    if [[ -z "${DEVELOPER_DIR:-}" ]]; then
        for candidate in /Applications/Xcode*.app/Contents/Developer; do
            version="$(DEVELOPER_DIR="$candidate" /usr/bin/xcodebuild -version 2>/dev/null || true)"
            version="$(printf '%s\n' "$version" | sed -n 's/^Xcode //p')"
            major="${version%%.*}"
            if [[ "$major" =~ ^[0-9]+$ ]] && (( major >= 27 )); then
                export DEVELOPER_DIR="$candidate"
                return 0
            fi
        done
    fi

    echo 'Echo requires Xcode 27 or later. Set DEVELOPER_DIR to its Contents/Developer directory.' >&2
    return 1
}

echo_select_xcode || exit 1
unset -f echo_select_xcode
