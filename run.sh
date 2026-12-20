#!/bin/sh
# 启动 PCL（Avalonia 版）：首次会构建，之后直接运行。
set -e
cd "$(dirname "$0")"
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
if [ ! -x PCL.Neo/bin/Debug/net10.0/PCL.Neo ]; then
  dotnet build PCL.Neo/PCL.Neo.csproj -c Debug
fi
exec ./PCL.Neo/bin/Debug/net10.0/PCL.Neo "$@"
