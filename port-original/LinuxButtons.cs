using System.Collections;
using System.Reflection;
using System.Text.Json;

namespace LinuxOriginal;

internal static class LinuxButtons
{
    private static readonly Dictionary<string, string> MouseKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["LeftButton"] = "left",
            ["RightButton"] = "right",
            ["MiddleButton"] = "middle",
            ["BackButton"] = "back",
            ["ForwardButton"] = "forward",
            ["DPIButton"] = "dpi"
        };

    private static object? Get(object? obj, string name)
    {
        return obj?.GetType().GetProperty(
            name,
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic
        )?.GetValue(obj);
    }

    internal static object? Target(object? key)
    {
        var value = Get(key, "Target");

        if (value == null || value.GetType().IsEnum)
            return value;

        string? typeName = Get(key, "TargetType")?.ToString();

        if (typeName == null)
            return value;

        var type = Type.GetType(typeName);

        if (type?.IsEnum == true)
            return Enum.Parse(type, value.ToString()!, true);

        return value;
    }

    internal static string? Translate(object? key)
    {
        var value = Target(key);

        if (value == null)
            return null;

        string name = value.ToString()!;

        if (MouseKeys.TryGetValue(name, out string? button))
            return button;

        using var map = JsonDocument.Parse(
            File.ReadAllText(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "button-map.json"
                )
            )
        );

        string? section = value.GetType().Name switch
        {
            "KeyboardKeyCode" => "keyboard",
            "ConsumerKeyCode" => "consumer",
            _ => null
        };

        if (section != null)
        {
            string code = Convert.ToInt32(value).ToString();

            if (map.RootElement.GetProperty(section)
                .TryGetProperty(code, out var action))
                return action.GetString();
        }

        Console.WriteLine(
            "[TECLA NO TRADUCIDA] " +
            value.GetType().Name + "." + name
        );

        return null;
    }

    public static Dictionary<string, string> TranslateAssignments(
        object? collection)
    {
        var result = new Dictionary<string, string>();

        if (collection is not IEnumerable assignments)
            return result;

        foreach (object assignment in assignments)
        {
            try
            {
                var origin = Target(
                    Get(assignment, "OriginUnifiedKey"));

                if (origin == null ||
                    !MouseKeys.TryGetValue(
                        origin.ToString()!, out string? button))
                {
                    Console.WriteLine(
                        "[BOTON DESCONOCIDO] " + origin);
                    continue;
                }

                if (Get(assignment, "AssignedMacroConfig") != null)
                {
                    Console.WriteLine(
                        "[MACRO TEMPORIZADA NO SOPORTADA POR CLI] " +
                        button);
                    continue;
                }

                string? action;

                if (Get(assignment, "IsDisable") is true)
                    action = "disable";

                else if (Get(assignment, "AssignUnifiedKey") == null)
                    action = "default";

                else
                    action = Translate(
                        Get(assignment, "AssignUnifiedKey"));

                if (action == null)
                    continue;

                if (button == "left" &&
                    action != "left" &&
                    action != "default")
                {
                    Console.WriteLine(
                        "[PROTECCION] Clic izquierdo conservado");
                    continue;
                }

                if (action == button)
                    action = "default";

                result[button] = action;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[ASIGNACION] " + ex.Message);
            }
        }

        return result;
    }
}
