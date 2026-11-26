using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using DeviceInfo = HXN.Common.Device.DeviceInformation;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static bool SpanishUi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es";

    private static void InstallLinuxDeviceManager(Harmony harmony)
    {
        var asm = typeof(HXN.App).Assembly;
        var manager = asm.GetType("HXN.ViewModels.General.DeviceManager.DeviceManagerViewModel", true)!;
        var detail = asm.GetType("HXN.ViewModels.General.DeviceManager.DeviceInformationViewModel", true)!;
        var hub = asm.GetType("HXN.IPC.Managers.CommunicationHubManager", true)!;
        var panel = asm.GetType("HXN.ViewModels.Settings.Subpanels.DevicePanelViewModel", true)!;
        var resources = asm.GetType("HXN.Assets.Languages.Resources", true)!;
        void Prefix(Type type, string original, string patch)
        {
            harmony.Patch(AccessTools.Method(type, original)
                ?? throw new MissingMethodException(type.FullName, original),
                prefix: new HarmonyMethod(AccessTools.Method(typeof(LinuxSafeApply), patch)));
        }
        Prefix(manager, "CheckFirmware", nameof(CheckLinuxFirmware));
        Prefix(detail, "UpdateFirmware", nameof(BlockLinuxFirmwareUpdate));
        Prefix(hub, "StartFirmwareUpdate", nameof(BlockLinuxFirmwareTransport));
        Prefix(panel, "OpenWebLink", nameof(OpenLinuxSupport));
        harmony.Patch(AccessTools.Method(detail, "AddDetailComponent")!,
            postfix: new HarmonyMethod(AccessTools.Method(typeof(LinuxSafeApply), nameof(AddLinuxFirmwareComponents))));
        harmony.Patch(AccessTools.PropertyGetter(resources, "WindowsMouseProperties")!,
            prefix: new HarmonyMethod(AccessTools.Method(typeof(LinuxSafeApply), nameof(LinuxMousePropertiesLabel))));
        Console.WriteLine("[ADMINISTRADOR LINUX] Informacion local; actualizaciones bloqueadas");
    }

    private static bool CheckLinuxFirmware(object __instance)
    {
        Set(__instance, "IsLoading", false);
        foreach (var vm in Items(Get(__instance, "DeviceViewModels")))
        {
            Set(vm, "NewFirmwareIsAvailable", false);
            foreach (var row in Items(Get(vm, "Components")))
                Set(row, "StatusText", SpanishUi ? "Sin comprobar" : "Not checked");
        }
        Console.WriteLine("[FIRMWARE] Consulta de actualizaciones no disponible en Linux");
        return false;
    }

    private static bool BlockLinuxFirmwareUpdate()
    {
        Console.WriteLine("[FIRMWARE BLOQUEADO] Actualizacion no implementada");
        return false;
    }

    private static bool BlockLinuxFirmwareTransport(ref bool __result)
    {
        __result = false;
        return BlockLinuxFirmwareUpdate();
    }

    private static void AddLinuxFirmwareComponents(object __instance, DeviceInfo __0)
    {
        if (__0.BaseId != deviceId || __0.PID != 0x0CBD || __0.VID != 0x03F0 ||
            __0.WorkingState.ToString() != "PrimaryDevice" ||
            __0.PrimaryFirmwareVersion == 0 || __0.SecondaryFirmwareVersion == 0)
            return;
        if (Get(__instance, "Components") is not IList rows || rows.Count != 1)
            return;
        var primary = rows[0]!;
        string Format(uint version) => string.Join(".", version.ToString("X4").ToCharArray());
        string status = SpanishUi ? "Sin comprobar" : "Not checked";
        // Only the real registered transport has a BaseId. The secondary
        // firmware is a read-only component, not a second logical device.
        var secondary = Activator.CreateInstance(primary.GetType(), nonPublic: true)
            ?? throw new InvalidOperationException("FirmwareStatusItem no disponible");
        Set(secondary, "BaseId", null);
        Set(secondary, "Component", SpanishUi ? "Firmware del ratón" : "Mouse Firmware");
        Set(secondary, "Pid", "0ABD");
        Set(secondary, "Version", Format(__0.SecondaryFirmwareVersion));
        Set(secondary, "Status", Get(primary, "Status"));
        Set(secondary, "StatusText", status);
        Set(primary, "Component", SpanishUi ? "Firmware del receptor" : "Dongle Firmware");
        Set(primary, "StatusText", status);
        rows.Add(secondary);
        Console.WriteLine($"[ADMINISTRADOR FIRMWARE] Receptor={Format(__0.PrimaryFirmwareVersion)} Raton={Format(__0.SecondaryFirmwareVersion)}");
    }

    private static bool OpenLinuxSupport(string __0)
    {
        if (__0 != "https://hyperx.com/pages/support")
            return true;
        try
        {
            var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
            start.ArgumentList.Add(__0);
            using var process = Process.Start(start);
            Console.WriteLine("[SOPORTE LINUX] " + __0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[SOPORTE ERROR] " + ex.Message);
            if (buttonOwner?.IsVisible == true)
                _ = Message(buttonOwner, ex.Message);
        }
        return false;
    }

    private static bool LinuxMousePropertiesLabel(ref string __result)
    {
        __result = SpanishUi ? "Propiedades del ratón de Linux" : "Linux mouse properties";
        return false;
    }
}
