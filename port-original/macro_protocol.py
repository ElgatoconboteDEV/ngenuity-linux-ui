from dataclasses import dataclass
from enum import IntEnum
import struct

REPORT_SIZE = 64
EVENTS_PER_PAGE = 15

# Limite conservador del generador original.
MAX_EVENTS = 240

MOUSE_BUTTONS = {
    "left": 0x01,
    "right": 0x02,
    "middle": 0x04,
    "back": 0x08,
    "forward": 0x10,
    "dpi": 0x20,
}


class PlayMode(IntEnum):

    ONCE = 0
    REPEAT = 1
    TOGGLE = 2
    WHILE_PRESSED = 3


def packet(subcommand, payload=b""):

    data = bytes((0x22, subcommand)) + payload

    if len(data) > REPORT_SIZE:
        raise ValueError("Paquete demasiado grande")

    return data.ljust(REPORT_SIZE, b"\x00")


@dataclass(frozen=True)
class MacroEvent:

    keycode: int
    event_type: int
    pressed: bool
    delay: int

    def encode(self):

        if not 0 <= self.keycode <= 255:
            raise ValueError("Codigo de tecla invalido")

        if self.event_type not in (0x10, 0x20, 0x30):
            raise ValueError("Tipo de evento no admitido")

        if not 0 <= self.delay <= 65535:
            raise ValueError("Retardo fuera del rango")

        flags = self.event_type

        if self.pressed:
            flags |= 0x80

        return struct.pack(
            "<BBH",
            self.keycode,
            flags,
            self.delay
        )


@dataclass(frozen=True)
class MacroGroup:

    group_id: int
    button: str
    play_mode: PlayMode
    repetitions: int
    trigger: int
    events: tuple[MacroEvent, ...]

    @property
    def page_count(self):

        return (
            len(self.events) + EVENTS_PER_PAGE - 1
        ) // EVENTS_PER_PAGE

    def validate(self):

        if self.button not in MOUSE_BUTTONS:
            raise ValueError("Boton desconocido")

        if self.button == "left":
            raise ValueError("Boton izquierdo protegido")

        if not 0 <= self.group_id <= 255:
            raise ValueError("Grupo invalido")

        if not 1 <= len(self.events) <= MAX_EVENTS:
            raise ValueError("Cantidad de eventos invalida")

        if not 1 <= self.repetitions <= 255:
            raise ValueError("Repeticiones invalidas")

        if not 0 <= self.trigger <= 255:
            raise ValueError("Disparador invalido")

        PlayMode(self.play_mode)

        for event in self.events:
            event.encode()

    def encode(self, index):

        self.validate()

        config = packet(
            0x02,
            bytes((
                index,
                self.page_count,
                len(self.events),
                self.group_id,
                MOUSE_BUTTONS[self.button],
                int(self.play_mode),
                self.repetitions,
                self.trigger
            ))
        )

        pages = []

        for page in range(self.page_count):

            start = page * EVENTS_PER_PAGE

            events = self.events[
                start:start + EVENTS_PER_PAGE
            ]

            payload = bytes((page, 0))

            payload += b"".join(
                event.encode()
                for event in events
            )

            pages.append(packet(0x03, payload))

        return [config, *pages]


def encode_macros(groups):

    groups = tuple(groups)

    if not 1 <= len(groups) <= 5:
        raise ValueError("Cantidad de grupos invalida")

    buttons = set()
    identifiers = set()

    for group in groups:

        group.validate()

        if group.button in buttons:
            raise ValueError("Boton duplicado")

        if group.group_id in identifiers:
            raise ValueError("Identificador duplicado")

        buttons.add(group.button)
        identifiers.add(group.group_id)

    # Perfil 0: configuracion activa.
    # Capa 1: Base.
    header = packet(
        0x01,
        bytes((0, 0, len(groups), 1))
    )

    result = [header]

    for index, group in enumerate(groups):
        result.extend(group.encode(index))

    return result


def encode_reset():

    # Reset exclusivo de macros activas.
    # No guarda en memoria permanente.
    return packet(0x07, bytes((0, 0, 0)))


def self_test():

    # Valores sinteticos para verificar la serializacion.
    # No constituyen una macro validada en hardware.

    down = MacroEvent(4, 0x30, True, 100)
    up = MacroEvent(4, 0x30, False, 200)

    assert down.encode() == bytes.fromhex("04 b0 64 00")
    assert up.encode() == bytes.fromhex("04 30 c8 00")

    group = MacroGroup(
        group_id=0,
        button="back",
        play_mode=PlayMode.ONCE,
        repetitions=1,
        trigger=0,
        events=(down, up)
    )

    packets = encode_macros((group,))

    assert len(packets) == 3

    assert packets[0][:6] == bytes.fromhex(
        "22 01 00 00 01 01"
    )

    assert packets[1][:10] == bytes.fromhex(
        "22 02 00 01 02 00 08 00 01 00"
    )

    assert packets[2][:12] == bytes.fromhex(
        "22 03 00 00 04 b0 64 00 04 30 c8 00"
    )

    assert all(len(p) == REPORT_SIZE for p in packets)

    print("[OK] Cabecera")
    print("[OK] Configuracion del grupo")
    print("[OK] Eventos y retardos")
    print("[OK] Paquetes de 64 bytes")

    long_group = MacroGroup(
        group_id=0,
        button="back",
        play_mode=PlayMode.ONCE,
        repetitions=1,
        trigger=0,
        events=(down, up) * 8
    )

    long_packets = encode_macros((long_group,))

    assert long_group.page_count == 2
    assert len(long_packets) == 4
    assert long_packets[3][2] == 1
    assert long_packets[3][4:8] == up.encode()

    print("[OK] Paginacion de macros")

    for data in packets:
        print(data[:16].hex(" "))

    print("[OK] Pruebas sin acceso al dispositivo")


if __name__ == "__main__":
    self_test()

