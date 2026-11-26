using System;
using System.IO;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using HXN.Common.Messages.General;
using HXN.Platform.Services.General;

namespace LinuxOriginal;

public sealed class LinuxAutoLaunch : IAutoLaunchService
{
    private DispatcherTimer? monitor;
    private bool lastState;

    private const string Marker =
        "X-NGENUITY-Linux-Port=true";

    private static string DesktopFile
    {
        get
        {
            string? config =
                Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");

            if (string.IsNullOrWhiteSpace(config) ||
                !Path.IsPathRooted(config))
            {
                config = Path.Combine(
                    Environment.GetFolderPath(
                        Environment.SpecialFolder.UserProfile),
                    ".config"
                );
            }

            return Path.Combine(
                config,
                "autostart",
                "ngenuity-linux-port.desktop"
            );
        }
    }

    private static string Launcher =>
        Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "iniciar-original.sh"
        ));

    private static string ExecLine
    {
        get
        {
            string launcher = Launcher;

            if (launcher.Any(c =>
                char.IsControl(c) ||
                c == '\\' || c == '"' ||
                c == '$' || c == '`'))
            {
                throw new InvalidOperationException(
                    "Ruta de lanzamiento no compatible"
                );
            }

            return "Exec=/usr/bin/bash \"" +
                launcher.Replace("%", "%%") + "\"";
        }
    }

    public bool IsAutoLaunchEnabled()
    {
        try
        {
            if (!File.Exists(DesktopFile) ||
                !File.Exists(Launcher))
                return false;

            var lines = File.ReadAllLines(DesktopFile);

            return lines.Contains(Marker) &&
                lines.Contains(ExecLine) &&
                !lines.Any(line =>
                    line.Trim().Equals(
                        "Hidden=true",
                        StringComparison.OrdinalIgnoreCase)) &&
                !lines.Any(line =>
                    line.Trim().Equals(
                        "X-GNOME-Autostart-enabled=false",
                        StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[AUTOSTART LECTURA] " + ex.Message
            );

            return false;
        }
    }

    public void SetAutoLaunch(bool enabled)
    {
        string path = DesktopFile;

        try
        {
            if (File.Exists(path) &&
                !File.ReadAllLines(path).Contains(Marker))
            {
                throw new InvalidOperationException(
                    "Existe una entrada de arranque ajena al port"
                );
            }

            if (enabled)
            {
                if (!File.Exists(Launcher))
                    throw new FileNotFoundException(
                        "Lanzador no encontrado", Launcher);

                Directory.CreateDirectory(
                    Path.GetDirectoryName(path)!
                );

                string temporary = path + "." +
                    Guid.NewGuid().ToString("N") + ".tmp";

                try
                {
                    File.WriteAllLines(
                        temporary,
                        new[]
                        {
                            "[Desktop Entry]",
                            "Type=Application",
                            "Name=HyperX NGENUITY",
                            ExecLine,
                            "Terminal=false",
                            "Hidden=false",
                            Marker
                        }
                    );

                    File.Move(temporary, path, true);
                }
                finally
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }

            bool actual = IsAutoLaunchEnabled();

            if (actual != enabled)
                throw new IOException(
                    "El estado de arranque no coincide"
                );

            Console.WriteLine(
                "[AUTOSTART VERIFICADO] " + actual
            );
        }
        finally
        {
            PublishState();
        }
    }

    private void PublishState()
    {
        bool actual = IsAutoLaunchEnabled();
        lastState = actual;

        WeakReferenceMessenger.Default.Send(
            new AutoLaunchChangedMessage(actual)
        );
    }

    public void StartMonitoring()
    {
        if (monitor != null)
            return;

        lastState = IsAutoLaunchEnabled();

        monitor = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };

        monitor.Tick += (_, _) =>
        {
            if (IsAutoLaunchEnabled() != lastState)
                PublishState();
        };

        monitor.Start();

        Console.WriteLine(
            "[AUTOSTART] Monitor XDG activo"
        );
    }

    public void StopMonitoring()
    {
        monitor?.Stop();
        monitor = null;
    }
}
