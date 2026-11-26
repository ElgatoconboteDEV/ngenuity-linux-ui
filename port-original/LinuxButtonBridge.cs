
using System.Diagnostics;
using System.Text.Json;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static Dictionary<string, string>? knownButtons;

    private static async Task<JsonElement> ButtonBridgeAsync(
        params string[] arguments)
    {
        string root = Environment.GetEnvironmentVariable(
            "NG_CLI_ROOT") ?? throw new InvalidOperationException(
                "NG_CLI_ROOT no definido");

        string script = Environment.GetEnvironmentVariable(
            "NG_BUTTON_BRIDGE") ?? throw new InvalidOperationException(
                "NG_BUTTON_BRIDGE no definido");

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
                    "No se pudo iniciar el adaptador de botones");

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(180));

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
                    "Tiempo de espera de botones");
            }

            string output = await stdout;
            string error = await stderr;

            if (process.ExitCode != 0)
                throw new InvalidOperationException(error);

            Console.WriteLine("[BUTTON BRIDGE] " + output.Trim());

            using var json = JsonDocument.Parse(output);

            return json.RootElement.Clone();
        }
        finally
        {
            LinuxDeviceDiscovery.CliLock.Release();
        }
    }


    private static Dictionary<string, string> DecodeButtonTable(
        JsonElement table)
    {
        return JsonSerializer.Deserialize<Dictionary<string, string>>(
            table.GetRawText())
            ?? throw new InvalidOperationException(
                "Tabla de botones invalida");
    }

    private static async Task SynchronizeButtonsAsync()
    {
        knownButtons = null;
        knownMacros = null;

        try
        {
            var state = await ButtonBridgeAsync("read");
            AcceptMacros(state);

            if (!state.GetProperty("content_verified").GetBoolean())
            {
                Console.WriteLine(
                    "[BOTONES] Contenido desconocido. " +
                    "Escrituras bloqueadas.");

                return;
            }

            knownButtons = DecodeButtonTable(
                state.GetProperty("buttons"));

            RefreshOriginalButtons();

            Console.WriteLine(
                "[BOTONES SINCRONIZADOS] " +
                JsonSerializer.Serialize(knownButtons));
        }
        catch (Exception ex)
        {
            knownButtons = null;

            Console.Error.WriteLine(
                "[LECTURA BOTONES] " + ex.Message);
        }
    }

    private static async Task<string> ApplyButtonTableAsync(
        Dictionary<string, string> desired,
        string identity,
        List<MacroWire> desiredMacros)
    {
        if (knownMacros == null)
            throw new InvalidOperationException(
                "Estado anterior de macros desconocido");

        if (knownButtons == null)
            throw new InvalidOperationException(
                "No se conoce la tabla anterior de botones.");

        if (identity != await VerifyDevice())
        {
            knownButtons = null;

            throw new InvalidOperationException(
                "El dispositivo ha cambiado");
        }

        if (desired.Count != knownButtons.Count ||
            !knownButtons.Keys.All(desired.ContainsKey))
            throw new InvalidOperationException(
                "Tabla solicitada incompleta");

        if (desired["left"] != "default")
            throw new InvalidOperationException(
                "Clic izquierdo protegido");

        try
        {
            var result = await ButtonBridgeAsync(
                "apply",
                "--expected",
                JsonSerializer.Serialize(knownButtons),
                "--desired",
                JsonSerializer.Serialize(desired),
                "--expected-macros",
                JsonSerializer.Serialize(knownMacros),
                "--desired-macros",
                JsonSerializer.Serialize(desiredMacros)
            );

            AcceptMacros(result);

            if (result.GetProperty("content_verified").GetBoolean())
            {
                knownButtons = DecodeButtonTable(
                    result.GetProperty("buttons"));

                Console.WriteLine(
                    "[BOTONES CONTENIDO VERIFICADO] " +
                    JsonSerializer.Serialize(knownButtons));

                return "Asignaciones verificadas.";
            }

            if (!result.GetProperty("written").GetBoolean())
                return "Sin cambios en las asignaciones.";

            if (!result.GetProperty("header_verified").GetBoolean())
                throw new InvalidOperationException(
                    "Cabecera no confirmada");

            knownButtons = DecodeButtonTable(
                result.GetProperty("requested"));

            Console.WriteLine(
                "[BOTONES ACK Y CABECERA] " +
                JsonSerializer.Serialize(knownButtons));

            return
                "Escritura aceptada y contador confirmado. " +
                "Contenido conservado durante esta sesion.";
        }
        catch
        {
            knownButtons = null;
            knownMacros = null;
            throw;
        }
    }
}
