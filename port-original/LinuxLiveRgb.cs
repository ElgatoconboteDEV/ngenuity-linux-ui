using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia.Threading;
using HXN.ViewModels.Effects.Software;

namespace LinuxOriginal;

internal static class LinuxLiveRgb
{
    private static Process? process;
    private static DispatcherTimer? timer;
    private static Func<object?>? findPanel;

    private static readonly List<object> effects = new();

    private static string? lastPayload;
    private static string? lastError;

    private static bool ownsLock;
    private static bool invalidState;

    public static bool Active => process != null;

    private static object? Get(object? obj, string name)
    {
        return obj?.GetType().GetProperty(
            name,
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic
        )?.GetValue(obj);
    }

    // Selection is session state; Stop releases transport, not intent.
    public static void LoadPreset(object? preset)
    {
        effects.Clear();
        invalidState = false;

        if (Get(preset, "Effects") is IEnumerable items)
        {
            foreach (var item in items)
            {
                var content = Get(item, "Content");
                if (content != null)
                    effects.Add(content);
            }
        }
    }

    public static bool HasEffects => !invalidState && effects.Count > 0;

    public static bool NeedsStream(object? panel) => panel != null &&
        (Get(panel, "IsLightsOn") is false || HasEffects);

    public static async Task StartAsync(
        string path,
        string identity,
        Func<object?> panelProvider)
    {
        if (Active || !NeedsStream(panelProvider()))
            return;

        await LinuxDeviceDiscovery.CliLock.WaitAsync();

        ownsLock = true;

        try
        {
            findPanel = panelProvider;

            string root =
                Environment.GetEnvironmentVariable("NG_CLI_ROOT")
                ?? throw new InvalidOperationException(
                    "NG_CLI_ROOT no definido");

            string script =
                Environment.GetEnvironmentVariable("NG_LIVE_RGB")
                ?? throw new InvalidOperationException(
                    "NG_LIVE_RGB no definido");

            var info = new ProcessStartInfo
            {
                FileName = Path.Combine(root, ".venv", "bin", "python"),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            info.Environment.Remove("PYTHONPATH");
            info.Environment["PYTHONUNBUFFERED"] = "1";

            info.ArgumentList.Add(script);
            info.ArgumentList.Add(path);
            info.ArgumentList.Add(identity);

            process = Process.Start(info)
                ?? throw new InvalidOperationException(
                    "No se pudo iniciar el motor RGB");

            process.StandardInput.AutoFlush = true;

            var startedProcess = process;

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null)
                    return;

                Console.WriteLine(e.Data);

                const string prefix = "[LIVE BATTERY] ";

                if (e.Data.StartsWith(prefix))
                {
                    string payload = e.Data.Substring(
                        prefix.Length);

                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ReferenceEquals(
                            process, startedProcess))
                        {
                            LinuxSafeApply.ReceiveLiveBattery(
                                payload, path);
                        }
                    });
                }
            };

            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null)
                    Console.Error.WriteLine("[LIVE RGB] " + e.Data);
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            lastPayload = null;
            lastError = null;

            timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };

            timer.Tick += (_, _) => Update();

            timer.Start();

            Console.WriteLine("[RGB DIRECTO ACTIVADO]");

            Update();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    public static void Observe(string method, object[] args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            var copy = args.ToArray();

            Dispatcher.UIThread.Post(
                () => Observe(method, copy)
            );

            return;
        }

        try
        {
            switch (method)
            {
                case "ClearAllEffectsToService":
                    effects.Clear();
                    invalidState = false;
                    break;

                case "ReplaceAllEffectsToService":
                    effects.Clear();
                    invalidState = false;

                    if (args[1] is IEnumerable items)
                        effects.AddRange(items.Cast<object>());

                    break;

                case "InsertEffectToService":
                {
                    int index = Convert.ToInt32(args[1]);

                    effects.Insert(index, args[2]);
                    break;
                }

                case "RemoveEffectToService":
                    effects.RemoveAt(Convert.ToInt32(args[1]));
                    break;

                case "UpdateEffectToService":
                    effects[Convert.ToInt32(args[1])] = args[2];
                    break;
            }
        }
        catch (Exception ex)
        {
            effects.Clear();
            invalidState = true;

            Console.Error.WriteLine(
                "[RGB EDITOR] " + ex.Message);
        }
    }

    private static void Update()
    {
        if (process == null)
            return;

        if (process.HasExited)
        {
            Stop();
            return;
        }

        string[]? command = null;
        int brightness = 100;

        try
        {
            var panel = findPanel?.Invoke();

            if (Get(panel, "GlobalBrightness") is int value)
                brightness = Math.Clamp(value, 0, 100);

            if (Get(panel, "IsLightsOn") is false)
            {
                command = new[]
                {
                    "lighting", "solid", "#000000"
                };
            }
            else if (invalidState)
            {
                throw new InvalidOperationException(
                    "Estado de capas no sincronizado");
            }
            else if (effects.Count > 1)
            {
                throw new InvalidOperationException(
                    "Composicion multicapa pendiente");
            }
            else if (effects.Count == 1)
            {
                if (effects[0] is not SWEffectViewModelBase effect)
                    throw new InvalidOperationException(
                        "Tipo de efecto no soportado");

                string name = effect.GetType().Name switch
                {
                    "SolidViewModel" => "solid",
                    "BreathingViewModel" => "breathing",
                    "AlternatingViewModel" => "alternating",
                    "SpectrumWaveViewModel" => "spectrum",
                    "WaveViewModel" => "wave",
                    "ConfettiViewModel" => "confetti",
                    "SunriseViewModel" => "sunrise",
                    _ => throw new InvalidOperationException(
                        "Efecto no traducido")
                };

                command = Lights.Command(name, effect);
            }

            lastError = null;
        }
        catch (Exception ex)
        {
            command = null;

            if (lastError != ex.Message)
            {
                Console.Error.WriteLine(
                    "[RGB NO APLICADO] " + ex.Message);

                lastError = ex.Message;
            }
        }

        string payload = JsonSerializer.Serialize(new
        {
            command,
            brightness
        });

        if (payload == lastPayload)
            return;

        try
        {
            process.StandardInput.WriteLine(payload);
            lastPayload = payload;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[RGB] " + ex.Message);
            Stop();
        }
    }

    public static void Stop()
    {
        timer?.Stop();
        timer = null;

        try
        {
            if (process != null)
            {
                try
                {
                    process.StandardInput.Close();
                }
                catch
                {
                }

                if (!process.WaitForExit(1500))
                {
                    process.Kill(true);

                    if (!process.WaitForExit(1500))
                    {
                        Console.Error.WriteLine(
                            "[RGB] El motor no se ha detenido");

                        return;
                    }
                }

                process.Dispose();
                process = null;
            }

            lastPayload = null;
            lastError = null;

            Console.WriteLine("[RGB DIRECTO DESACTIVADO]");
        }
        finally
        {
            if (process == null && ownsLock)
            {
                ownsLock = false;

                LinuxDeviceDiscovery.CliLock.Release();
            }
        }
    }
}
