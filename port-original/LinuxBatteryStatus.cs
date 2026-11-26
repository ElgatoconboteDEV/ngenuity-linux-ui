using System.Text.Json;
using Avalonia.Threading;
using HXN.Common.Device;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static DispatcherTimer? telemetryTimer;

    internal static void InitializeWirelessInfo(
        DeviceInformation info,
        JsonElement state)
    {
        if (info.WirelessInfo == null)
            throw new InvalidOperationException(
                "WirelessInfo no disponible");

        ApplyWirelessTelemetry(info, state);
    }

    private static void ApplyWirelessTelemetry(
        DeviceInformation info,
        JsonElement state)
    {
        if (state.GetProperty("device_id").GetString() !=
            (Environment.GetEnvironmentVariable("NG_EXPECTED_DEVICE_ID") ?? throw new InvalidOperationException("NG_EXPECTED_DEVICE_ID no definido")))
            throw new InvalidOperationException(
                "Identidad de telemetria inesperada");

        var wireless = info.WirelessInfo
            ?? throw new InvalidOperationException(
                "Informacion inalambrica ausente");

        bool connected = state.GetProperty(
            "connected").GetBoolean();

        int level = connected
            ? state.GetProperty("level").GetInt32()
            : -1;

        if (connected && (level < 0 || level > 100))
            throw new InvalidOperationException(
                "Porcentaje de bateria invalido");

        bool? charging = connected
            ? state.GetProperty("charging").GetInt32() switch
            {
                0 => false,
                1 => true,
                2 => null,
                _ => throw new InvalidOperationException(
                    "Estado de carga invalido")
            }
            : false;

        bool connectionChanged =
            wireless.IsConnected != connected;

        // Los setters originales emiten sus propios mensajes.
        if (wireless.IsConnected != connected)
            wireless.IsConnected = connected;

        if (wireless.BatteryLevel != level)
            wireless.BatteryLevel = level;

        if (wireless.IsCharging != charging ||
            connectionChanged)
            wireless.IsCharging = charging;

        Console.WriteLine(
            "[BATERIA ESTADO REAL] " +
            state.GetRawText()
        );
    }

    private static DeviceInformation? CurrentWirelessDevice()
    {
        if (center == null)
            return null;

        var devices = center.GetType()
            .GetMethod("GetAllDevices")!
            .Invoke(center, null);

        return Items(devices)
            .Select(d => Get(d, "DeviceInfo"))
            .OfType<DeviceInformation>()
            .FirstOrDefault(d => d.BaseId == deviceId);
    }

    private static void StartBatteryTelemetry()
    {
        telemetryTimer?.Stop();

        telemetryTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };

        telemetryTimer.Tick += (_, _) =>
        {
            _ = RefreshBatteryTelemetryAsync();
        };

        telemetryTimer.Start();
    }

    private static void StopBatteryTelemetry()
    {
        telemetryTimer?.Stop();
        telemetryTimer = null;
    }

    private static async Task RefreshBatteryTelemetryAsync()
    {
        if (busy ||
            LinuxLiveRgb.Active ||
            devicePath == null ||
            buttonOwner?.IsVisible != true)
            return;

        var info = CurrentWirelessDevice();

        if (info == null)
            return;

        string path = devicePath;

        busy = true;

        try
        {
            var state = await SettingsBridgeAsync(
                "telemetry");

            if (path != devicePath ||
                !ReferenceEquals(
                    info, CurrentWirelessDevice()) ||
                buttonOwner?.IsVisible != true)
                return;

            ApplyWirelessTelemetry(info, state);
        }
        catch (Exception ex)
        {
            // Un timeout no equivale a bateria agotada.
            Console.Error.WriteLine(
                "[TELEMETRIA NO DISPONIBLE] " +
                ex.Message
            );
        }
        finally
        {
            busy = false;
        }
    }

    internal static void ReceiveLiveBattery(
        string payload,
        string path)
    {
        if (path != devicePath ||
            buttonOwner?.IsVisible != true)
            return;

        try
        {
            var info = CurrentWirelessDevice();

            if (info == null)
                return;

            using var json = JsonDocument.Parse(payload);

            ApplyWirelessTelemetry(
                info, json.RootElement);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[TELEMETRIA RGB ERROR] " + ex.Message);
        }
    }
}
