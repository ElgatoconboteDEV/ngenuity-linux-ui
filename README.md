# HyperX NGENUITY for Linux

NGENUITY Linux UI is an open-source compatibility layer that runs
the original HyperX NGENUITY graphical interface on Linux without
Wine or a Windows virtual machine.

Configure your HyperX Pulsefire Haste 2 Pro mouse on Linux:
RGB lighting, DPI stages, 4000 Hz polling rate, button remapping,
macros, battery monitoring and mouse settings.

The project uses Avalonia, .NET, Harmony and Linux platform adapters
with the existing ngenuity-linux-cli USB/HID backend.

[![Release](https://img.shields.io/github/v/release/ElgatoconboteDEV/ngenuity-linux-ui?include_prereleases)](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/releases)
[![License](https://img.shields.io/github/license/ElgatoconboteDEV/ngenuity-linux-ui)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Linux-blue)
![Status](https://img.shields.io/badge/status-alpha-orange)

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

## Hardware compatibility

| Device | Connection | RGB | DPI | Polling | Buttons | Macros | Battery |
| --- | --- | --- | --- | --- | --- | --- | --- |
| HyperX Pulsefire Haste 2 Pro | Wireless 2.4 GHz | Yes | Yes | 4000 Hz | Yes | Yes | Yes |

Tested USB identifiers:

- Vendor ID: 03f0
- Wireless receiver: 0cbd
- Wired device: 0abd (full GUI support pending)

Tested on Kubuntu with KDE Plasma.

Other HyperX devices and distributions have not yet been validated.

> [!TIP]
> **Help expand HyperX hardware support on Linux!**
>
> If you own other HyperX peripherals and are interested in helping expand hardware compatibility, contributions are welcome!
>
> You can [open a GitHub issue](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/issues/new?template=hardware-compatibility.md) with your device model and testing results, or [submit a pull request](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/pulls) with compatibility improvements, bug fixes or verified hardware support.
>
> Community testing will be essential to expanding support beyond the Pulsefire Haste 2 Pro.
>
> See the [contribution guidelines](CONTRIBUTING.md).

## Screenshots

Original HyperX NGENUITY running on Kubuntu / KDE Plasma.

<table>
  <tr>
    <td align="center" width="50%">
      <b>Device overview</b><br>
      <a href="docs/screenshots/home.png">
        <img src="docs/screenshots/home.png" width="100%" alt="HyperX NGENUITY on Linux">
      </a>
    </td>
    <td align="center" width="50%">
      <b>Sensor &amp; DPI</b><br>
      <a href="docs/screenshots/sensor-dpi.png">
        <img src="docs/screenshots/sensor-dpi.png" width="100%" alt="Pulsefire Haste 2 Pro DPI settings">
      </a>
    </td>
  </tr>
  <tr>
    <td align="center">
      <b>Button remapping</b><br>
      <a href="docs/screenshots/button-remapping.png">
        <img src="docs/screenshots/button-remapping.png" width="100%" alt="HyperX button remapping on Linux">
      </a>
    </td>
    <td align="center">
      <b>Linux mouse settings</b><br>
      <a href="docs/screenshots/linux-mouse-settings.png">
        <img src="docs/screenshots/linux-mouse-settings.png" width="100%" alt="KDE mouse integration">
      </a>
    </td>
  </tr>
  <tr>
    <td align="center">
      <b>Device manager</b><br>
      <a href="docs/screenshots/device-manager.png">
        <img src="docs/screenshots/device-manager.png" width="100%" alt="Mouse and receiver firmware information">
      </a>
    </td>
    <td align="center">
      <b>Profile management interface</b><br>
      <a href="docs/screenshots/profiles.png">
        <img src="docs/screenshots/profiles.png" width="100%" alt="Original NGENUITY profiles on Linux">
      </a>
    </td>
  </tr>
</table>

*Click any screenshot to view it at full resolution.*

Automatic game linking has not yet been fully validated.

*Actual screenshots of the compatibility port. Original graphical
resources are imported locally from user-provided NGENUITY files.
All third-party rights are retained.*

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

## Quick start

Clone the repository:

    git clone https://github.com/ElgatoconboteDEV/ngenuity-linux-ui.git
    cd ngenuity-linux-ui

Install the .NET 10 SDK and the upstream ngenuity-linux-cli backend.

Obtain the compatible original NGENUITY installer from HyperX.

Follow the installation and device-permission instructions below.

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

### Application menu integration

The installer automatically creates a desktop launcher and
an application icon using the Linux XDG desktop standard.

After installation, search for **HyperX NGENUITY** in your
desktop environment's application menu.

To reinstall the launcher without rebuilding the application:

    bash install-desktop.sh

No administrator privileges are required.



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

## Frequently asked questions

### Does HyperX NGENUITY work on Linux?

This unofficial project runs the original NGENUITY interface
through the Linux .NET runtime and Linux hardware adapters.

### Can I configure the HyperX Pulsefire Haste 2 Pro on Linux?

Yes. Wireless RGB effects, DPI, 4000 Hz polling rate, button
assignments, macros and battery monitoring have been tested
on physical hardware.

### Does it require Wine?

No. It runs using .NET and Avalonia on Linux.

### Are the original HyperX files included?

No. Users must obtain the original NGENUITY software separately.
Required proprietary files are extracted locally.

### Are firmware updates supported?

No. Firmware updates are deliberately disabled.

### Does it support Steam Deck, Arch Linux or Fedora?

These environments have not yet been validated.

### Is this an official HyperX product?

No. This is an independent interoperability project.

## Community contributions

Contributions are welcome from both users and developers.

If you own a HyperX peripheral, you can help expand Linux
compatibility by sharing hardware testing results.

- [Report hardware compatibility](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/issues/new?template=hardware-compatibility.md)
- [Report a bug](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/issues/new?template=bug-report.md)
- [Submit a pull request](https://github.com/ElgatoconboteDEV/ngenuity-linux-ui/pulls)
- [Hardware compatibility database](HARDWARE_COMPATIBILITY.md)
- [Contribution guidelines](CONTRIBUTING.md)

Anyone can fork the repository and propose improvements.
All contributions are reviewed by the maintainers before merging.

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
