import time
from dataclasses import replace

from ngenuity_linux_cli.colors import Rgb
from ngenuity_linux_cli.protocol import DpiStage


def stage_state(stage):
    return {
        "dpi": stage.dpi,
        "color": stage.color.hex,
    }


def change_stage_count(device, plan):

    current = device.dpi_table(0)

    previous = plan["previous"]
    desired = plan["desired"]

    if previous != [
        stage_state(stage) for stage in current.stages
    ]:
        raise RuntimeError(
            "Las etapas locales no coinciden con el raton"
        )

    count = len(desired)

    if not 1 <= count <= 5:
        raise ValueError("Debe haber entre 1 y 5 etapas")

    if abs(count - len(previous)) != 1:
        raise ValueError(
            "Solo se permite habilitar o deshabilitar una etapa"
        )

    stages = []
    origins = []

    for row in desired:

        dpi = row["dpi"]
        color = Rgb.parse(row["color"])
        old_index = row["old_index"]

        if not 200 <= dpi <= 26000 or dpi % 50:
            raise ValueError("DPI fuera del rango del modelo")

        if old_index >= 0:

            if old_index >= len(current.stages):
                raise ValueError("Indice anterior invalido")

            old = current.stages[old_index]

            if old.dpi != dpi or old.color != color:
                raise RuntimeError(
                    "Hay modificaciones DPI adicionales pendientes"
                )

        elif old_index != -1:
            raise ValueError("Indice de etapa nueva invalido")

        origins.append(old_index)
        stages.append(DpiStage(dpi, color))

    retained = [index for index in origins if index >= 0]

    if retained != sorted(set(retained)):
        raise ValueError("Orden de etapas invalido")

    if count > len(previous):

        if (
            origins.count(-1) != 1
            or retained != list(range(len(previous)))
        ):
            raise ValueError("Adicion de etapa invalida")

    else:

        if -1 in origins or len(retained) != count:
            raise ValueError("Eliminacion de etapa invalida")

    if current.active_stage in origins:
        active = origins.index(current.active_stage)

    else:
        # Si se elimina la activa, seleccionar la siguiente
        # o la ultima restante.
        active = min(current.active_stage, count - 1)

    target = replace(
        current,
        stages=tuple(stages),
        active_stage=active
    )

    # Una escritura de tabla completa.
    # Nunca se utiliza el perfil permanente.
    device.set_dpi_table(target, 0)

    for delay in (0.3, 0.6, 1.2, 2.0):

        time.sleep(delay)

        actual = device.dpi_table(0)

        if actual == target:
            return {
                "verified": True,
                "polling_rate": int(actual.polling_rate),
                "active_stage": actual.active_stage + 1,
                "previous_count": len(previous),
                "count": len(actual.stages),
                "stages": [
                    stage_state(stage)
                    for stage in actual.stages
                ]
            }

    raise RuntimeError(
        "No se ha verificado la tabla DPI completa"
    )
