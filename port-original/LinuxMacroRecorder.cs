using System.Reflection;
using Avalonia.Controls;
using HarmonyLib;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static void InstallMacroRecorder(Harmony harmony)
    {
        if (!OperatingSystem.IsLinux())
            return;

        const BindingFlags flags =
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic;

        var assembly = Assembly.Load("NGENUITY.Controls");

        var panel = assembly.GetType(
            "HXN.Controls.Macros.MacroPanel",
            throwOnError: true
        )!;

        var constructor = panel.GetConstructor(
            flags,
            null,
            Type.EmptyTypes,
            null
        ) ?? throw new MissingMethodException(
            "MacroPanel constructor"
        );

        harmony.Patch(
            constructor,
            postfix: new HarmonyMethod(
                typeof(LinuxSafeApply).GetMethod(
                    nameof(EnableOriginalMacroRecorder),
                    BindingFlags.Static |
                    BindingFlags.NonPublic
                )!
            )
        );

        var recording = panel.GetMethod(
            "StartOrStopRecording", flags
        ) ?? throw new MissingMethodException(
            "StartOrStopRecording"
        );

        harmony.Patch(
            recording,
            postfix: new HarmonyMethod(
                typeof(LinuxSafeApply).GetMethod(
                    nameof(ObserveOriginalRecording),
                    BindingFlags.Static |
                    BindingFlags.NonPublic
                )!
            )
        );

        Console.WriteLine(
            "[MACRO RECORD] Grabador original habilitado en Linux"
        );
    }

    private static void EnableOriginalMacroRecorder(
        object __instance)
    {
        var field = __instance.GetType().GetField(
            "PART_Record",
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic
        );

        if (field?.GetValue(__instance) is not Control record)
            throw new InvalidOperationException(
                "No se encontro el boton Record original"
            );

        record.IsEnabled = true;

        Console.WriteLine(
            "[MACRO RECORD] Boton original habilitado"
        );
    }

    private static void ObserveOriginalRecording(
        object __instance)
    {
        bool recording =
            Get(__instance, "IsRecording") is true;

        int count = Items(
            Get(__instance, "Macros")
        ).Count();

        Console.WriteLine(
            "[MACRO RECORD] " +
            (recording ? "Grabando" : "Detenido") +
            " | Eventos: " + count
        );
    }
}
