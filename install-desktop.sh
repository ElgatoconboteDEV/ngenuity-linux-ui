#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"

test -f "$ROOT/iniciar-original.sh"

python3 - "$ROOT" <<'PY'
import os
import sys
from pathlib import Path

root = Path(sys.argv[1]).resolve()

data = Path(
    os.environ.get("XDG_DATA_HOME")
    or Path.home() / ".local/share"
)

if not data.is_absolute():
    data = Path.home() / ".local/share"

applications = data / "applications"
icons = data / "icons/hicolor/scalable/apps"

applications.mkdir(parents=True, exist_ok=True)
icons.mkdir(parents=True, exist_ok=True)

icon = icons / "ngenuity-linux.svg"

icon.write_text("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 128 128">
  <rect width="128" height="128" rx="24" fill="#151515"/>
  <path d="M30 30H48L80 76V30H98V98H80L48 52V98H30Z" fill="#ffffff"/>
  <rect x="30" y="108" width="68" height="5" rx="2" fill="#ed1c24"/>
</svg>
""")

def desktop_quote(value):
    value = str(value).replace("\\", "\\\\")
    for char in ('"', '$', chr(96)):
        value = value.replace(char, "\\" + char)
    value = value.replace("%", "%%")
    return '"' + value.replace("\\", "\\\\") + '"'

launcher = desktop_quote(root / "iniciar-original.sh")

desktop = applications / "ngenuity-linux.desktop"

desktop.write_text(f"""[Desktop Entry]
Version=1.0
Type=Application
Name=HyperX NGENUITY
GenericName=Gaming Peripheral Configuration
Comment=Configure HyperX devices on Linux
Exec=/usr/bin/bash {launcher}
Icon=ngenuity-linux
Terminal=false
Categories=Settings;HardwareSettings;Utility;
Keywords=HyperX;NGENUITY;RGB;DPI;Mouse;Gaming;
StartupNotify=true
X-NGENUITY-Linux-Port=true
""")

desktop.chmod(0o644)
icon.chmod(0o644)

print("[OK] Desktop launcher:", desktop)
print("[OK] Application icon:", icon)
PY

if command -v kbuildsycoca6 >/dev/null 2>&1; then
    kbuildsycoca6 --noincremental >/dev/null 2>&1 || true
fi

echo "[OK] NGENUITY is available in the application menu"
