# NGENUITY Linux UI

An unofficial Linux compatibility port of the original HyperX NGENUITY
desktop interface, powered by the existing ngenuity-linux-cli backend.

The project runs the original Avalonia interface and replaces
platform-specific services with Linux adapters.

No Wine or Windows virtual machine is required.

> [!IMPORTANT]
> **Original HyperX NGENUITY software required.**
>
> This repository contains Linux compatibility code. It does not
> distribute the original HyperX NGENUITY application, proprietary
> binaries, firmware or graphical assets.
>
> Users must obtain the original software from HyperX and comply
> with its applicable license terms. Required components are
> extracted locally on the user's computer.
>
> This is an independent interoperability project. It is not
> affiliated with, sponsored by or endorsed by HyperX or HP.

## Development status

Early alpha. Hardware-tested on a HyperX Pulsefire Haste 2 Pro
connected through its wireless receiver, using KDE Plasma.

| Feature | Status |
| --- | --- |
| Original graphical interface | Tested |
| DPI adjustment and stage management | Tested |
| Polling rate up to 4000 Hz | Tested |
| Motion Sync and Angle Snap | Tested |
| Lift-off distance | Physical behavior tested |
| Button remapping | Tested |
| Macro recording and assignment | Tested |
| Live RGB effects | Tested |
| Live RGB brightness | Tested |
| Battery monitoring and low-battery threshold | Tested |
| Mouse and receiver firmware information | Tested |
| KDE mouse properties | Tested |
| Language and theme settings | Tested |
| XDG automatic startup | Implemented |
| Firmware updates | Disabled |

## Architecture

    Original NGENUITY / Avalonia interface
                    |
          Linux compatibility adapters
                    |
        Python protocol bridges and CLI
                    |
          ngenuity-linux-cli backend
                    |
               USB / HID

The upstream backend is used without modifications.

## Requirements

- Linux desktop, currently tested on KDE Plasma.
- .NET 10 SDK.
- Python and an installed ngenuity-linux-cli virtual environment.
- A compatible original NGENUITY installer or extracted application.
- Appropriate HID device permissions.

## Backend

Install the backend following its upstream documentation:

https://github.com/PMarinov1994/ngenuity-linux-cli

The backend directory must contain its `.venv/bin/ngenuity`
and `.venv/bin/python` executables.

## Installation

Use the original application version matching `original-ui.sha256`.

Obtain your device identity with the backend:

    /path/to/backend/.venv/bin/ngenuity -d pulsefire-haste-2-pro status

Then build the compatibility port:

    bash setup.sh /path/to/original-installer.exe /path/to/backend DEVICE_ID

An already extracted original application directory is also accepted.

Start the application:

    bash iniciar-original.sh

The installer does not distribute the proprietary original binaries.
They are extracted locally from a user-provided installer.

## Device permissions

Follow the upstream backend's udev instructions.

An additional KDE/libinput keyboard-classification rule is supplied for
the Haste 2 Pro wireless receiver:

    sudo install -m 0644 port-original/udev/99-ngenuity-haste2pro-keyboard.rules /etc/udev/rules.d/
    sudo udevadm control --reload-rules

Reconnect the receiver after installing the rule.

## Current limitations

- Only one device of the tested model is supported by the current port.
- Full wired-mode support is not yet validated.
- Hardware RGB presets and onboard effect storage are not implemented.
- Brightness control for the autonomous factory animation is unverified.
- Lift-off distance readback is unreliable.
- Multi-layer RGB composition is not implemented.
- Firmware updates and original software updates are disabled.
- Sleep, reconnection and multi-device support require further work.
- A clean installation on a second computer has not yet been validated.

## Credits

- PMarinov1994: ngenuity-linux-cli and its hardware protocol backend.
- HyperX / HP: original NGENUITY application and device firmware.
- Avalonia and Harmony: cross-platform interface and runtime adaptation.

This is an independent interoperability project. It is not affiliated
with or endorsed by HyperX or HP.

The original NGENUITY binaries, trademarks, graphical resources and
third-party dependencies retain their respective ownership and licenses.

## License

The original compatibility code in this repository is licensed
under the MIT License.

This license does not apply to the original HyperX NGENUITY
application, proprietary components or third-party dependencies.

See [LICENSE](LICENSE) and [NOTICE.md](NOTICE.md).
