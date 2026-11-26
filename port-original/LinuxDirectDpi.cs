using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private sealed record LocalDpiRow(
        object Item,
        int Dpi,
        string Color
    );

    private sealed record LocalDpiState(
        object Sensor,
        int Rate,
        object? Active,
        LocalDpiRow[] Rows
    );

    private sealed record DeviceDpiRow(
        int Stage,
        int Dpi,
        string Color,
        bool Active
    );

    private sealed record DeviceDpiState(
        int Rate,
        DeviceDpiRow[] Rows
    );

    private static LocalDpiState? dpiPressState;

    private static LocalDpiState? CaptureLocalDpi(object sensor)
    {
        string rateName = Get(
            Get(sensor, "SelectedPollingRateItem"),
            "TargetType")?.ToString() ?? "";

        var rate = Regex.Match(
            rateName, @"^Rate(\d+)(KHz|Hz)$");

        if (!rate.Success)
            return null;

        int hz = int.Parse(rate.Groups[1].Value) *
            (rate.Groups[2].Value == "KHz" ? 1000 : 1);

        var rows = new List<LocalDpiRow>();

        foreach (var level in Items(Get(sensor, "DpiLevelItems")))
        {
            if (Get(level, "IsEnabled") is not true)
                continue;

            if (Get(level, "Color") is not Color color)
                return null;

            rows.Add(new LocalDpiRow(
                level,
                Convert.ToInt32(Get(level, "X")),
                $"#{color.R:x2}{color.G:x2}{color.B:x2}"
            ));
        }

        if (rows.Count == 0)
            return null;

        return new LocalDpiState(
            sensor,
            hz,
            Get(sensor, "DpiLevelItemActive"),
            rows.ToArray()
        );
    }

    private static DeviceDpiState ParseDeviceDpi(string text)
    {
        var rate = Regex.Match(
            text, @"Polling rate:\s*(\d+)\s*Hz");

        var matches = Regex.Matches(
            text,
            @"(?m)^[ \t]*(\*?)[ \t]*(\d+)[ \t]+(\d+)[ \t]+(#[0-9a-fA-F]{6})[^\r\n]*$"
        );

        if (!rate.Success || matches.Count == 0)
            throw new InvalidOperationException(
                "Respuesta DPI incompleta");

        var rows = matches.Cast<Match>()
            .Select(match => new DeviceDpiRow(
                int.Parse(match.Groups[2].Value),
                int.Parse(match.Groups[3].Value),
                match.Groups[4].Value.ToLowerInvariant(),
                match.Groups[1].Value == "*"
            )).ToArray();

        if (rows.Count(row => row.Active) != 1 ||
            rows.Where((row, index) =>
                row.Stage != index + 1).Any())
            throw new InvalidOperationException(
                "Tabla DPI recibida no valida");

        return new DeviceDpiState(
            int.Parse(rate.Groups[1].Value),
            rows
        );
    }

    private static Operation? DetectDpiEdit(
        LocalDpiState? before,
        LocalDpiState? after,
        bool settled)
    {
        if (before == null || after == null ||
            !ReferenceEquals(before.Sensor, after.Sensor))
            return null;

        var operations = new List<Operation>();

        if (before.Rate != after.Rate)
            operations.Add(new Operation(
                "Cambiar frecuencia",
                new[] { "polling", after.Rate.ToString() }
            ));

        if (before.Rows.Length != after.Rows.Length)
        {
            Console.WriteLine(
                "[DPI] Cambio de numero de etapas pendiente");
            return null;
        }

        if (!ReferenceEquals(before.Active, after.Active))
            return null;

        for (int i = 0; i < before.Rows.Length; i++)
        {
            var a = before.Rows[i];
            var b = after.Rows[i];

            if (!ReferenceEquals(a.Item, b.Item))
                return null;

            if (a.Dpi != b.Dpi)
            {
                operations.Add(new Operation(
                    $"DPI etapa {i + 1}",
                    new[]
                    {
                        "dpi", "set",
                        (i + 1).ToString(),
                        b.Dpi.ToString()
                    }
                ));
            }

            if (a.Color != b.Color)
            {
                operations.Add(new Operation(
                    $"Color DPI etapa {i + 1}",
                    new[]
                    {
                        "dpi", "color",
                        (i + 1).ToString(),
                        b.Color
                    }
                ));
            }
        }

        if (operations.Count != 1)
            return null;

        var operation = operations[0];

        // La frecuencia puede aplicarse al seleccionar.
        // Los valores y colores esperan a terminar el gesto.
        if (!settled && operation.Arguments[0] != "polling")
            return null;

        return operation;
    }

    private static async Task ApplyDirectDpiEditAsync(
        Window owner,
        Operation operation,
        LocalDpiState before)
    {
        if (busy || !sensorReady)
            return;

        busy = true;

        bool resumeRgb = LinuxLiveRgb.Active;
        bool success = false;
        bool wasEnabled = owner.IsEnabled;

        string? identity = null;

        try
        {
            owner.IsEnabled = false;

            if (resumeRgb)
                LinuxLiveRgb.Stop();

            if (LinuxLiveRgb.Active)
                throw new InvalidOperationException(
                    "No se pudo liberar el transporte RGB");

            identity = await VerifyDevice();

            var current = ParseDeviceDpi(await Read("dpi"));

            var expected = current.Rows.ToArray();
            int expectedRate = current.Rate;

            string[] args = operation.Arguments;

            if (args[0] == "polling")
            {
                expectedRate = int.Parse(args[1]);

                if (!new[] {
                    125, 250, 500, 1000, 2000, 4000
                }.Contains(expectedRate))
                    throw new InvalidOperationException(
                        "Frecuencia no soportada");
            }
            else if (args[0] == "dpi" && args.Length == 4)
            {
                int index = int.Parse(args[2]) - 1;

                if (index < 0 ||
                    index >= expected.Length ||
                    before.Rows.Length != expected.Length)
                    throw new InvalidOperationException(
                        "Las etapas locales no coinciden con el raton");

                var previous = before.Rows[index];

                if (previous.Dpi != expected[index].Dpi ||
                    previous.Color != expected[index].Color)
                    throw new InvalidOperationException(
                        "La etapa DPI ha cambiado externamente");

                if (args[1] == "set")
                {
                    int value = int.Parse(args[3]);

                    if (value < 200 || value > 26000 ||
                        value % 50 != 0)
                        throw new InvalidOperationException(
                            "Valor DPI no valido");

                    expected[index] = expected[index] with
                    {
                        Dpi = value
                    };
                }
                else if (args[1] == "color")
                {
                    if (!Regex.IsMatch(
                        args[3], @"^#[0-9a-fA-F]{6}$"))
                        throw new InvalidOperationException(
                            "Color DPI no valido");

                    expected[index] = expected[index] with
                    {
                        Color = args[3].ToLowerInvariant()
                    };
                }
                else
                {
                    throw new InvalidOperationException(
                        "Operacion DPI no permitida");
                }
            }
            else
            {
                throw new InvalidOperationException(
                    "Operacion de sensor no permitida");
            }

            if (identity != await VerifyDevice() ||
                !owner.IsVisible)
                throw new InvalidOperationException(
                    "El dispositivo o la ventana han cambiado");

            Console.WriteLine(
                "[DPI DIRECTO SOLICITADO] " +
                string.Join(" ", args));

            if (current.Rate != expectedRate ||
                !current.Rows.SequenceEqual(expected))
            {
                if (args[0] == "polling")
                {
                    await ApplyPollingVerifiedAsync(args, identity);
                }
                else
                {
                    try
                    {
                        await LinuxDeviceDiscovery
                            .ExecuteConfirmedAsync(args);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(
                            "[DPI RESPUESTA INCOMPLETA] " +
                            ex.Message);
                    }
                }
            }

            // Solo se repiten lecturas, nunca escrituras.
            foreach (int delay in new[] { 250, 500, 1000, 2000 })
            {
                await Task.Delay(delay);

                if (identity != await VerifyDevice())
                    throw new InvalidOperationException(
                        "La identidad del dispositivo ha cambiado");

                DeviceDpiState actual;

                try
                {
                    actual = ParseDeviceDpi(await Read("dpi"));
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        "[DPI LECTURA] " + ex.Message);
                    continue;
                }

                if (actual.Rate == expectedRate &&
                    actual.Rows.SequenceEqual(expected))
                {
                    success = true;

                    Console.WriteLine(
                        "[TABLA DPI VERIFICADA] " +
                        string.Join(" ", args));

                    break;
                }
            }

            if (!success)
                throw new InvalidOperationException(
                    "La tabla DPI no coincide con la configuracion esperada");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[DPI DIRECTO ERROR] " + ex);

            if (!LinuxLiveRgb.Active && owner.IsVisible)
                await SynchronizeSensorAsync();

            owner.IsEnabled = wasEnabled;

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
                dpiPressState = null;
                owner.IsEnabled = wasEnabled;
                busy = false;
            }
        }
    }
}
