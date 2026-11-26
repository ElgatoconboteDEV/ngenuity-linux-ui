import json
from battery_telemetry import read_telemetry
import queue
import sys
import threading
import time

from pathlib import Path

from ngenuity_linux_cli import lighting
from ngenuity_linux_cli.colors import Rgb
from ngenuity_linux_cli.device import UniversalDevice
from ngenuity_linux_cli.protocol import encode_live_color
from ngenuity_linux_cli.session import detect, select_candidates


INTERVAL = 1 / 15
MODEL = "pulsefire-haste-2-pro"

messages = queue.SimpleQueue()


def receive():
    try:
        for line in sys.stdin:
            messages.put(json.loads(line))
    finally:
        messages.put(None)


def generate(command):
    if not command:
        return None, 1.0

    if len(command) < 2 or command[0] != "lighting":
        raise ValueError("Comando RGB invalido")

    name = command[1]
    args = list(command[2:])

    speed = lighting.DEFAULT_SPEED

    if "--speed" in args:
        index = args.index("--speed")
        speed = int(args[index + 1])
        del args[index:index + 2]

    gradient = "--gradient" in args

    if gradient:
        args.remove("--gradient")

    colors = [Rgb.parse(value) for value in args]

    if name == "solid":
        frames = lighting.solid(colors[0])

    elif name == "breathing":
        frames = lighting.breathing(colors[0])

    elif name == "alternating":
        frames = lighting.alternating(
            colors[0], colors[1], gradient=gradient
        )

    elif name == "spectrum":
        frames = lighting.spectrum(
            colors or [c for _, c in lighting.GRADIENT]
        )

    elif name == "wave":
        stops = lighting.even_stops(colors) if colors else lighting.GRADIENT
        frames = lighting.wave(stops)

    elif name == "confetti":
        frames = lighting.confetti()

    elif name == "sunrise":
        frames = lighting.sunrise()

    elif name == "rainbow":
        frames = lighting.rainbow()

    else:
        raise ValueError("Efecto no soportado: " + name)

    cycle = 8.0 - 7.0 * max(0, min(100, speed)) / 100

    return frames, cycle


def main():
    expected_path = Path(sys.argv[1])
    expected_id = sys.argv[2]

    detected = detect(None)

    if len(detected) != 1:
        raise RuntimeError("Numero de dispositivos inesperado")

    candidates = select_candidates(detected, MODEL)

    if len(candidates) != 1:
        raise RuntimeError("Seleccion de dispositivo ambigua")

    candidate = candidates[0]

    if candidate.interface.path != expected_path:
        raise RuntimeError("La interfaz del raton ha cambiado")

    if candidate.interface.product_id != 0x0CBD:
        raise RuntimeError("PID no autorizado")

    leds = candidate.model.leds

    threading.Thread(
        target=receive,
        daemon=True
    ).start()

    with UniversalDevice.open(expected_path) as device:

        if str(device.device_info().device_id) != expected_id:
            raise RuntimeError("La identidad del raton ha cambiado")

        if not device.is_awake():
            raise RuntimeError("El raton no esta activo")

        print("[LIVE RGB] Motor conectado", flush=True)

        frames = None
        cycle = 1.0
        brightness = 100
        current_command = None
        start = time.monotonic()
        next_telemetry = start + 30

        while True:
            try:
                while True:
                    message = messages.get_nowait()

                    if message is None:
                        print("[LIVE RGB] Motor detenido", flush=True)
                        return

                    command = message.get("command")
                    brightness = max(
                        0, min(100, int(message.get("brightness", 100)))
                    )

                    if command != current_command:
                        current_command = command

                        try:
                            frames, cycle = generate(command)
                            start = time.monotonic()

                            print(
                                "[LIVE RGB] " + str(command),
                                flush=True
                            )

                        except Exception as error:
                            frames = None
                            print(
                                "[LIVE RGB ERROR] " + str(error),
                                flush=True
                            )

            except queue.Empty:
                pass

            if time.monotonic() >= next_telemetry:
                next_telemetry = time.monotonic() + 30

                try:
                    state = read_telemetry(
                        device, expected_id, timeout=0.3
                    )

                    print(
                        "[LIVE BATTERY] " + json.dumps(state),
                        flush=True
                    )

                except Exception as error:
                    print(
                        "[LIVE BATTERY ERROR] " + str(error),
                        file=sys.stderr,
                        flush=True
                    )

            if not frames:
                time.sleep(0.05)
                continue

            elapsed = time.monotonic() - start

            index = int(
                elapsed / cycle * len(frames)
            ) % len(frames)

            color = frames[index]

            color = Rgb(
                round(color.red * brightness / 100),
                round(color.green * brightness / 100),
                round(color.blue * brightness / 100)
            )

            # Unica operacion RGB enviada al dispositivo.
            packet = encode_live_color(color, leds)

            device.send(packet)
            device.drain(INTERVAL)


if __name__ == "__main__":
    main()
