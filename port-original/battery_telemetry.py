from ngenuity_linux_cli.device import NoReplyError

from ngenuity_linux_cli.protocol import (
    Command,
    parse_battery,
)


def read_telemetry(device, identity, timeout=1.0):

    try:
        connection = device.query(
            Command.CONNECTION,
            timeout=timeout
        )

        if len(connection) < 3:
            raise RuntimeError("Conexion incompleta")

        if connection[2] == 0:
            return {
                "device_id": identity,
                "connected": False,
                "level": -1,
                "charging": None,
            }

        if connection[2] != 1:
            raise RuntimeError("Estado de conexion desconocido")

    except NoReplyError:
        # Una consulta sin respuesta no demuestra desconexion.
        pass

    report = device.query(
        Command.BATTERY,
        timeout=timeout
    )

    battery = parse_battery(report)

    if not 0 <= battery.level <= 100:
        raise RuntimeError("Nivel de bateria desconocido")

    if battery.charge.value not in (0, 1, 2):
        raise RuntimeError("Estado de carga desconocido")

    return {
        "device_id": identity,
        "connected": True,
        "level": battery.level,
        "charging": battery.charge.value,
        "temperature_c": battery.temperature_c,
        "voltage_mv": battery.voltage_mv,
    }
