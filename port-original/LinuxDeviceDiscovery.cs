using System.Text.Json;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Threading;
using CommunicationHub;
using HXN.Common.Device.Enums;

using DeviceInfo = HXN.Common.Device.DeviceInformation;

namespace LinuxOriginal;

internal static class LinuxDeviceDiscovery
{
    private static string Cli =>
        Environment.GetEnvironmentVariable("NG_CLI")
        ?? throw new InvalidOperationException("NG_CLI no definido");

    private static readonly Dictionary<ulong, string> Devices = new();

    internal static readonly SemaphoreSlim CliLock = new(1, 1);

    public static async Task<string> ExecuteAsync(
        params string[] arguments)
    {

        var command = arguments;

        if (command.Length >= 2 && command[0] == "-d")
        {
            if (command[1] != "pulsefire-haste-2-pro")
                throw new InvalidOperationException(
                    "Modelo no autorizado");

            command = command.Skip(2).ToArray();
        }

        string[] reads =
        {
            "devices", "status", "dpi",
            "liftoff", "brightness", "lighting", "button"
        };

        if (command.Length != 1 || !reads.Contains(command[0]))
            throw new InvalidOperationException(
                "Escritura automatica bloqueada: " +
                string.Join(" ", arguments));


        await CliLock.WaitAsync();

        try
        {
            return await ExecuteCoreAsync(arguments);
        }
        finally
        {
            CliLock.Release();
        }
    }


    internal static async Task<string> ExecuteConfirmedAsync(
        params string[] arguments)
    {
        string[] allowed =
        {
            "dpi", "polling", "liftoff",
            "button", "battery-alert"
        };

        if (arguments.Length < 2 ||
            !allowed.Contains(arguments[0]) ||
            arguments.Contains("--save") ||
            arguments.Contains("--force"))
            throw new InvalidOperationException(
                "Operacion no autorizada");

        await CliLock.WaitAsync();

        try
        {
            Console.WriteLine(
                "[ESCRITURA EXPLICITA] " +
                string.Join(" ", arguments));

            return await ExecuteCoreAsync(
                new[] { "-d", "pulsefire-haste-2-pro" }
                    .Concat(arguments).ToArray()
            );
        }
        finally
        {
            CliLock.Release();
        }
    }

    private static async Task<string> ExecuteCoreAsync(
        params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = Cli,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        info.Environment.Remove("PYTHONPATH");

        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException(
                "No se pudo iniciar ngenuity");

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();

        using var timeout =
            new CancellationTokenSource(TimeSpan.FromSeconds(20));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new TimeoutException("Tiempo de espera del CLI");
        }

        string output = await stdout;
        string error = await stderr;

        Console.WriteLine(
            "[CLI] " + string.Join(" ", arguments));

        Console.WriteLine(output);

        if (!string.IsNullOrWhiteSpace(error))
            Console.Error.WriteLine(error);

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"CLI devolvio {process.ExitCode}: {error}");

        return output;
    }

    public static async Task RefreshAsync()
    {
        try
        {
            string output = await ExecuteAsync("devices");

            var matches = Regex.Matches(
                output,
                @"(?m)^(/dev/hidraw\d+)[^\r\n]*\r?\n[^\r\n]*USB:\s*([0-9a-fA-F]{4}):([0-9a-fA-F]{4})"
            );

            foreach (Match match in matches)
            {
                string path = match.Groups[1].Value;
                uint vid = Convert.ToUInt32(
                    match.Groups[2].Value, 16);

                uint pid = Convert.ToUInt32(
                    match.Groups[3].Value, 16);

                Console.WriteLine(
                    $"[DETECTADO] {path} {vid:X4}:{pid:X4}");

                if (vid == 0x03F0 && pid == 0x0CBD)
                {
                    var telemetry =
                        await LinuxSafeApply.SettingsBridgeForPathAsync(
                            path, "telemetry");

                    await Dispatcher.UIThread.InvokeAsync(
                        () => RegisterHaste2Pro(
                            path, vid, pid, telemetry)
                    );
                }
                else
                {
                    Console.WriteLine(
                        "[PENDIENTE] Modelo sin adaptador grafico");
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[DISCOVERY] " + ex);
        }
    }

    private static void InitializeFirmwareInfo(
        DeviceInfo device, JsonElement telemetry)
    {
        if (!telemetry.TryGetProperty("firmware", out var fw) ||
            fw.ValueKind != JsonValueKind.Object)
        {
            Console.Error.WriteLine("[FIRMWARE] Sin datos verificados");
            return;
        }

        try
        {
            uint primaryPid = fw.GetProperty("primary_pid").GetUInt32();
            uint secondaryPid = fw.GetProperty("secondary_pid").GetUInt32();
            uint primary = fw.GetProperty("primary_version").GetUInt32();
            uint secondary = fw.GetProperty("secondary_version").GetUInt32();
            int working = fw.GetProperty("working_state").GetInt32();
            var state = (MainHIDSourceWorkingState)working;

            if (primaryPid != 0x0CBD || secondaryPid != 0x0ABD ||
                primary > 0xFFFF || secondary > 0xFFFF ||
                !Enum.IsDefined(typeof(MainHIDSourceWorkingState), state) ||
                (working == 0 && state != MainHIDSourceWorkingState.PrimaryDevice) ||
                (state == MainHIDSourceWorkingState.PrimaryDevice
                    ? primaryPid : secondaryPid) != device.PID)
                throw new InvalidOperationException("Identidad de firmware no coincide");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var secondaryField = typeof(DeviceInfo).GetField(
                "<SecondaryFirmwareVersion>k__BackingField", flags)
                ?? throw new MissingFieldException("SecondaryFirmwareVersion");
            var stateField = typeof(DeviceInfo).GetField(
                "<WorkingState>k__BackingField", flags)
                ?? throw new MissingFieldException("WorkingState");

            secondaryField.SetValue(device, secondary);
            stateField.SetValue(device, state);
            device.UpdatePrimaryFirmwareVersion(primary);

            Console.WriteLine($"[FIRMWARE REAL] Primario={primary:X4} " +
                $"Secundario={secondary:X4} Estado={state}");
            if (primary == 0 || secondary == 0)
                Console.Error.WriteLine("[FIRMWARE] Una version no esta disponible en esta respuesta");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[FIRMWARE NO DISPONIBLE] " + ex.Message);
        }
    }

    private static void RegisterHaste2Pro(
        string path, uint vid, uint pid,
        JsonElement telemetry)
    {
        ulong id = ((ulong)vid << 32) | pid;

        if (Devices.ContainsKey(id))
            return;

        var features = new List<ConfigFeature>
        {
            ConfigFeature.Lights,
            ConfigFeature.Keys,
            ConfigFeature.Sensor,
            ConfigFeature.Settings
        };

        features.Sort();

        var device = new DeviceInfo(
            id,
            vid,
            pid,
            ProductCategory.Mouse,
            Products.PulsefireHaste2Pro,
            CountryCode.Unknown,
            SKUColor.BlackBlack,
            features,
            false
        );


        bool wireless = pid == 0x0CBD;

        var dongleField = typeof(DeviceInfo).GetField(
            "<IsDongle>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic
        ) ?? throw new MissingFieldException("IsDongle");

        dongleField.SetValue(device, wireless);

        LinuxSafeApply.InitializeWirelessInfo(
            device, telemetry);
        InitializeFirmwareInfo(device, telemetry);

        var wirelessField = typeof(DeviceInfo).GetField(
            "<IsWirelessProduct>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic
        ) ?? throw new MissingFieldException("IsWirelessProduct");

        wirelessField.SetValue(device, wireless);

        Console.WriteLine(
            "[BATERIA] Registro inalambrico real habilitado");

        Console.WriteLine(
            wireless
                ? "[MODO] Receptor inalambrico 4K"
                : "[MODO] USB cableado 1K"
        );

        var deviceIdField = typeof(DeviceInfo).GetField(
            "<DeviceId>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic
        );

        deviceIdField?.SetValue(
            device, id.ToString("X16"));

        var original = typeof(HXN.App).Assembly;

        const BindingFlags flags =
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance |
            BindingFlags.Static;

        var storageType = original.GetType(
            "HXN.Commons.StorageCenter", true)!;

        var storageCenter = storageType
            .GetProperty("Instance", flags)!
            .GetValue(null)!;

        var getStorage = storageType.GetMethod(
            "GetDeviceStorage",
            flags,
            null,
            new[] { typeof(DeviceInfo) },
            null
        )!;

        var storage = getStorage.Invoke(
            storageCenter,
            new object[] { device }
        )!;

        var displayNameProperty = storage.GetType()
            .GetProperty("DeviceDisplayName", flags)!;

        var storedDisplayName =
            displayNameProperty.GetValue(storage) as string;

        if (string.IsNullOrWhiteSpace(storedDisplayName) ||
            string.Equals(
                storedDisplayName,
                "Pulsefire Haste 2 Pro [sin sincronizar]",
                StringComparison.OrdinalIgnoreCase))
        {
            displayNameProperty.SetValue(
                storage,
                "Pulsefire Haste 2 Pro"
            );
        }

        Console.WriteLine("[OK] StorageCenter");

        var centerType = original.GetType(
            "HXN.Commons.HXCenter", true)!;

        var center = centerType
            .GetProperty("Instance", flags)!
            .GetValue(null)!;

        Console.WriteLine("[OK] HXCenter");

        var register = center.GetType().GetMethod(
            "SafeAddDevice",
            BindingFlags.Instance |
            BindingFlags.NonPublic
        ) ?? throw new MissingMethodException(
            "HXCenter.SafeAddDevice");

        register.Invoke(center, new object[] { device });

        Devices.Add(id, path);
        LinuxSafeApply.Attach(center, id, path);


        Console.WriteLine(
            "[ORIGINAL] Pulsefire Haste 2 Pro incorporado");

        Console.WriteLine(
            "[ORIGINAL] Navegacion y vistas originales creadas");

        Console.WriteLine(
            "[DISCOVERY] Registro completado; sincronizacion inicial pendiente");
    }

    public static string GetPath(ulong id)
    {
        return Devices[id];
    }
}
