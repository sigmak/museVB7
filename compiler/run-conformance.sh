#!/usr/bin/env bash
# Roadmap phase 2 acceptance check: build the compiler, run the
# conformance harness (VB6 snippets compiled + executed + compared)
# and the 10-sample project harness.
set -euo pipefail
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH"
export DOTNET_SYSTEM_NET_DISABLEIPV6=true

dotnet build VB7.slnx -c Release
dotnet tests/VB7.Conformance/bin/Release/net10.0/VB7.Conformance.dll
dotnet tests/VB7.Samples/bin/Release/net10.0/VB7.Samples.dll
