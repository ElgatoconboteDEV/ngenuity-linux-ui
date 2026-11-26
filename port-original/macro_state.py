import struct

from macro_protocol import (
    MacroGroup,
    MacroEvent,
    PlayMode,
    MOUSE_BUTTONS,
    encode_macros,
    encode_reset,
)

from macro_transport import (
    read_macros,
    exchange,
)


def decode_macros(device):

    raw = read_macros(device)

    result = []

    button_names = {
        value: name
        for name, value in MOUSE_BUTTONS.items()
    }

    seen = set()

    for index, group in sorted(raw["groups"].items()):

        config = bytes.fromhex(group["configuration"])

        if config[2] != index:
            raise RuntimeError(
                "Identificador de macro inesperado"
            )

        button = button_names.get(config[7])

        if (
            button is None
            or button == "left"
            or button in seen
        ):
            raise RuntimeError(
                "Boton de macro inesperado"
            )

        seen.add(button)

        events = []

        for code, flags, delay in struct.iter_unpack(
            "<BBH",
            bytes.fromhex(group["events"])
        ):

            event_type = flags & 0x70

            if (
                event_type not in (0x10, 0x20, 0x30)
                or flags & 0x0f
            ):
                raise RuntimeError(
                    "Evento de macro desconocido"
                )

            events.append({
                "keycode": code,
                "event_type": event_type,
                "pressed": bool(flags & 0x80),
                "delay": delay,
            })

        result.append({
            "group_id": index,
            "button": button,
            "play_mode": config[5],
            "repetitions": config[6],
            "trigger": config[8],
            "events": events,
        })

    return result


def prepare_macros(table):

    groups = []

    for index, item in enumerate(table):

        if item["group_id"] != index:
            raise RuntimeError(
                "Orden de grupos inesperado"
            )

        group = MacroGroup(
            group_id=index,
            button=item["button"],
            play_mode=PlayMode(item["play_mode"]),
            repetitions=item["repetitions"],
            trigger=item["trigger"],
            events=tuple(
                MacroEvent(**event)
                for event in item["events"]
            ),
        )

        group.validate()

        groups.append(group)

    return encode_macros(groups) if groups else []


def clear_macros(device):

    exchange(
        device,
        encode_reset(),
        write=True
    )


def upload_macros(device, packets):

    for data in packets:

        exchange(
            device,
            data,
            write=True
        )

