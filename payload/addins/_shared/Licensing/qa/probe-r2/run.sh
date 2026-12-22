#!/bin/zsh
cd "$(dirname "$0")"
~/.dotnet/dotnet test Probe.csproj --logger "console;verbosity=detailed" 2>&1 | grep -E "[QN][0-9]|Passed!|Failed|error"
