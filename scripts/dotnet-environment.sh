#!/usr/bin/env bash
# Sourced by launchers after repo_dir is set.
dotnet_executable=""
for candidate in "${DOTNET_ROOT:-}/dotnet" "$(command -v dotnet || true)" \
    "$HOME/.dotnet/dotnet" /usr/local/share/dotnet/dotnet /opt/homebrew/opt/dotnet/libexec/dotnet; do
    if [[ -x "$candidate" ]] && sdk_version="$(cd "$repo_dir" && "$candidate" --version 2>/dev/null)"; then
        dotnet_executable="$(python3 -c 'import os, sys; print(os.path.realpath(sys.argv[1]))' "$candidate")"
        break
    fi
done
if [[ -z "$dotnet_executable" ]]; then
    echo "Echo requires the .NET SDK specified in $repo_dir/global.json." >&2
    echo 'Install that SDK in ~/.dotnet or set DOTNET_ROOT to a compatible installation.' >&2
    exit 1
fi

# Framework-dependent apphosts need the selected runtime even when the
# shell defaults to an older .NET installation.
export DOTNET_ROOT="$(dirname "$dotnet_executable")"
export PATH="$DOTNET_ROOT:$PATH"
case "$(uname -m)" in
    arm64) export DOTNET_ROOT_ARM64="$DOTNET_ROOT" ;;
    x86_64) export DOTNET_ROOT_X64="$DOTNET_ROOT" ;;
esac
