using System.Diagnostics;
using System.Text.Json;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private static Task<JsonElement> SettingsBridgeAsync(
        params string[] arguments)
    {
        return SettingsBridgeForPathAsync(
            devicePath ?? throw new InvalidOperationException(
                "Dispositivo no asociado"),
            arguments
        );
    }

    internal static async Task<JsonElement> SettingsBridgeForPathAsync(
        string path,
        params string[] arguments)
    {
        string root = Environment.GetEnvironmentVariable(
            "NG_CLI_ROOT") ?? throw new InvalidOperationException(
                "NG_CLI_ROOT no definido");

        string script = Environment.GetEnvironmentVariable(
            "NG_BUTTON_BRIDGE") ?? throw new InvalidOperationException(
                "NG_BUTTON_BRIDGE no definido");

        script = Path.Combine(
            Path.GetDirectoryName(script)!,
            "settings-bridge.py"
        );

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
            info.ArgumentList.Add(path);

            using var process = Process.Start(info)
                ?? throw new InvalidOperationException(
                    "No se pudo iniciar el adaptador de configuracion");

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
                    "Tiempo de espera de configuracion");
            }

            string output = await stdout;
            string error = await stderr;

            if (process.ExitCode != 0)
                throw new InvalidOperationException(error);

            Console.WriteLine("[SETTINGS BRIDGE] " + output.Trim());

            using var json = JsonDocument.Parse(output);

            return json.RootElement.Clone();
        }
        finally
        {
            LinuxDeviceDiscovery.CliLock.Release();
        }
    }



}
