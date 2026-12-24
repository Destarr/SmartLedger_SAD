#!/bin/sh
set -eu
root=$(cd "$(dirname "$0")/.." && pwd)
if [ -x "$root/.dotnet/dotnet" ]; then
  export DOTNET_ROOT="$root/.dotnet"
  export PATH="$DOTNET_ROOT:$PATH"
  export DOTNET_CLI_HOME="$root/.cli"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
exec dotnet "$@"
