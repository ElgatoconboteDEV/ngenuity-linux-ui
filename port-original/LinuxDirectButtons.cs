using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using HarmonyLib;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static Window? buttonOwner;
    private static object? activeKeyPreview;
    private static bool savingNativeButtons;
    private static bool explicitButtonReset;

    private const BindingFlags ButtonFlags =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private static void InstallButtonEvents(Harmony harmony)
    {
        var type = typeof(HXN.App).Assembly.GetType(
            "HXN.ViewModels.Keys.KeyPreviewViewModel", true)!;

        PatchButtonMethod(
            "ApplyAndSaveKeyAssignment",
            nameof(BeforeOriginalButtonSave),
            false
        );

        PatchButtonMethod(
            "ApplyAndSaveMacroAssignment",
            nameof(BeforeOriginalMacroSave),
            false
        );

        PatchButtonMethod(
            "OnActivated",
            nameof(AfterOriginalKeyActivation),
            true
        );

        var keysType = typeof(HXN.App).Assembly.GetType(
            "HXN.ViewModels.Keys.KeysControlViewModel", true)!;

        var resetMethod = keysType.GetMethod(
            "ResetAllKeys", ButtonFlags)
            ?? throw new MissingMethodException("ResetAllKeys");

        harmony.Patch(
            resetMethod,
            prefix: new HarmonyMethod(
                typeof(LinuxSafeApply).GetMethod(
                    nameof(BeforeResetAllButtons),
                    BindingFlags.Static | BindingFlags.NonPublic
                )!
            ),
            finalizer: new HarmonyMethod(
                typeof(LinuxSafeApply).GetMethod(
                    nameof(AfterResetAllButtons),
                    BindingFlags.Static | BindingFlags.NonPublic
                )!
            )
        );

        Console.WriteLine(
            "[BOTONES EVENTO ORIGINAL] ResetAllKeys");

        void PatchButtonMethod(
            string original,
            string hook,
            bool postfix)
        {
            var method = type.GetMethod(
                original, ButtonFlags)
                ?? throw new MissingMethodException(original);

            var patch = new HarmonyMethod(
                typeof(LinuxSafeApply).GetMethod(
                    hook,
                    BindingFlags.Static |
                    BindingFlags.NonPublic
                )!
            );

            if (postfix)
                harmony.Patch(method, postfix: patch);
            else
                harmony.Patch(method, prefix: patch);

            Console.WriteLine(
                "[BOTONES EVENTO ORIGINAL] " + original);
        }
    }

    private static void BeforeResetAllButtons(
        object __instance,
        out bool __state)
    {
        __state = explicitButtonReset;

        explicitButtonReset =
            IsOurButtonPreview(__instance);

        if (explicitButtonReset)
            Console.WriteLine(
                "[BOTONES RESET EXPLICITO]");
    }

    private static Exception? AfterResetAllButtons(
        Exception? __exception,
        bool __state)
    {
        explicitButtonReset = __state;
        return __exception;
    }

    private static Dictionary<string, string> DefaultButtonTable()
    {
        return new[] {
            "left", "right", "middle",
            "back", "forward", "dpi"
        }.ToDictionary(name => name, name => "default");
    }

    private static async Task<string> ResetAllButtonAssignmentsAsync(
        string identity)
    {
        knownButtons = null;
        knownMacros = null;

        if (identity != await VerifyDevice())
            throw new InvalidOperationException(
                "El dispositivo ha cambiado");

        var result = await ButtonBridgeAsync("reset");

        AcceptMacros(result);

        if (!result.GetProperty("reset_verified").GetBoolean() ||
            !result.GetProperty("content_verified").GetBoolean() ||
            result.GetProperty("count").GetInt32() != 0)
            throw new InvalidOperationException(
                "Restablecimiento no confirmado");

        knownButtons = DecodeButtonTable(
            result.GetProperty("buttons"));

        Console.WriteLine(
            "[BOTONES RESET VERIFICADO] " +
            JsonSerializer.Serialize(knownButtons));

        return "Asignaciones generales restablecidas.";
    }

    private static bool IsOurButtonPreview(object preview)
    {
        return center != null &&
            Get(preview, "BaseId") is ulong id &&
            id == deviceId;
    }

    private static List<(string Name, object State, object Original)>
        ButtonLayout(object config)
    {
        var result =
            new List<(string, object, object)>();

        foreach (var element in Items(
            Get(config, "KeyLayouts")))
        {
            var context = Get(element, "Context");

            var original = Get(context, "OriginalKey");

            if (original == null)
                continue;

            string? name = LinuxButtons.Translate(original);

            if (name == null)
                throw new InvalidOperationException(
                    "Boton original desconocido");

            var state = Items(Get(context, "KeyStatus"))
                .Where(item =>
                    Get(item, "Key")?.ToString() == "Base")
                .Select(item => Get(item, "Value"))
                .FirstOrDefault();

            if (state == null)
                continue;

            result.Add((name, state, original));
        }

        return result;
    }

    private static Dictionary<string, string> CaptureButtonTable(
        object config)
    {
        if (knownButtons == null)
            throw new InvalidOperationException(
                "Tabla anterior desconocida");

        var result = knownButtons.Keys.ToDictionary(
            name => name,
            name => "default"
        );

        var seen = new HashSet<string>();

        foreach (var item in ButtonLayout(config))
        {
            if (!result.ContainsKey(item.Name) ||
                !seen.Add(item.Name))
                throw new InvalidOperationException(
                    "Distribucion de botones inesperada");

            if (Get(item.State, "AssignedMacro") != null)
            {
                result[item.Name] = "default";
                continue;
            }

            string action = "default";

            if (Get(item.State, "IsDisable") is true)
            {
                action = "disable";
            }
            else if (Get(item.State, "AssignedKey") is object key)
            {
                action = LinuxButtons.Translate(key)
                    ?? throw new InvalidOperationException(
                        "Accion no soportada por el backend");
            }

            if (action == item.Name)
                action = "default";

            result[item.Name] = action;
        }

        if (result.Keys.Any(name =>
            name != "left" && !seen.Contains(name)))
            throw new InvalidOperationException(
                "No se encontraron todos los botones");

        if (result["left"] != "default")
            throw new InvalidOperationException(
                "Clic izquierdo protegido");

        return result;
    }

    private static object ResolveOriginalAction(
        string action)
    {
        var type = typeof(HXN.App).Assembly.GetType(
            "HXN.ViewModels.Keys.AssignKeyboardViewModel",
            true)!;

        var selector = Activator.CreateInstance(type)!;

        foreach (var category in Items(
            Get(selector, "Categories")))
        {
            foreach (var key in Items(
                Get(category, "DisplayKeyCodes")))
            {
                if (LinuxButtons.Translate(key) == action)
                    return key;
            }
        }

        throw new InvalidOperationException(
            "No se puede representar la accion " + action);
    }

    private static void RenderButtonTable(
        object preview,
        Dictionary<string, string> table)
    {
        var config = Get(preview, "PreviewConfig");

        if (config == null)
            return;

        var layout = ButtonLayout(config);

        // Resolver todas las acciones antes de modificar la vista.
        var plan = layout.Select(item =>
        {
            string action = table[item.Name];

            object? assigned =
                action == "default" ||
                action == "disable"
                    ? null
                    : ResolveOriginalAction(action);

            return (
                item.State,
                Macro: RestoreMacro(item.Name, item.State),
                Assigned: assigned,
                Disabled: action == "disable"
            );
        }).ToArray();

        foreach (var item in plan)
        {
            Set(item.State, "AssignedMacro", item.Macro);
            Set(item.State, "AssignedKey", item.Assigned);
            Set(item.State, "IsDisable", item.Disabled);
        }

        preview.GetType().GetMethod(
            "UpdateKeyAssignment", ButtonFlags
        )!.Invoke(preview, new object[] { 0 });
    }

    private static void RefreshOriginalButtons()
    {
        if (activeKeyPreview == null ||
            knownButtons == null ||
            !IsOurButtonPreview(activeKeyPreview))
            return;

        try
        {
            RenderButtonTable(
                activeKeyPreview, knownButtons);

            Console.WriteLine(
                "[BOTONES VISTA SINCRONIZADA]");
        }
        catch (Exception ex)
        {
            knownButtons = null;

            Console.Error.WriteLine(
                "[BOTONES VISTA ERROR] " + ex);
        }
    }

    private static void AfterOriginalKeyActivation(
        object __instance)
    {
        if (!IsOurButtonPreview(__instance))
            return;

        activeKeyPreview = __instance;

        RefreshOriginalButtons();
    }

    private static bool BeforeOriginalButtonSave(
        object __instance,
        object? __0,
        bool __1)
    {
        if (!IsOurButtonPreview(__instance))
            return true;

        // Cargar una vista no debe escribir en el raton.
        if (!__1 || __0 == null)
            return false;

        if (savingNativeButtons)
            return true;

        var owner = buttonOwner;

        if (owner == null || !owner.IsVisible)
            return false;

        activeKeyPreview = __instance;

        if (busy)
            return false;

        try
        {
            bool resetAll = explicitButtonReset;

            var desired = resetAll
                ? DefaultButtonTable()
                : CaptureButtonTable(__0);

            var desiredMacros = resetAll
                ? new List<MacroWire>()
                : CaptureMacros(__0);

            _ = ApplyDirectButtonTableAsync(
                owner, __instance, __0, desired,
                desiredMacros, resetAll);
        }
        catch (Exception ex)
        {
            RefreshOriginalButtons();

            Console.Error.WriteLine(
                "[BOTONES RECHAZADOS] " + ex.Message);

            _ = Message(owner, ex.Message);
        }

        // El guardado original se ejecutara solo tras el ACK.
        return false;
    }

    private static bool BeforeOriginalMacroSave(
        object __instance,
        object? __0,
        bool __1)
    {
        return BeforeOriginalButtonSave(
            __instance, __0, __1);
    }

    private static async Task ApplyDirectButtonTableAsync(
        Window owner,
        object preview,
        object config,
        Dictionary<string, string> desired,
        List<MacroWire> desiredMacros,
        bool resetAll = false)
    {
        if (busy)
            return;

        busy = true;

        bool resumeRgb = LinuxLiveRgb.Active;
        bool success = false;

        string? identity = null;

        var previous = knownButtons == null
            ? null
            : new Dictionary<string, string>(knownButtons);

        try
        {
            owner.IsEnabled = false;

            if (resumeRgb)
                LinuxLiveRgb.Stop();

            if (LinuxLiveRgb.Active)
                throw new InvalidOperationException(
                    "Transporte RGB ocupado");

            identity = await VerifyDevice();

            if (!owner.IsVisible ||
                !IsOurButtonPreview(preview))
                throw new InvalidOperationException(
                    "Dispositivo no disponible");

            string output = resetAll
                ? await ResetAllButtonAssignmentsAsync(identity)
                : await ApplyButtonTableAsync(
                    desired, identity, desiredMacros);

            if (knownButtons == null)
                throw new InvalidOperationException(
                    "Estado de botones desconocido");

            RenderButtonTable(preview, knownButtons);

            savingNativeButtons = true;

            try
            {
                preview.GetType().GetMethod(
                    "ApplyAndSaveKeyAssignment",
                    ButtonFlags
                )!.Invoke(
                    preview,
                    new object[] { config, true }
                );
            }
            finally
            {
                savingNativeButtons = false;
            }

            Console.WriteLine(
                "[BOTONES DIRECTOS] " + output);

            success = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[BOTONES DIRECTOS ERROR] " + ex);

            // Si el resultado es incierto, no se vuelve a escribir.
            var display = knownButtons ?? previous;

            if (display != null)
            {
                try
                {
                    RenderButtonTable(preview, display);
                }
                catch (Exception renderError)
                {
                    Console.Error.WriteLine(renderError);
                }
            }

            owner.IsEnabled = true;

            if (owner.IsVisible)
                await Message(owner,
                    ex.Message +
                    "\nNo se reintentara automaticamente.");
        }
        finally
        {
            try
            {
                if (success && resumeRgb &&
                    owner.IsVisible && identity != null &&
                    identity == await VerifyDevice())
                {
                    await LinuxLiveRgb.StartAsync(
                        devicePath!,
                        identity,
                        () => FindPanel("LightsSWControlViewModel")
                    );
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[RGB REANUDACION] " + ex.Message);
            }
            finally
            {
                owner.IsEnabled = true;
                busy = false;
            }
        }
    }
}
