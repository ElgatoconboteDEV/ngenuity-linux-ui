using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static int? knownLiftOff;
    private static int? actualMotionSync;
    private static int? actualAngleSnap;

    private sealed record AdvancedState(
        int? LiftOff,
        bool? MotionSync,
        bool? AngleSnap
    );

    private static async Task<JsonElement> SensorBridgeAsync(
        params string[] arguments)
    {
        string root = Environment.GetEnvironmentVariable(
            "NG_CLI_ROOT") ?? throw new InvalidOperationException(
                "NG_CLI_ROOT no definido");

        string script = Environment.GetEnvironmentVariable(
            "NG_SENSOR_BRIDGE") ?? throw new InvalidOperationException(
                "NG_SENSOR_BRIDGE no definido");

        if (devicePath == null)
            throw new InvalidOperationException(
                "Dispositivo no asociado");

        await LinuxDeviceDiscovery.CliLock.WaitAsync();

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(root, ".venv/bin/python"),
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            info.Environment.Remove("PYTHONPATH");
            info.ArgumentList.Add(script);

            foreach (string argument in arguments)
                info.ArgumentList.Add(argument);

            info.ArgumentList.Add("--expected-path");
            info.ArgumentList.Add(devicePath);

            using var process = Process.Start(info)
                ?? throw new InvalidOperationException(
                    "No se pudo iniciar el adaptador del sensor");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(20));

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(true);

                await process.WaitForExitAsync();

                throw new TimeoutException(
                    "Tiempo de espera del sensor");
            }

            string output = await stdout;
            string error = await stderr;

            if (process.ExitCode != 0)
                throw new InvalidOperationException(error);

            Console.WriteLine("[SENSOR BRIDGE] " + output.Trim());

            using var json = JsonDocument.Parse(output);

            return json.RootElement.Clone();
        }
        finally
        {
            LinuxDeviceDiscovery.CliLock.Release();
        }
    }

    private static AdvancedState GetAdvancedState(object sensor)
    {
        int? lift = Get(
            Get(sensor, "SelectedLiftOffDistanceItem"),
            "TargetType")?.ToString() switch
        {
            "Lift1mm" => 0,
            "Lift2mm" => 2,
            _ => null
        };

        return new AdvancedState(
            lift,
            Get(sensor, "MotionSyncEnable") as bool?,
            Get(sensor, "AngleSnapEnable") as bool?
        );
    }

    private static void UpdateAdvancedPanel(
        object sensor, JsonElement data)
    {
        actualMotionSync = data.GetProperty(
            "motion_sync").GetInt32();

        actualAngleSnap = data.GetProperty(
            "angle_snap").GetInt32();

        Set(sensor, "IsMotionSyncSupported", true);
        Set(sensor, "IsAngleSnapSupported", true);
        Set(sensor, "IsAngleTuneSupported", false);

        Set(sensor, "MotionSyncEnable", actualMotionSync == 1);
        Set(sensor, "AngleSnapEnable", actualAngleSnap == 1);

        object? liftItem = null;

        if (knownLiftOff.HasValue)
        {
            string target = knownLiftOff == 2
                ? "Lift2mm"
                : "Lift1mm";

            liftItem = Items(
                Get(sensor, "LiftOffDistanceItems"))
                .FirstOrDefault(item =>
                    Get(item, "TargetType")?.ToString() == target);
        }

        Set(sensor, "SelectedLiftOffDistanceItem", liftItem);

        Console.WriteLine(
            $"[MOTION SYNC REAL] {actualMotionSync}");

        Console.WriteLine(
            $"[ANGLE SNAP REAL] {actualAngleSnap}");

        Console.WriteLine(
            "[LIFT-OFF INFORMADO] " +
            data.GetProperty("lift_off_reported").GetInt32());

        Console.WriteLine(
            "[LIFT-OFF SESION] " +
            (knownLiftOff.HasValue
                ? (knownLiftOff == 2 ? "2 mm" : "1 mm")
                : "Desconocido. Seleccionar distancia."));
    }

    private static Operation? AdvancedGesture(
        AdvancedState before, AdvancedState after)
    {
        var changes = new List<Operation>();

        if (before.LiftOff != after.LiftOff &&
            after.LiftOff is int lift)
        {
            changes.Add(new Operation(
                "Cambiar lift-off",
                new[] { "sensor", "lift_off", lift.ToString() }
            ));
        }

        if (before.MotionSync != after.MotionSync &&
            after.MotionSync is bool motion)
        {
            changes.Add(new Operation(
                "Cambiar Motion Sync",
                new[] { "sensor", "motion_sync", motion ? "1" : "0" }
            ));
        }

        if (before.AngleSnap != after.AngleSnap &&
            after.AngleSnap is bool snap)
        {
            changes.Add(new Operation(
                "Cambiar Angle Snap",
                new[] { "sensor", "angle_snap", snap ? "1" : "0" }
            ));
        }

        return changes.Count == 1 ? changes[0] : null;
    }

    private static async Task<string> ApplyAdvancedAsync(
        string[] arguments, string identity)
    {
        if (arguments.Length != 3 ||
            !int.TryParse(arguments[2], out int value))
            throw new InvalidOperationException(
                "Operacion de sensor invalida");

        string field = arguments[1];

        if (field != "lift_off" &&
            field != "motion_sync" &&
            field != "angle_snap")
            throw new InvalidOperationException(
                "Campo de sensor no permitido");

        if (field == "lift_off" && value != 0 && value != 2)
            throw new InvalidOperationException(
                "Distancia invalida");

        if (field != "lift_off" && value != 0 && value != 1)
            throw new InvalidOperationException(
                "Estado invalido");

        if (identity != await VerifyDevice())
        {
            knownLiftOff = null;

            throw new InvalidOperationException(
                "La identidad del raton ha cambiado");
        }

        var sensor = FindPanel("SensorControlViewModel")
            ?? throw new InvalidOperationException(
                "Panel de sensor no encontrado");

        if (field != "lift_off" && !knownLiftOff.HasValue)
        {
            UpdateAdvancedPanel(
                sensor, await SensorBridgeAsync("read"));

            throw new InvalidOperationException(
                "Selecciona primero 1 mm o 2 mm. " +
                "El firmware no informa de la distancia efectiva.");
        }

        var command = new List<string>
        {
            "set",
            "--field", field,
            "--value", value.ToString()
        };

        if (knownLiftOff is int known)
        {
            command.Add("--known-lift-off");
            command.Add(known.ToString());
        }

        try
        {
            Console.WriteLine(
                $"[SENSOR ESCRITURA EXPLICITA] {field}={value}");

            var result = await SensorBridgeAsync(command.ToArray());

            if (!result.GetProperty("acknowledged").GetBoolean() ||
                !result.GetProperty("readable_fields_verified").GetBoolean())
                throw new InvalidOperationException(
                    "Escritura no confirmada");

            knownLiftOff = result.GetProperty(
                "lift_off_applied").GetInt32();

            UpdateAdvancedPanel(sensor, result);

            if (field == "lift_off")
            {
                string distance = knownLiftOff == 2
                    ? "2 mm"
                    : "1 mm";

                Console.WriteLine(
                    "[LIFT-OFF ACK] " + distance);

                return
                    "Lift-off solicitado: " + distance +
                    "\nComando aceptado por el dispositivo." +
                    "\nLa lectura del firmware no verifica " +
                    "la distancia efectiva.";
            }

            Console.WriteLine(
                $"[SENSOR VERIFICADO] {field}={value}");

            return $"Configuracion verificada: {field}={value}";
        }
        catch
        {
            // Una escritura interrumpida puede tener efecto.
            // No reutilizamos una distancia que ya es incierta.
            knownLiftOff = null;

            try
            {
                UpdateAdvancedPanel(
                    sensor, await SensorBridgeAsync("read"));
            }
            catch
            {
                actualMotionSync = null;
                actualAngleSnap = null;

                Set(sensor, "SelectedLiftOffDistanceItem", null);
                Set(sensor, "MotionSyncEnable", null);
                Set(sensor, "AngleSnapEnable", null);
            }

            throw;
        }
    }

    private static async Task ApplyDirectAdvancedAsync(
        Window owner, Operation operation)
    {
        if (busy || !sensorReady)
            return;

        busy = true;

        bool resumeRgb = LinuxLiveRgb.Active;
        bool success = false;
        string? identity = null;

        try
        {
            if (resumeRgb)
                LinuxLiveRgb.Stop();

            if (LinuxLiveRgb.Active)
                throw new InvalidOperationException(
                    "No se pudo liberar el transporte RGB");

            identity = await VerifyDevice();

            if (!owner.IsVisible)
                return;

            string output = await ApplyAdvancedAsync(
                operation.Arguments, identity);

            Console.WriteLine("[SENSOR DIRECTO] " + output);

            success = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[SENSOR DIRECTO ERROR] " + ex);

            if (owner.IsVisible)
                await Message(owner, ex.Message);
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
                busy = false;
            }
        }
    }

    private static async Task CollectAdvancedAsync(
        object sensor,
        List<Operation> operations,
        List<string> notes)
    {
        var data = await SensorBridgeAsync("read");

        actualMotionSync = data.GetProperty(
            "motion_sync").GetInt32();

        actualAngleSnap = data.GetProperty(
            "angle_snap").GetInt32();

        var desired = GetAdvancedState(sensor);

        if (!knownLiftOff.HasValue)
        {
            notes.Add(
                "Lift-off efectivo desconocido. " +
                "Selecciona primero la distancia.");

            operations.Add(new Operation(
                "Establecer lift-off: 1 mm",
                new[] { "sensor", "lift_off", "0" }));

            operations.Add(new Operation(
                "Establecer lift-off: 2 mm",
                new[] { "sensor", "lift_off", "2" }));

            return;
        }

        notes.Add(
            "Ultimo lift-off aceptado en esta sesion: " +
            (knownLiftOff == 2 ? "2 mm" : "1 mm"));

        if (desired.LiftOff is int lift &&
            lift != knownLiftOff)
        {
            operations.Add(new Operation(
                "Cambiar lift-off: " + (lift == 2 ? "2 mm" : "1 mm"),
                new[] { "sensor", "lift_off", lift.ToString() }));
        }

        if (desired.MotionSync is bool motion &&
            (motion ? 1 : 0) != actualMotionSync)
        {
            operations.Add(new Operation(
                "Motion Sync: " + (motion ? "ON" : "OFF"),
                new[] { "sensor", "motion_sync", motion ? "1" : "0" }));
        }

        if (desired.AngleSnap is bool snap &&
            (snap ? 1 : 0) != actualAngleSnap)
        {
            operations.Add(new Operation(
                "Angle Snap: " + (snap ? "ON" : "OFF"),
                new[] { "sensor", "angle_snap", snap ? "1" : "0" }));
        }
    }
}
