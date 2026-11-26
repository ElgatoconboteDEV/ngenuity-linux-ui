using System.Text.Json;
using HXN.Models.Keys;
using CommunicationHub;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private sealed record MacroEventWire(
        int keycode,
        int event_type,
        bool pressed,
        int delay
    );

    private sealed record MacroWire(
        int group_id,
        string button,
        int play_mode,
        int repetitions,
        int trigger,
        List<MacroEventWire> events
    );

    private static List<MacroWire>? knownMacros;

    private static MacroWire EncodeOriginalMacro(
        string button,
        MacroConfig macro,
        int group)
    {
        if (button == "left")
            throw new InvalidOperationException(
                "Clic izquierdo protegido");

        if (macro.Actions == null ||
            macro.Actions.Count < 1 ||
            macro.Actions.Count > 240)
            throw new InvalidOperationException(
                "La macro debe contener entre 1 y 240 eventos");

        var events = new List<MacroEventWire>();

        foreach (var action in macro.Actions)
        {
            object key = LinuxButtons.Target(action.Key)
                ?? throw new InvalidOperationException(
                    "Tecla de macro desconocida");

            int type = key.GetType().Name switch
            {
                "KeyboardKeyCode" => 0x30,
                "MouseKeyCode" => 0x10,
                "MouseWheelCode" => 0x20,
                _ => throw new InvalidOperationException(
                    "Tipo de evento no soportado")
            };

            int code = Convert.ToInt32(key);

            int pressed = Convert.ToInt32(action.PressAction);

            if (code < 0 || code > 255 ||
                action.DelayTime > 65535 ||
                (pressed != 0 && pressed != 128))
                throw new InvalidOperationException(
                    "Evento de macro fuera del rango");

            events.Add(new MacroEventWire(
                code,
                type,
                pressed == 128,
                (int)action.DelayTime
            ));
        }

        return new MacroWire(
            group,
            button,
            (int)macro.MacroPlayAction,
            macro.RepeatTime,
            0,
            events
        );
    }

    private static List<MacroWire> CaptureMacros(object config)
    {
        var result = new List<MacroWire>();

        foreach (var item in ButtonLayout(config)
            .OrderBy(item => item.Name))
        {
            if (Get(item.State, "AssignedMacro")
                is not MacroConfig macro)
                continue;

            if (Get(item.State, "IsDisable") is true ||
                Get(item.State, "AssignedKey") != null)
                throw new InvalidOperationException(
                    "Asignacion de macro incompatible");

            result.Add(EncodeOriginalMacro(
                item.Name, macro, result.Count));
        }

        return result;
    }

    private static void AcceptMacros(JsonElement result)
    {
        if (!result.GetProperty("macros_verified").GetBoolean())
            throw new InvalidOperationException(
                "Macros no verificadas");

        knownMacros =
            JsonSerializer.Deserialize<List<MacroWire>>(
                result.GetProperty("macros").GetRawText())
            ?? throw new InvalidOperationException(
                "Tabla de macros invalida");

        Console.WriteLine(
            "[MACROS VERIFICADAS] " +
            JsonSerializer.Serialize(knownMacros));
    }

    private static MacroConfig? RestoreMacro(
        string button,
        object state)
    {
        var wire = knownMacros?.FirstOrDefault(
            item => item.button == button);

        if (wire == null)
            return null;

        // Conservar identidad y nombre del preset local.
        if (Get(state, "AssignedMacro") is MacroConfig existing)
        {
            try
            {
                var current = EncodeOriginalMacro(
                    button, existing, wire.group_id);

                if (JsonSerializer.Serialize(current) ==
                    JsonSerializer.Serialize(wire))
                    return existing;
            }
            catch
            {
                // Si no coincide, reconstruir desde hardware.
            }
        }

        var actions = new List<HXN.Models.Keys.MacroAction>();

        foreach (var entry in wire.events)
        {
            object key = entry.event_type switch
            {
                0x30 => (KeyboardKeyCode)entry.keycode,
                0x10 => (MouseKeyCode)entry.keycode,
                0x20 => (MouseWheelCode)entry.keycode,
                _ => throw new InvalidOperationException(
                    "Tipo de macro no reconocido")
            };

            actions.Add(new HXN.Models.Keys.MacroAction
            {
                Key = (UnifiedKey)(
                    Activator.CreateInstance(
                        typeof(UnifiedKey),
                        System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.Public |
                        System.Reflection.BindingFlags.NonPublic,
                        null,
                        new object[] { key },
                        null
                    ) ?? throw new InvalidOperationException(
                        "No se pudo reconstruir la tecla original")
                ),
                PressAction = entry.pressed
                    ? PressAction.Pressed
                    : PressAction.Released,
                DelayTime = (uint)entry.delay
            });
        }

        return new MacroConfig
        {
            Id = Guid.NewGuid(),
            Name = "Macro " + button,
            GroupId = (byte)wire.group_id,
            MacroPlayAction =
                (MacroPlayAction)wire.play_mode,
            RepeatTime = (byte)wire.repetitions,
            Actions = actions,
            IsStandardTiming = false
        };
    }
}
