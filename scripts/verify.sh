#!/usr/bin/env bash
set -euo pipefail
export PATH="$HOME/.dotnet:$PATH" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
cd "$(dirname "$0")/.."
dotnet build -warnaserror
dotnet test --no-build
