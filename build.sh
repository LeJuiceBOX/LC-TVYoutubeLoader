#!/usr/bin/env bash
cd "$(dirname "${BASH_SOURCE[0]}")" || exit 1

# Microsoft's install script puts dotnet here without adding it to PATH.
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
fi

if ! command -v dotnet >/dev/null 2>&1; then
    echo "Install the .NET SDK first: https://dotnet.microsoft.com/download" >&2
    exit 1
fi

if ! dotnet build -c Release; then
    echo >&2
    echo "The build failed. The errors are above." >&2
    exit 1
fi

echo
echo "Done. Import this in r2modman or upload it to Thunderstore: $PWD/dist/Phrawgs_TV_Loader.zip"
