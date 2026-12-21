#!/bin/bash
set -eu
cd "$(dirname "$0")"
export PATH="/usr/local/share/dotnet:/opt/homebrew/bin:/usr/local/bin:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
if ! command -v dotnet >/dev/null; then
    echo '请安装 .NET 10 SDK · https://dotnet.microsoft.com/download/dotnet/10.0'
    exit 1
fi
exec dotnet run --project Shudu.csproj -c Release -- "$@"
