using System.Diagnostics;
using System.Globalization;
using HXN.Platform.Services.Mouse;

namespace LinuxOriginal;

public sealed class LinuxMouseProperties : IMousePropertiesService
{
    private const string Service = "org.kde.KWin";

    private const string Interface =
        "org.kde.KWin.InputDevice";

    private const string DeviceName =
        "HP, Inc HyperX Pulsefire Haste 2 Pro";

    private readonly object gate = new();

    private static string Run(
        string executable,
        params string[] arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using var process = Process.Start(info)
            ?? throw new InvalidOperationException(
                "No se pudo iniciar " + executable);

        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(3000))
        {
            process.Kill(true);

            throw new TimeoutException(executable);
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                error.GetAwaiter().GetResult());

        return output.GetAwaiter().GetResult().Trim();
    }

    private static string GetProperty(
        string path,
        string property)
    {
        return Run(
            "busctl",
            "--user",
            "get-property",
            Service,
            path,
            Interface,
            property
        );
    }

    private static void SetProperty(
        string path,
        string property,
        string signature,
        string value)
    {
        Run(
            "busctl",
            "--user",
            "--",
            "set-property",
            Service,
            path,
            Interface,
            property,
            signature,
            value
        );
    }

    private static string FindPointer()
    {
        if (Environment.GetEnvironmentVariable(
            "XDG_SESSION_TYPE") != "wayland")
            throw new NotSupportedException(
                "Adaptador KWin Wayland");

        var matches = new List<string>();

        foreach (string entry in Directory.EnumerateDirectories(
            "/sys/class/input", "event*"))
        {
            string nameFile = Path.Combine(
                entry, "device", "name");

            if (!File.Exists(nameFile))
                continue;

            if (File.ReadAllText(nameFile).Trim()
                != DeviceName)
                continue;

            string path =
                "/org/kde/KWin/InputDevice/" +
                Path.GetFileName(entry);

            if (GetProperty(path, "vendor") != "u 1008" ||
                GetProperty(path, "product") != "u 3261")
                continue;

            if (GetProperty(path, "pointer") != "b true")
                continue;

            if (GetProperty(path,
                "supportsPointerAcceleration") != "b true")
                continue;

            matches.Add(path);
        }

        if (matches.Count != 1)
            throw new InvalidOperationException(
                "Interfaces de puntero compatibles: " +
                matches.Count);

        return matches[0];
    }

    private static double ReadAcceleration(string path)
    {
        string raw = GetProperty(
            path, "pointerAcceleration");

        if (!raw.StartsWith("d "))
            throw new InvalidOperationException(
                "Respuesta de aceleracion invalida");

        double value = double.Parse(
            raw.Substring(2),
            CultureInfo.InvariantCulture);

        if (!double.IsFinite(value) ||
            value < -1 || value > 1)
            throw new InvalidOperationException(
                "Aceleracion fuera de rango");

        return value;
    }

    private static double ToAcceleration(int sensitivity)
    {
        if (sensitivity < 1 || sensitivity > 20)
            throw new ArgumentOutOfRangeException(
                nameof(sensitivity));

        return sensitivity <= 10
            ? (sensitivity - 10) / 9.0
            : (sensitivity - 10) / 10.0;
    }

    private static int ToSensitivity(double acceleration)
    {
        double level = acceleration < 0
            ? 10 + acceleration * 9
            : 10 + acceleration * 10;

        return Math.Clamp(
            (int)Math.Round(level),
            1,
            20
        );
    }

    public int GetMouseSensitivity()
    {
        lock (gate)
        {
            try
            {
                string path = FindPointer();

                double acceleration = ReadAcceleration(path);

                int level = ToSensitivity(acceleration);

                Console.WriteLine(
                    $"[KDE SENSIBILIDAD] {level} | {acceleration}");

                return level;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE ERROR] " + ex.Message);

                return -1;
            }
        }
    }

    public bool SetMouseSensitivity(int sensitivity)
    {
        lock (gate)
        {
            try
            {
                string path = FindPointer();

                double desired = ToAcceleration(sensitivity);

                if (Math.Abs(
                    ReadAcceleration(path) - desired) > 0.001)
                {
                    SetProperty(
                        path,
                        "pointerAcceleration",
                        "d",
                        desired.ToString(
                            "R",
                            CultureInfo.InvariantCulture)
                    );
                }

                double actual = ReadAcceleration(path);

                bool verified =
                    Math.Abs(actual - desired) < 0.001;

                Console.WriteLine(
                    $"[KDE SENSIBILIDAD] Solicitada={sensitivity}" +
                    $" Real={actual} Verificada={verified}");

                return verified;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE ERROR] " + ex.Message);

                return false;
            }
        }
    }

    public bool? GetEnhancedMousePrecision()
    {
        lock (gate)
        {
            try
            {
                string path = FindPointer();

                bool adaptive = GetProperty(
                    path,
                    "pointerAccelerationProfileAdaptive"
                ) == "b true";

                bool flat = GetProperty(
                    path,
                    "pointerAccelerationProfileFlat"
                ) == "b true";

                if (adaptive == flat)
                    return null;

                Console.WriteLine(
                    $"[KDE PRECISION] Adaptativa={adaptive}");

                return adaptive;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE ERROR] " + ex.Message);

                return null;
            }
        }
    }

    public bool SetEnhancedMousePrecision(bool enabled)
    {
        lock (gate)
        {
            try
            {
                string path = FindPointer();

                string property = enabled
                    ? "pointerAccelerationProfileAdaptive"
                    : "pointerAccelerationProfileFlat";

                string capability = enabled
                    ? "supportsPointerAccelerationProfileAdaptive"
                    : "supportsPointerAccelerationProfileFlat";

                if (GetProperty(path, capability) != "b true")
                    return false;

                if (GetProperty(path, property) != "b true")
                    SetProperty(path, property, "b", "true");

                bool adaptive = GetProperty(
                    path,
                    "pointerAccelerationProfileAdaptive"
                ) == "b true";

                bool flat = GetProperty(
                    path,
                    "pointerAccelerationProfileFlat"
                ) == "b true";

                bool verified =
                    adaptive == enabled &&
                    flat != enabled;

                Console.WriteLine(
                    $"[KDE PRECISION] Adaptativa={adaptive}" +
                    $" Plana={flat} Verificada={verified}");

                return verified;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE ERROR] " + ex.Message);

                return false;
            }
        }
    }


    private static int ReadDoubleClickInterval()
    {
        string output = Run(
            "/usr/bin/python3",
            "-c",
            "from PyQt6.QtWidgets import QApplication; " +
            "app = QApplication([]); " +
            "print(app.styleHints().mouseDoubleClickInterval())"
        );

        int interval = int.Parse(
            output,
            CultureInfo.InvariantCulture
        );

        if (interval <= 0)
            throw new InvalidOperationException(
                "Intervalo de doble clic invalido");

        return interval;
    }

    private static int DoubleClickLevel(int milliseconds)
    {
        return Math.Clamp(
            12 - (int)Math.Round(milliseconds / 100.0),
            1,
            11
        );
    }

    public int GetMouseDoubleClickSpeed()
    {
        lock (gate)
        {
            try
            {
                int interval = ReadDoubleClickInterval();

                int level = DoubleClickLevel(interval);

                Console.WriteLine(
                    $"[KDE DOBLE CLIC] Nivel={level}" +
                    $" Intervalo={interval}ms");

                return level;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE DOBLE CLIC ERROR] " + ex.Message);

                return -1;
            }
        }
    }

    public bool SetMouseDoubleClickSpeed(int speedLevel)
    {
        lock (gate)
        {
            try
            {
                if (speedLevel < 1 || speedLevel > 11)
                    return false;

                int desired = (12 - speedLevel) * 100;

                int previous = ReadDoubleClickInterval();

                if (previous == desired)
                    return true;

                Run(
                    "kwriteconfig6",
                    "--file", "kdeglobals",
                    "--group", "KDE",
                    "--key", "DoubleClickInterval",
                    desired.ToString(
                        CultureInfo.InvariantCulture)
                );

                Run(
                    "busctl",
                    "--user",
                    "emit",
                    "/KGlobalSettings",
                    "org.kde.KGlobalSettings",
                    "notifyChange",
                    "ii",
                    "3",
                    "0"
                );

                int actual = ReadDoubleClickInterval();

                bool verified = actual == desired;

                Console.WriteLine(
                    $"[KDE DOBLE CLIC] Nivel={speedLevel}" +
                    $" Solicitado={desired}ms" +
                    $" Real={actual}ms" +
                    $" Verificado={verified}");

                return verified;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    "[KDE DOBLE CLIC ERROR] " + ex.Message);

                return false;
            }
        }
    }

    public bool OpenMousePropertiesSetting()
    {
        try
        {
            var info = new ProcessStartInfo
            {
                FileName = "kcmshell6",
                UseShellExecute = false
            };

            info.ArgumentList.Add("kcm_mouse");

            Process.Start(info);

            return true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[KDE ERROR] " + ex.Message);

            return false;
        }
    }
}
