import argparse
from battery_telemetry import read_telemetry
import json
import runpy
import time

from pathlib import Path

from ngenuity_linux_cli.device import UniversalDevice
from ngenuity_linux_cli.protocol import (
    Command,
    parse_battery,
    parse_device_info,
)

sensor = runpy.run_path(
    str(Path(__file__).with_name("sensor-bridge.py"))
)


def firmware_info(report, identity):
    # Original: UniversalDevice::update_device_information (0x1001aae58)
    # -> build_fb_device_information (0x10021ed08) -> DeviceInformation::create.
    if len(report) != 64 or report[:2] != b"\x11\x01":
        raise ValueError("Respuesta de identidad invalida")
    if report[2:14].hex() != str(identity):
        raise ValueError("Identidad de firmware inesperada")
    def u16(offset):
        return int.from_bytes(report[offset:offset+2], "little")
    if u16(0x23) != 0x03F0:
        raise ValueError("Fabricante de firmware inesperado")
    primary_pid = u16(0x29)
    secondary_pid = u16(0x2D)
    working_state = report[0x31]
    if (primary_pid, secondary_pid) != (0x0CBD, 0x0ABD):
        raise ValueError("PID primario/secundario inesperado")
    if working_state not in (0, 1):
        raise ValueError("Estado HID principal desconocido")
    return {
        "primary_pid": primary_pid,
        "secondary_pid": secondary_pid,
        "primary_version": u16(0x2B),
        "secondary_version": u16(0x2F),
        "working_state": working_state,
    }


def battery_state(device):

    device.flush()

    report = device.query(Command.BATTERY)

    if len(report) < 11:
        raise RuntimeError("Respuesta de bateria incompleta")

    battery = parse_battery(report)

    threshold = report[10]

    if not 5 <= threshold <= 25:
        raise RuntimeError(
            f"Umbral de bateria inesperado: {threshold}"
        )

    return {
        "level": battery.level,
        "charging": battery.charge.value,
        "temperature_c": battery.temperature_c,
        "voltage_mv": battery.voltage_mv,
        "threshold": threshold,
        "threshold_verified": True,
    }


def set_threshold(device, expected, desired):

    if not 5 <= desired <= 25:
        raise ValueError("Umbral fuera de rango")

    current = battery_state(device)

    if current["threshold"] != expected:
        raise RuntimeError(
            "El umbral ha cambiado externamente"
        )

    if current["threshold"] == desired:

        return {
            **current,
            "written": False,
        }

    device.flush()

    device.set_battery_alert(
        desired,
        save=False
    )

    for delay in (0.3, 0.6, 1.2):

        time.sleep(delay)

        actual = battery_state(device)

        if actual["threshold"] == desired:

            return {
                **actual,
                "written": True,
                "acknowledged": True,
            }

    raise RuntimeError(
        "El umbral leido no coincide con el solicitado"
    )


def main():

    parser = argparse.ArgumentParser()

    parser.add_argument(
        "operation",
        choices=("read", "battery-alert", "telemetry")
    )

    parser.add_argument("--expected-path")
    parser.add_argument("--expected", type=int)
    parser.add_argument("--value", type=int)

    args = parser.parse_args()

    connection = sensor["discover"]()

    if connection["transport"] != "wireless":
        raise RuntimeError(
            "Configuracion de bateria requiere conexion inalambrica"
        )

    if args.expected_path and (
        connection["path"] != args.expected_path
    ):
        raise RuntimeError("La interfaz HID ha cambiado")

    with UniversalDevice.open(
        Path(connection["path"])
    ) as device:

        identity_report = device.query(Command.DEVICE_INFO)
        identity = parse_device_info(identity_report).device_id

        if identity != sensor["DEVICE_ID"]:
            raise RuntimeError("Identidad inesperada")

        if args.operation == "telemetry":
            result = read_telemetry(device, identity)
            firmware = None
            try:
                firmware = firmware_info(identity_report, identity)
            except ValueError as error:
                print("[FIRMWARE NO DISPONIBLE] " + str(error), file=__import__("sys").stderr)

            print(json.dumps({
                **connection,
                **result,
                "firmware": firmware,
            }))
            return

        if not device.is_awake():
            raise RuntimeError("Raton desconectado")

        if args.operation == "read":

            result = battery_state(device)

        else:

            result = set_threshold(
                device,
                args.expected,
                args.value
            )

        print(json.dumps({
            **connection,
            "device_id": identity,
            **result,
        }))


if __name__ == "__main__":
    main()
