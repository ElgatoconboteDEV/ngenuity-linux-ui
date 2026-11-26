import argparse

from macro_state import (
    decode_macros,
    prepare_macros,
    clear_macros,
    upload_macros,
)
import json
import runpy
import time

from pathlib import Path

from ngenuity_linux_cli.device import UniversalDevice

from ngenuity_linux_cli.protocol import (
    Command,
    encode_key_pages_query,
)

from ngenuity_linux_cli.buttons import (
    Assignment,
    Button,
    parse_action,
    is_default,
)

sensor_bridge = runpy.run_path(
    str(Path(__file__).with_name("sensor-bridge.py"))
)

discover = sensor_bridge["discover"]
DEVICE_ID = sensor_bridge["DEVICE_ID"]

BUTTONS = tuple(button.label for button in Button)


def defaults():

    return {
        name: "default"
        for name in BUTTONS
    }


def encode_table(table):

    if set(table) != set(BUTTONS):
        raise RuntimeError("Tabla incompleta")

    if table["left"] != "default":
        raise RuntimeError("Clic izquierdo protegido")

    assignments = []

    for button in Button:

        action = table[button.label]

        if action == "default":
            continue

        item = Assignment(
            button,
            parse_action(action)
        )

        if not is_default(item):
            assignments.append(item)

    return assignments


def decode_table(assignments):

    table = defaults()
    seen = set()

    for item in assignments:

        button = Button(item.button).label

        if button in seen:
            raise RuntimeError("Asignacion duplicada")

        seen.add(button)

        if item.action.label.startswith("raw "):
            raise RuntimeError("Accion desconocida")

        if not is_default(item):
            table[button] = item.action.label

    return table


def read_state(device):

    response = device.query(
        Command.KEY_PAGES_READ,
        encode_key_pages_query(0)
    )

    pages = response[2]
    count = response[3]

    if pages not in (0, 1) or count > len(BUTTONS):
        raise RuntimeError("Cabecera de asignaciones no soportada")

    if pages != int(count > 0):
        raise RuntimeError("Cabecera inconsistente")

    assignments = device.key_assignments(0)

    if len(assignments) == count:

        table = decode_table(assignments)

        return {
            "pages": pages,
            "count": count,
            "content_verified": True,
            "buttons": table,
        }

    if count > 0 and not assignments:

        return {
            "pages": pages,
            "count": count,
            "content_verified": False,
            "buttons": None,
        }

    raise RuntimeError("Lectura parcial de asignaciones")


def apply(device, expected, desired):

    previous = encode_table(expected)
    target = encode_table(desired)

    expected = decode_table(previous)
    desired = decode_table(target)

    actual = read_state(device)

    if actual["count"] != len(previous):
        raise RuntimeError("El numero de asignaciones ha cambiado")

    if actual["content_verified"]:

        if actual["buttons"] != expected:
            raise RuntimeError("Las asignaciones han cambiado")

    if previous == target:

        return {
            **actual,
            "written": False,
            "requested": desired,
        }

    device.set_key_assignments(target, 0)

    for delay in (0.3, 0.6, 1.2, 2.0):

        time.sleep(delay)

        actual = read_state(device)

        if actual["count"] != len(target):
            continue

        if actual["content_verified"]:

            if actual["buttons"] != desired:
                continue

        return {
            **actual,
            "written": True,
            "requested": desired,
            "header_verified": True,
        }

    raise RuntimeError(
        "No coincide la cabecera posterior a la escritura"
    )


def reset_buttons(device):

    device.set_key_assignments([], 0)

    for delay in (0.3, 0.6, 1.2, 2.0):

        time.sleep(delay)

        state = read_state(device)

        if (
            state["count"] == 0
            and state["pages"] == 0
            and state["content_verified"]
            and state["buttons"] == defaults()
        ):

            return {
                **state,
                "reset_verified": True,
            }

    raise RuntimeError(
        "No se pudo verificar el restablecimiento"
    )


def combined_apply(
    device,
    expected,
    desired,
    previous_macros,
    desired_macros,
):

    previous = encode_table(expected)
    target = encode_table(desired)

    packets = prepare_macros(desired_macros)

    actual = read_state(device)

    if actual["count"] != len(previous):
        raise RuntimeError(
            "Han cambiado las asignaciones generales"
        )

    if (
        actual["content_verified"]
        and actual["buttons"] != decode_table(previous)
    ):
        raise RuntimeError(
            "Tabla general diferente"
        )

    actual_macros = decode_macros(device)

    if actual_macros != previous_macros:
        raise RuntimeError(
            "Las macros han cambiado externamente"
        )

    for item in desired_macros:

        if desired[item["button"]] != "default":
            raise RuntimeError(
                "Conflicto entre macro y tecla"
            )

    changed = previous_macros != desired_macros

    # No borrar macros si la operacion no las modifica.
    if changed:
        clear_macros(device)

    result = apply(device, expected, desired)

    if changed:
        upload_macros(device, packets)

    actual_macros = decode_macros(device)

    if actual_macros != desired_macros:
        raise RuntimeError(
            "Contenido de macros diferente al solicitado"
        )

    actual = read_state(device)

    if actual["count"] != len(target):
        raise RuntimeError(
            "Numero de asignaciones generales diferente"
        )

    if (
        actual["content_verified"]
        and actual["buttons"] != decode_table(target)
    ):
        raise RuntimeError(
            "Contenido general diferente al solicitado"
        )

    return {
        **result,
        **actual,
        "requested": decode_table(target),
        "written": result["written"] or changed,
        "header_verified": True,
        "macros": actual_macros,
        "macros_verified": True,
    }


def combined_reset(device):

    clear_macros(device)

    result = reset_buttons(device)

    macros = decode_macros(device)

    if macros:
        raise RuntimeError(
            "Persisten macros despues del reset"
        )

    return {
        **result,
        "macros": macros,
        "macros_verified": True,
    }


def main():

    parser = argparse.ArgumentParser()

    parser.add_argument(
        "operation",
        choices=("read", "apply", "reset")
    )

    parser.add_argument("--expected-path")
    parser.add_argument("--expected")
    parser.add_argument("--desired")
    parser.add_argument("--expected-macros")
    parser.add_argument("--desired-macros")

    args = parser.parse_args()

    connection = discover()

    if args.expected_path and (
        args.expected_path != connection["path"]
    ):
        raise RuntimeError("Interfaz HID diferente")

    with UniversalDevice.open(
        Path(connection["path"])
    ) as device:

        if device.device_info().device_id != DEVICE_ID:
            raise RuntimeError("Identidad incorrecta")

        if connection["transport"] == "wireless":
            if not device.is_awake():
                raise RuntimeError("Raton desconectado")

        if args.operation == "read":

            result = {
                **read_state(device),
                "macros": decode_macros(device),
                "macros_verified": True,
            }

        elif args.operation == "reset":
            result = combined_reset(device)

        else:

            result = combined_apply(
                device,
                json.loads(args.expected),
                json.loads(args.desired),
                json.loads(args.expected_macros),
                json.loads(args.desired_macros),
            )

        print(json.dumps({
            **connection,
            "device_id": DEVICE_ID,
            **result,
        }))


if __name__ == "__main__":
    main()
