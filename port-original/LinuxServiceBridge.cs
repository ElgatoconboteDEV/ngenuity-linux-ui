using System.Collections;
using System.Reflection;
using HarmonyLib;
using HXN.ViewModels.Effects.Software;

namespace LinuxOriginal;

internal static class LinuxServiceBridge
{
    private const string Model = "pulsefire-haste-2-pro";

    private static readonly HashSet<string> Available = new();
    private static readonly SemaphoreSlim Queue = new(1, 1);

    private static ulong deviceId;
    private static bool initialized;
    private static int brightness = -1;
    private static int effectCount = -1;
    private static bool lightsCleared;

    private static readonly string[] HubMethods =
    {
        "SetBrightness",
        "SetMacroAssignment",
        "SetWirelessRFBatteryConfiguration",
        "SetWirelessRFDeviceSleepTime",
        "SetFrameLightData",
        "SetLightingEffectControlPresetModeConfiguration"
    };

    private static readonly string[] LightMethods =
    {
        "InsertEffectToService",
        "RemoveEffectToService",
        "UpdateEffectToService",
        "ClearAllEffectsToService",
        "ReplaceAllEffectsToService"
    };

    public static void Install()
    {
        var harmony = new Harmony("linux.ngenuity.services");

        var assembly = typeof(HXN.App).Assembly;

        var prefix = new HarmonyMethod(
            typeof(LinuxServiceBridge).GetMethod(
                nameof(Intercept),
                BindingFlags.Public | BindingFlags.Static
            )!
        );

        Patch("CommunicationHubManager", HubMethods);
        Patch("LightEngineManager", LightMethods);

        void Patch(string manager, string[] names)
        {
            var type = assembly.GetType(
                "HXN.IPC.Managers." + manager, true)!;

            foreach (var method in type.GetMethods(
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic))
            {
                if (!names.Contains(method.Name))
                    continue;

                harmony.Patch(method, prefix: prefix);

                Console.WriteLine(
                    "[PUENTE] " + manager + "." + method.Name);
            }
        }
    }

    private static Task<string> Cli(params string[] args)
    {
        return LinuxDeviceDiscovery.ExecuteAsync(
            new[] { "-d", Model }.Concat(args).ToArray()
        );
    }

    public static async Task ConnectAsync(ulong id)
    {
        deviceId = id;

        try
        {
            string devices =
                await LinuxDeviceDiscovery.ExecuteAsync("devices");

            var matches =
                System.Text.RegularExpressions.Regex.Matches(
                    devices, @"(?m)^/dev/hidraw\d+");

            if (matches.Count != 1 ||
                !devices.Contains(
                    "03f0:0cbd",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "No se puede seleccionar el raton inequívocamente");
            }

            foreach (string command in new[]
            {
                "status", "brightness", "lighting", "button"
            })
            {
                try
                {
                    string result = await Cli(command);

                    if (command == "brightness")
                    {
                        var match =
                            System.Text.RegularExpressions.Regex.Match(
                                result, @"Brightness:\s*(\d+)\s*%");

                        if (!match.Success)
                            continue;

                        brightness = int.Parse(match.Groups[1].Value);
                    }

                    Available.Add(command);

                    Console.WriteLine(
                        "[CAPACIDAD DISPONIBLE] " + command);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        "[CAPACIDAD NO DISPONIBLE] " +
                        command + ": " + ex.Message);
                }
            }

            initialized = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[PUENTE] " + ex);
        }
    }

    private static async Task Send(
        string capability,
        params string[] args)
    {
        if (!initialized || !Available.Contains(capability))
        {
            Console.WriteLine(
                "[BLOQUEADO: SIN LECTURA REAL] " + capability);
            return;
        }

        await Queue.WaitAsync();

        try
        {
            await Cli(args);

            Console.WriteLine(
                "[CLI COMPLETADO] " + string.Join(" ", args));

            if (capability == "brightness")
                await Cli("brightness");

            if (capability == "lighting")
                await Cli("lighting");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[ERROR DE HARDWARE] " + ex.Message);
        }
        finally
        {
            Queue.Release();
        }
    }


    private static async Task ApplyButtons(
        Dictionary<string, string> changes)
    {
        if (!initialized || !Available.Contains("button"))
            return;

        await Queue.WaitAsync();

        try
        {
            string state = await Cli("button");

            var current = new Dictionary<string, string>();

            foreach (System.Text.RegularExpressions.Match match in
                System.Text.RegularExpressions.Regex.Matches(
                    state,
                    @"(?m)^\s*(\w+)\s*->\s*(.+)$"))
            {
                current[match.Groups[1].Value] =
                    match.Groups[2].Value.Trim();
            }

            if (current.Count == 0 &&
                !state.Contains("all on their default actions"))
            {
                throw new InvalidOperationException(
                    "No se pudo interpretar el estado de los botones");
            }

            foreach (var change in changes)
            {
                string old = current.GetValueOrDefault(
                    change.Key, "default");

                if (old == change.Value)
                    continue;

                await Cli(
                    "button",
                    change.Key,
                    change.Value);

                Console.WriteLine(
                    "[BOTON APLICADO] " +
                    change.Key + " -> " + change.Value);
            }

            await Cli("button");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[ERROR BOTONES] " + ex.Message);
        }
        finally
        {
            Queue.Release();
        }
    }

    private static void ApplyEffect(object? effect)
    {
        if (lightsCleared && brightness >= 0)
        {
            lightsCleared = false;

            _ = Send(
                "brightness",
                "brightness",
                brightness.ToString());
        }

        if (effect is not SWEffectViewModelBase vm)
            return;

        string? name = vm.GetType().Name switch
        {
            "SolidViewModel" => "solid",
            "BreathingViewModel" => "breathing",
            "AlternatingViewModel" => "alternating",
            "SpectrumWaveViewModel" => "spectrum",
            "WaveViewModel" => "wave",
            "ConfettiViewModel" => "confetti",
            "SunriseViewModel" => "sunrise",
            _ => null
        };

        if (name == null)
        {
            Console.WriteLine(
                "[EFECTO NO DISPONIBLE] " + vm.GetType().Name);

            return;
        }

        try
        {
            string[] command = Lights.Command(name, vm);

            _ = Send("lighting", command);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[EFECTO NO COMPATIBLE] " + ex.Message);
        }
    }

    public static bool Intercept(
        MethodBase __originalMethod,
        object[] __args)
    {
        string method = __originalMethod.Name;

        Console.WriteLine("[NGENUITY] " + method);

        if (__args.Length == 0 ||
            __args[0] is not ulong id ||
            id != deviceId ||
            !initialized)
            return false;

        try
        {
            switch (method)
            {
                case "SetBrightness":
                {
                    int value = Convert.ToInt32(__args[1]);

                    if (value >= 0 && value <= 100)
                    {
                        brightness = value;

                        if (!lightsCleared)
                            _ = Send(
                                "brightness",
                                "brightness",
                                value.ToString());
                    }

                    break;
                }

                case "SetMacroAssignment":
                {
                    Console.WriteLine(
                        "[CAPA DE TECLAS] " + __args[2]);

                    var changes =
                        LinuxButtons.TranslateAssignments(__args[3]);

                    if (changes.Count > 0)
                        _ = ApplyButtons(changes);

                    break;
                }

                case "ReplaceAllEffectsToService":
                {
                    object[] effects =
                        (__args[1] as IEnumerable)?
                        .Cast<object>().ToArray()
                        ?? Array.Empty<object>();

                    effectCount = effects.Length;

                    if (effects.Length == 1)
                        ApplyEffect(effects[0]);

                    else if (effects.Length == 0)
                        _ = Send(
                            "brightness", "brightness", "0");

                    else
                        Console.WriteLine(
                            "[PENDIENTE] Composicion multicapa");

                    break;
                }

                case "InsertEffectToService":
                    if (effectCount == 0)
                    {
                        effectCount = 1;
                        ApplyEffect(__args[2]);
                    }
                    else
                    {
                        effectCount = -1;

                        Console.WriteLine(
                            "[PENDIENTE] Composicion multicapa");
                    }
                    break;

                case "UpdateEffectToService":
                    if (effectCount == 1)
                        ApplyEffect(__args[2]);

                    break;

                case "ClearAllEffectsToService":
                    effectCount = 0;
                    lightsCleared = true;

                    _ = Send(
                        "brightness", "brightness", "0");

                    break;

                case "RemoveEffectToService":
                    effectCount = -1;

                    Console.WriteLine(
                        "[PENDIENTE] Recalcular capas");

                    break;

                case "SetWirelessRFBatteryConfiguration":
                {
                    int level = Convert.ToInt32(__args[1]);

                    if (level >= 5 && level <= 25)
                    {
                        Console.WriteLine(
                            "[BATERIA] Umbral solicitado: " +
                            level);

                        var args = new List<string>
                        {
                            "battery-alert",
                            level.ToString()
                        };

                        if (__args[2] is true)
                            args.Add("--save");

                        _ = Send("status", args.ToArray());
                    }

                    break;
                }

                default:
                    Console.WriteLine(
                        "[CONTRATO PENDIENTE] " + method);

                    foreach (object? arg in __args.Skip(1))
                        Describe(arg, 0);

                    break;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[PUENTE] " + ex);
        }

        return false;
    }

    private static void Describe(object? value, int depth)
    {
        if (value == null || depth > 2)
            return;

        var type = value.GetType();

        if (type.IsPrimitive ||
            type.IsEnum ||
            value is string)
        {
            Console.WriteLine(
                new string(" "[0], depth * 2) +
                type.Name + ": " + value);

            return;
        }

        if (value is IEnumerable items)
        {
            foreach (object? item in items.Cast<object>().Take(20))
                Describe(item, depth + 1);

            return;
        }

        Console.WriteLine("[TIPO] " + type.FullName);

        foreach (var property in type.GetProperties(
            BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length != 0)
                continue;

            try
            {
                Console.WriteLine(
                    "[PROPIEDAD] " + property.Name);

                Describe(property.GetValue(value), depth + 1);
            }
            catch
            {
            }
        }
    }
}
