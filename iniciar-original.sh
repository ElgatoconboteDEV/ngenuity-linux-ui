#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"

if [[ -f "$ROOT/local.env" ]]; then
    source "$ROOT/local.env"
fi

: "${NG_CLI_ROOT:?Configure NG_CLI_ROOT using setup.sh}"
: "${NG_EXPECTED_DEVICE_ID:?Configure device identity using setup.sh}"

if [[ -n "${DOTNET_ROOT:-}" ]]; then
    export DOTNET_ROOT
    export PATH="$DOTNET_ROOT:$PATH"
fi

export DOTNET_ROLL_FORWARD=Major

export NG_CLI_ROOT
export NG_EXPECTED_DEVICE_ID
export NG_CLI="$NG_CLI_ROOT/.venv/bin/ngenuity"

export NG_LIVE_RGB="$ROOT/port-original/live-rgb.py"
export NG_SENSOR_BRIDGE="$ROOT/port-original/sensor-bridge.py"
export NG_BUTTON_BRIDGE="$ROOT/port-original/button-bridge.py"

test -x "$NG_CLI"
test -f "$ROOT/port-original/build/LinuxOriginal.dll"

unset PYTHONPATH

cd "$ROOT/port-original/build"

dotnet LinuxOriginal.dll "$@" 2>&1 |
    tee "$ROOT/port-original/ejecucion.log"
