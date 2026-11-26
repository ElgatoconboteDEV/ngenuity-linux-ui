using System.Reflection;
using Avalonia.Threading;
using HarmonyLib;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static DispatcherTimer? automaticRgbTimer;
    private static bool automaticRgbReady;
    private static bool automaticRgbPending;
    private static bool rgbSoftwareSelected;
    private static bool rgbAutonomousBrightnessNotice;
    private static object? rgbEditorPanel;
    private static bool rgbBeforeEditor;
    private static bool rgbEditorSelectionChanged;

    private static void InstallAutomaticRgb(Harmony harmony)
    {
        var type = typeof(HXN.App).Assembly.GetType(
            "HXN.ViewModels.Lights.Controls.LightsSWControlViewModel", true)!;

        foreach (string name in new[] { "OnIsLightsOnChanged",
            "OnCurrentPresetChanged", "OnGlobalBrightnessChanged",
            "NewPreset", "EditPreset" })
        {
            var method = type.GetMethod(name, BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(type.FullName, name);

            bool editor = name is "NewPreset" or "EditPreset";
            var callback = new HarmonyMethod(typeof(LinuxSafeApply).GetMethod(
                editor ? nameof(BeforeOriginalRgbEditor) : nameof(AfterOriginalRgbChange),
                BindingFlags.Static | BindingFlags.NonPublic)!);

            if (editor)
                harmony.Patch(method, prefix: callback);
            else
                harmony.Patch(method, postfix: callback);

            Console.WriteLine("[RGB EVENTO ORIGINAL] " + name);
        }
    }

    private static void ResetAutomaticRgb()
    {
        StopAutomaticRgb();
        LinuxLiveRgb.Stop();
        LinuxLiveRgb.LoadPreset(null);
        rgbSoftwareSelected = false;
        rgbAutonomousBrightnessNotice = false;
        rgbEditorPanel = null;
    }

    private static void StopAutomaticRgb()
    {
        automaticRgbReady = false;
        automaticRgbPending = false;
        automaticRgbTimer?.Stop();
        automaticRgbTimer = null;
        rgbEditorPanel = null;
    }

    private static void InitializeAutomaticRgb()
    {
        var panel = FindPanel("LightsSWControlViewModel");
        if (panel == null)
            return;

        // We have not activated a software effect; the original switch
        // represents the autonomous lighting in this session.
        if (Get(panel, "IsLightsOn") is false)
            Set(panel, "IsLightsOn", true);

        LinuxLiveRgb.LoadPreset(null);
        rgbSoftwareSelected = false;
        automaticRgbPending = false;
        automaticRgbReady = true;
        automaticRgbTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        automaticRgbTimer.Tick += (_, _) =>
        {
            FinishRgbEditorIfClosed();
            _ = ReconcileAutomaticRgbAsync();
        };
        automaticRgbTimer.Start();
        Console.WriteLine("[RGB AUTOMATICO] Inicio autonomo, sin fotogramas");
    }

    private static bool IsAutomaticRgbPanel(object instance)
    {
        return automaticRgbReady && buttonOwner?.IsVisible == true &&
            ReferenceEquals(instance, FindPanel("LightsSWControlViewModel"));
    }

    private static void BeforeOriginalRgbEditor(
        object __instance, MethodBase __originalMethod, object[] __args)
    {
        if (!IsAutomaticRgbPanel(__instance) || busy)
            return;

        // New/Edit are explicit UI commands, not background initialization.
        rgbEditorPanel = __instance;
        rgbBeforeEditor = rgbSoftwareSelected;
        rgbEditorSelectionChanged = false;
        rgbSoftwareSelected = true;
        LinuxLiveRgb.LoadPreset(__originalMethod.Name == "EditPreset" &&
            __args.Length == 1 ? __args[0] : null);
        automaticRgbPending = true;
    }

    private static void AfterOriginalRgbChange(
        object __instance, MethodBase __originalMethod)
    {
        if (!IsAutomaticRgbPanel(__instance))
            return;

        switch (__originalMethod.Name)
        {
            case "OnCurrentPresetChanged":
                if (Get(__instance, "IsActive") is not true &&
                    !ReferenceEquals(rgbEditorPanel, __instance))
                    return;

                if (ReferenceEquals(rgbEditorPanel, __instance))
                    rgbEditorSelectionChanged = true;

                var preset = Get(__instance, "CurrentPreset");
                rgbSoftwareSelected = preset != null;
                LinuxLiveRgb.LoadPreset(preset);
                automaticRgbPending = true;
                break;

            case "OnIsLightsOnChanged":
                if (Get(__instance, "IsLightsOn") is true &&
                    rgbEditorPanel == null)
                    LinuxLiveRgb.LoadPreset(rgbSoftwareSelected
                        ? Get(__instance, "CurrentPreset") : null);
                automaticRgbPending = true;
                break;

            case "OnGlobalBrightnessChanged":
                if (!LinuxLiveRgb.HasEffects &&
                    Get(__instance, "IsLightsOn") is true &&
                    !rgbAutonomousBrightnessNotice)
                {
                    rgbAutonomousBrightnessNotice = true;
                    Console.WriteLine("[RGB BRILLO AUTONOMO NO APLICADO] " +
                        "El firmware no modifica la intensidad del efecto interno. " +
                        "El deslizador controla los efectos de software.");
                }
                break;
        }
    }

    private static void ObserveAutomaticRgb(string method, object[] args)
    {
        // Outside the editor only the original preset selection callback
        // authorizes a new software effect. Background hub calls do not.
        if (!automaticRgbReady || rgbEditorPanel == null || !rgbSoftwareSelected)
            return;

        if (method is "InsertEffectToService" or "RemoveEffectToService" or
            "UpdateEffectToService" or "ClearAllEffectsToService" or
            "ReplaceAllEffectsToService")
        {
            LinuxLiveRgb.Observe(method, args);
            automaticRgbPending = true;
        }
    }

    private static void FinishRgbEditorIfClosed()
    {
        if (rgbEditorPanel == null)
            return;

        var panel = rgbEditorPanel;
        var field = panel.GetType().GetField("_isEditing",
            BindingFlags.Instance | BindingFlags.NonPublic);

        if (field?.GetValue(panel) is not false)
            return;

        if (!rgbEditorSelectionChanged)
            rgbSoftwareSelected = rgbBeforeEditor;

        rgbEditorPanel = null;
        LinuxLiveRgb.LoadPreset(rgbSoftwareSelected
            ? Get(panel, "CurrentPreset") : null);
        automaticRgbPending = true;
    }

    private static async Task ReconcileAutomaticRgbAsync()
    {
        if (!automaticRgbReady || !automaticRgbPending || busy ||
            devicePath == null || buttonOwner?.IsVisible != true)
            return;

        automaticRgbPending = false;
        var panel = FindPanel("LightsSWControlViewModel");

        if (!LinuxLiveRgb.NeedsStream(panel))
        {
            if (LinuxLiveRgb.Active)
                LinuxLiveRgb.Stop();
            Console.WriteLine("[RGB AUTONOMO] Sin fotogramas de software");
            return;
        }

        if (LinuxLiveRgb.Active)
            return;

        busy = true;
        string path = devicePath;
        try
        {
            string identity = await VerifyDevice();
            if (!automaticRgbReady || path != devicePath ||
                buttonOwner?.IsVisible != true)
                return;

            await LinuxLiveRgb.StartAsync(path, identity,
                () => FindPanel("LightsSWControlViewModel"));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[RGB AUTOMATICO ERROR] " + ex);
        }
        finally
        {
            busy = false;
        }
    }
}
