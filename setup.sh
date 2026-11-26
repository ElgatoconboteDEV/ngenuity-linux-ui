#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"

if [[ $# -ne 3 ]]; then
    echo "Usage:"
    echo "  bash setup.sh ORIGINAL_APP_OR_INSTALLER BACKEND_DIR DEVICE_ID"
    exit 1
fi

ORIGINAL="$(realpath "$1")"
BACKEND="$(realpath "$2")"
IDENTITY="${3,,}"

[[ "$IDENTITY" =~ ^[0-9a-f]{24}$ ]] || {
    echo "Invalid device identity"
    exit 1
}

test -x "$BACKEND/.venv/bin/ngenuity"
test -x "$BACKEND/.venv/bin/python"

command -v dotnet >/dev/null

dotnet --list-sdks | grep '^10\.' >/dev/null || {
    echo ".NET 10 SDK required"
    exit 1
}

mkdir -p app

if [[ -d "$ORIGINAL" ]]; then

    test -f "$ORIGINAL/NGENUITY.dll"

    if [[ "$ORIGINAL" != "$ROOT/app" ]]; then
        cp -aL "$ORIGINAL"/. app/
    fi

else

    python3 - "$ORIGINAL" <<'PY'
import sys
import zipfile
import shutil
from pathlib import Path

prefix = "lib/app/"
root = Path("app").resolve()

with zipfile.ZipFile(sys.argv[1]) as archive:

    files = [
        item for item in archive.infolist()
        if item.filename.startswith(prefix)
        and not item.is_dir()
    ]

    assert files, "Unsupported installer format"

    for item in files:

        name = item.filename[len(prefix):]
        target = (root / name).resolve()

        if not target.is_relative_to(root):
            raise RuntimeError("Unsafe archive path")

        target.parent.mkdir(
            parents=True,
            exist_ok=True
        )

        with archive.open(item) as source:
            with target.open("wb") as output:
                shutil.copyfileobj(source, output)

print("[OK] Original application extracted locally")
PY

fi

sha256sum -c original-ui.sha256

dotnet build port-original/LinuxOriginal.csproj \
    -c Release \
    -o port-original/build

python3 - <<'PY'
import shutil
from pathlib import Path

source = Path("app")
output = Path("port-original/build")

for path in source.rglob("*"):

    if not path.is_file():
        continue

    target = output / path.relative_to(source)

    if not target.exists():
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(path, target)

shutil.copy2(
    "port-original/button-map.json",
    output / "button-map.json"
)

print("[OK] Original runtime resources available")
PY

umask 077

{
    printf 'export NG_CLI_ROOT=%q\n' "$BACKEND"
    printf 'export NG_EXPECTED_DEVICE_ID=%q\n' "$IDENTITY"

    if [[ -n "${DOTNET_ROOT:-}" ]]; then
        printf 'export DOTNET_ROOT=%q\n' "$DOTNET_ROOT"
    fi
} > local.env

export NG_EXPECTED_DEVICE_ID="$IDENTITY"

"$BACKEND/.venv/bin/python" -m py_compile port-original/*.py

bash "$ROOT/install-desktop.sh"

echo "[OK] Local installation complete"
echo "Launch HyperX NGENUITY from your application menu"
echo "Or run: bash iniciar-original.sh"
