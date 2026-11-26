import sys

from macro_protocol import (
    encode_macros,
    encode_reset,
    packet,
    EVENTS_PER_PAGE,
    MAX_EVENTS,
)


def exchange(device, data, *, write=False):

    device.flush()

    print("[MACRO TX]", data.hex(" "), file=sys.stderr)

    device.send(data)

    acknowledged = False
    reply = None

    for response in device.reports(1.0):

        if (
            len(response) >= 17
            and response[:2] == b"\xff\x01"
            and response[14:16] == data[:2]
        ):

            print(
                "[MACRO ACK]",
                response.hex(" "),
                file=sys.stderr
            )

            if response[16] != 0:
                raise RuntimeError(
                    f"Comando {data[:2].hex()} rechazado"
                )

            acknowledged = True

        elif response[:2] == bytes((0x23, data[1])):

            print(
                "[MACRO RX]",
                response.hex(" "),
                file=sys.stderr
            )

            reply = response

        if acknowledged and not write and reply is not None:
            return reply

    if not acknowledged:
        raise RuntimeError("Falta ACK de macro")

    if not write and reply is None:
        raise RuntimeError("Falta respuesta de macro")

    return reply


def read_macros(device):

    header = exchange(
        device,
        packet(4, bytes((0, 1)))
    )

    if header[2] != 1:
        raise RuntimeError("Capa de macros inesperada")

    groups = {}

    for index in range(5):

        config = exchange(
            device,
            packet(5, bytes((0, index)))
        )

        if not any(config[2:]):
            continue

        pages = config[3]
        count = config[4]

        if not 1 <= count <= MAX_EVENTS:
            raise RuntimeError(
                "Cantidad de eventos desconocida"
            )

        expected_pages = (
            count + EVENTS_PER_PAGE - 1
        ) // EVENTS_PER_PAGE

        if pages != expected_pages:
            raise RuntimeError(
                "Numero de paginas inconsistente"
            )

        events = []

        for page in range(pages):

            data = exchange(
                device,
                packet(6, bytes((0, index, page)))
            )

            remaining = count - page * EVENTS_PER_PAGE

            size = min(
                remaining, EVENTS_PER_PAGE
            ) * 4

            events.append(data[4:4 + size])

        groups[index] = {
            "configuration": config.hex(),
            "events": b"".join(events).hex(),
        }

    return {
        "header": header.hex(),
        "groups": groups,
    }


def write_macros(device, groups):

    # Validar todos los paquetes antes de borrar nada.
    packets = encode_macros(groups) if groups else []

    exchange(
        device,
        encode_reset(),
        write=True
    )

    for data in packets:
        exchange(device, data, write=True)

    return read_macros(device)

