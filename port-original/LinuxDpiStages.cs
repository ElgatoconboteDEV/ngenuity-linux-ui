using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private sealed record StageRow(
        object Item,
        int Dpi,
        string Hex
    );

    private sealed record StageSnapshot(
        object Sensor,
        StageRow[] Rows
    );

    private static StageSnapshot CaptureStages(object sensor)
    {
        var rows = new List<StageRow>();

        foreach (var item in Items(Get(sensor, "DpiLevelItems")))
        {
            if (Get(item, "IsEnabled") is not true)
                continue;

            if (Get(item, "Color") is not Color color)
                throw new InvalidOperationException(
                    "Color de etapa DPI desconocido");

            rows.Add(new StageRow(
                item,
                Convert.ToInt32(Get(item, "X")),
                $"#{color.R:x2}{color.G:x2}{color.B:x2}"
            ));
        }

        return new StageSnapshot(sensor, rows.ToArray());
    }

    private static async Task ApplyStageCountAsync(
        Window owner,
        StageSnapshot before,
        StageSnapshot after)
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
                    "Transporte RGB ocupado");

            identity = await VerifyDevice();

            if (!ReferenceEquals(before.Sensor, after.Sensor))
                throw new InvalidOperationException(
                    "El panel del sensor ha cambiado");

            if (Math.Abs(
                before.Rows.Length - after.Rows.Length) != 1)
                throw new InvalidOperationException(
                    "Modificar una etapa cada vez");

            var plan = new
            {
                previous = before.Rows.Select(row => new
                {
                    dpi = row.Dpi,
                    color = row.Hex
                }).ToArray(),

                desired = after.Rows.Select(row => new
                {
                    dpi = row.Dpi,
                    color = row.Hex,
                    old_index = Array.FindIndex(
                        before.Rows,
                        old => ReferenceEquals(
                            old.Item, row.Item))
                }).ToArray()
            };

            string json = JsonSerializer.Serialize(plan);

            if (!owner.IsVisible ||
                identity != await VerifyDevice())
                throw new InvalidOperationException(
                    "El dispositivo ha cambiado");

            Console.WriteLine(
                $"[ETAPAS DPI SOLICITADAS] " +
                $"{before.Rows.Length} -> {after.Rows.Length}");

            var result = await SensorBridgeAsync(
                "stages", "--stage-plan", json
            );

            if (!result.GetProperty("verified").GetBoolean())
                throw new InvalidOperationException(
                    "Tabla DPI no verificada");

            Console.WriteLine(
                "[ETAPAS DPI VERIFICADAS] " +
                result.GetRawText());

            await SynchronizeSensorAsync();

            success = sensorReady;

            if (!success)
                throw new InvalidOperationException(
                    "Tabla aplicada, pero no sincronizada en la vista");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[ETAPAS DPI ERROR] " + ex);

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
                        () => FindPanel(
                            "LightsSWControlViewModel")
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
                owner.IsEnabled = wasEnabled;
                busy = false;
            }
        }
    }
}
