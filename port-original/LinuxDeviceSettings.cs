using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using HarmonyLib;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static int? knownBatteryThreshold;
    private static bool updatingBatteryPanel;
    private static bool batteryTransaction;
    private static int batteryRequestVersion;

    private const BindingFlags SettingsFlags =
        BindingFlags.Instance |
        BindingFlags.Public |
        BindingFlags.NonPublic;

    private static void InstallDeviceSettings(Harmony harmony)
    {
        var type = typeof(HXN.App).Assembly.GetType(
            "HXN.ViewModels.Settings.Subpanels.LowPowerThresholdPanelViewModel",
            true
        )!;

        harmony.Patch(
            type.GetMethod("OnActivated", SettingsFlags)!,
            postfix: SettingsHook(
                nameof(AfterBatteryPanelActivated))
        );

        harmony.Patch(
            type.GetMethod(
                "OnCurrentThresholdChanged",
                SettingsFlags
            )!,
            prefix: SettingsHook(
                nameof(BeforeBatteryThresholdChanged))
        );

        Console.WriteLine(
            "[CONFIGURACION] Panel original de bateria integrado"
        );
    }

    private static HarmonyMethod SettingsHook(string name)
    {
        return new HarmonyMethod(
            typeof(LinuxSafeApply).GetMethod(
                name,
                BindingFlags.Static |
                BindingFlags.NonPublic
            )!
        );
    }

    private static bool IsOurBatteryPanel(object panel)
    {
        return center != null &&
            Get(panel, "BaseId") is ulong id &&
            id == deviceId;
    }

    private static void SetBatteryPanel(
        object panel, int? threshold)
    {
        if (!threshold.HasValue)
            return;

        updatingBatteryPanel = true;

        try
        {
            Set(panel, "CurrentThreshold", threshold);
        }
        finally
        {
            updatingBatteryPanel = false;
        }
    }

    private static void AfterBatteryPanelActivated(
        object __instance)
    {
        if (batteryTransaction ||
            !IsOurBatteryPanel(__instance))
            return;

        int version = ++batteryRequestVersion;

        knownBatteryThreshold = null;


        _ = UpdateBatterySettingsAsync(
            __instance, null, version);
    }

    private static bool BeforeBatteryThresholdChanged(
        object __instance,
        int? __0,
        int? __1)
    {
        if (!IsOurBatteryPanel(__instance))
            return true;

        if (batteryTransaction ||
            updatingBatteryPanel ||
            __0 == __1 ||
            !__1.HasValue)
            return false;

        if (__1.Value < 5 || __1.Value > 25)
            return false;

        if (!knownBatteryThreshold.HasValue)
        {
            int refreshVersion = ++batteryRequestVersion;

            _ = UpdateBatterySettingsAsync(
                __instance, null, refreshVersion);

            return false;
        }

        int version = ++batteryRequestVersion;

        _ = UpdateBatterySettingsAsync(
            __instance, __1.Value, version);

        return false;
    }

    private static async Task UpdateBatterySettingsAsync(
        object panel,
        int? desired,
        int version)
    {
        // Agrupar los cambios consecutivos del control.
        await Task.Delay(180);

        for (int attempt = 0; busy && attempt < 200; attempt++)
        {
            if (version != batteryRequestVersion)
                return;

            await Task.Delay(100);
        }

        if (version != batteryRequestVersion ||
            !IsOurBatteryPanel(panel) ||
            Get(panel, "IsActive") is not true)
            return;

        if (buttonOwner is not Window owner ||
            !owner.IsVisible)
            return;

        if (busy)
        {
            SetBatteryPanel(panel, knownBatteryThreshold);

            Console.Error.WriteLine(
                "[BATERIA] Transporte ocupado");

            return;
        }

        busy = true;
        batteryTransaction = true;

        var expectedDeviceId = deviceId;
        var expectedDevicePath = devicePath;

        bool resumeRgb = LinuxLiveRgb.Active;
        bool success = false;

        string? identity = null;

        try
        {
            owner.IsEnabled = false;

            if (resumeRgb)
                LinuxLiveRgb.Stop();

            if (LinuxLiveRgb.Active)
                throw new InvalidOperationException(
                    "Transporte RGB ocupado");

            identity = await VerifyDevice();

            Console.WriteLine(
                "[BATERIA CONTEXTO] Visible=" + owner.IsVisible +
                " Active=" + Get(panel, "IsActive") +
                " BaseId=" + Get(panel, "BaseId") +
                " Version=" + version +
                " Actual=" + batteryRequestVersion
            );

            if (!owner.IsVisible ||
                !IsOurBatteryPanel(panel) ||
                expectedDeviceId != deviceId ||
                expectedDevicePath != devicePath ||
                version != batteryRequestVersion)
                throw new InvalidOperationException(
                    "El contexto del dispositivo ha cambiado");

            JsonElement result;

            if (desired.HasValue)
            {
                int expected = knownBatteryThreshold
                    ?? throw new InvalidOperationException(
                        "Umbral anterior desconocido");

                result = await SettingsBridgeAsync(
                    "battery-alert",
                    "--expected", expected.ToString(),
                    "--value", desired.Value.ToString()
                );
            }
            else
            {
                result = await SettingsBridgeAsync("read");
            }

            if (result.GetProperty("device_id").GetString()
                != identity)
                throw new InvalidOperationException(
                    "Identidad de bateria diferente");

            if (!result.GetProperty(
                "threshold_verified").GetBoolean())
                throw new InvalidOperationException(
                    "Umbral sin verificar");

            int actual = result.GetProperty(
                "threshold").GetInt32();

            if (desired.HasValue && actual != desired.Value)
                throw new InvalidOperationException(
                    "Umbral diferente al solicitado");

            knownBatteryThreshold = actual;

            SetBatteryPanel(panel, actual);

            Console.WriteLine(
                "[BATERIA VERIFICADA] " +
                result.GetRawText()
            );

            success = true;
        }
        catch (Exception ex)
        {
            knownBatteryThreshold = null;


            Console.Error.WriteLine(
                "[BATERIA ERROR] " + ex
            );

            owner.IsEnabled = true;

            if (owner.IsVisible)
                await Message(owner, ex.Message);
        }
        finally
        {
            try
            {
                if (success && resumeRgb &&
                    owner.IsVisible &&
                    identity != null &&
                    identity == await VerifyDevice())
                {
                    await LinuxLiveRgb.StartAsync(
                        devicePath!,
                        identity,
                        () => FindPanel(
                            "LightsSWControlViewModel")
                    );
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[RGB REANUDACION] " + ex.Message
                );
            }
            finally
            {
                owner.IsEnabled = true;
                batteryTransaction = false;
                busy = false;
            }
        }
    }
}
