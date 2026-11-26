import argparse
import json
import time

from pathlib import Path
from stage_count import change_stage_count
from dataclasses import replace

from ngenuity_linux_cli.device import UniversalDevice
from ngenuity_linux_cli.protocol import LiftOff

DEVICE_ID = __import__("os").environ["NG_EXPECTED_DEVICE_ID"]

TRANSPORTS = {
    0x0CBD: (bytes.fromhex("06 00 ff"), "wireless", 4000),
    0x0ABD: (bytes.fromhex("06 13 ff"), "wired", 1000),
}


def discover():
    found = []

    for entry in Path("/sys/bus/hid/devices").glob("*:03F0:*"):

        pid = int(entry.name.split(":")[2].split(".")[0], 16)

        if pid not in TRANSPORTS:
            continue

        prefix, transport, max_hz = TRANSPORTS[pid]

        descriptor = (entry / "report_descriptor").read_bytes()

        if not descriptor.startswith(prefix):
            continue

        for node in (entry / "hidraw").glob("hidraw*"):
            found.append({
                "path": str(Path("/dev") / node.name),
                "pid": pid,
                "transport": transport,
                "max_hz": max_hz,
            })

    if len(found) != 1:
        raise RuntimeError(
            f"Se esperaba una interfaz Haste 2 Pro: {found}"
        )

    return found[0]


def sensor_state(settings):
    return {
        "angle_snap": settings.angle_snap,
        "angle_tune": settings.angle_tune,
        "angle_tune_enable": settings.angle_tune_enable,
        "motion_sync": settings.motion_sync,
        "lift_off_reported": settings.lift_off.value,
    }


def matches_readable_fields(actual, target):

    return (
        actual.angle_snap == target.angle_snap
        and actual.angle_tune == target.angle_tune
        and actual.angle_tune_enable == target.angle_tune_enable
        and actual.motion_sync == target.motion_sync
    )


def change_sensor(device, field, value, known_lift_off):

    current = device.sensor(0)

    if field == "lift_off":

        if value not in (0, 2):
            raise ValueError("Lift-off no valido")

        target = replace(
            current,
            lift_off=LiftOff(value)
        )

    elif field in ("motion_sync", "angle_snap"):

        if value not in (0, 1):
            raise ValueError("Estado no valido")

        if known_lift_off not in (0, 2):
            raise RuntimeError(
                "Selecciona primero la distancia lift-off"
            )

        target = replace(
            current,
            lift_off=LiftOff(known_lift_off),
            **{field: value}
        )

    else:
        raise ValueError("Campo no permitido")

    # Una sola escritura. Sin perfil permanente.
    device.set_sensor(target, 0)

    for delay in (0.3, 0.6, 1.2, 2.0):

        time.sleep(delay)

        actual = device.sensor(0)

        if matches_readable_fields(actual, target):

            return {
                **sensor_state(actual),
                "acknowledged": True,
                "readable_fields_verified": True,
                "lift_off_applied": target.lift_off.value,
                "lift_off_readback_matches": (
                    actual.lift_off == target.lift_off
                ),
            }

    raise RuntimeError(
        "ACK recibido, pero los campos legibles no coinciden"
    )


def main():

    parser = argparse.ArgumentParser()

    parser.add_argument(
        "operation",
        choices=("discover", "read", "set", "stages")
    )

    parser.add_argument(
        "--field",
        choices=("lift_off", "motion_sync", "angle_snap")
    )

    parser.add_argument("--value", type=int)
    parser.add_argument("--known-lift-off", type=int)
    parser.add_argument("--expected-path")
    parser.add_argument("--stage-plan")

    args = parser.parse_args()

    connection = discover()

    if args.expected_path and (
        connection["path"] != args.expected_path
    ):
        raise RuntimeError("La interfaz HID ha cambiado")

    if args.operation == "discover":
        print(json.dumps(connection))
        return

    with UniversalDevice.open(
        Path(connection["path"])
    ) as device:

        identity = device.device_info().device_id

        if identity != DEVICE_ID:
            raise RuntimeError("Identidad inesperada")

        if connection["transport"] == "wireless":
            if not device.is_awake():
                raise RuntimeError("Raton desconectado")

        if args.operation == "read":

            result = {
                **sensor_state(device.sensor(0)),
                "lift_off_applied": None,
            }

        elif args.operation == "stages":

            result = change_stage_count(
                device,
                json.loads(args.stage_plan)
            )

        else:

            result = change_sensor(
                device,
                args.field,
                args.value,
                args.known_lift_off
            )

        print(json.dumps({
            **connection,
            "device_id": identity,
            **result,
        }))


if __name__ == "__main__":
    main()
