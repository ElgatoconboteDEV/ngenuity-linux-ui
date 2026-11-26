using Avalonia.VisualTree;
using Avalonia.Threading;
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using HarmonyLib;
using HXN.ViewModels.Effects.Software;

namespace LinuxOriginal;

internal static partial class LinuxSafeApply
{
    private const string Model = "pulsefire-haste-2-pro";

    private static object? center;
    private static ulong deviceId;
    private static string? devicePath;
    private static bool busy;
    private static bool sensorReady;

    private static readonly Dictionary<string, string> PendingButtons = new();


    private sealed record Operation(
        string Label,
        string[] Arguments
    );

    private static object? Get(object? obj, string name)
    {
        return obj?.GetType().GetProperty(
            name,
            BindingFlags.Instance |
            BindingFlags.Public |
            BindingFlags.NonPublic
        )?.GetValue(obj);
    }

    private static object[] Items(object? value)
    {
        return value is IEnumerable items
            ? items.Cast<object>().ToArray()
            : Array.Empty<object>();
    }

    public static void Install()
    {
        var harmony = new Harmony("linux.ngenuity.safe");

        string[] hubMethods =
        {
            "SetBrightness",
            "SetDPISettings",
            "SetSensorAdditionalCustomization",
            "SetMacroAssignment",
            "SetGeneralKeyAssignment",
            "SetResetGeneralKeyAssignmentSetting",

            "SetResetResetMacroAssignmentSettings",
            "SetWirelessRFBatteryConfiguration",
            "SetWirelessRFDeviceSleepTime",
            "SetFrameLightData",
            "SetLightingEffectControlPresetModeConfiguration",
            "SetFactoryReset"
        };

        string[] lightMethods =
        {
            "InsertEffectToService",
            "RemoveEffectToService",
            "UpdateEffectToService",
            "ClearAllEffectsToService",
            "ReplaceAllEffectsToService"
        };

        var prefix = new HarmonyMethod(
            typeof(LinuxSafeApply).GetMethod(
                nameof(Intercept),
                BindingFlags.Public | BindingFlags.Static
            )!
        );

        Patch("CommunicationHubManager", hubMethods);
        Patch("LightEngineManager", lightMethods);
        InstallButtonEvents(harmony);
        InstallMacroRecorder(harmony);
        InstallDeviceSettings(harmony);
        InstallAutomaticRgb(harmony);
        InstallLinuxDeviceManager(harmony);

        void Patch(string manager, string[] names)
        {
            var type = typeof(HXN.App).Assembly.GetType(
                "HXN.IPC.Managers." + manager, true)!;

            foreach (var method in type.GetMethods(
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic))
            {
                if (!names.Contains(method.Name) ||
                    method.ReturnType != typeof(void))
                    continue;

                harmony.Patch(method, prefix: prefix);

                Console.WriteLine(
                    "[PROTEGIDO] " + method.Name);
            }
        }
    }

    public static bool Intercept(
        MethodBase __originalMethod,
        object[] __args)
    {
        string method = __originalMethod.Name;

        Console.WriteLine("[SOLO EDICION LOCAL] " + method);

        if (center == null ||
            __args.Length == 0 ||
            __args[0] is not ulong id ||
            id != deviceId)
            return false;

        try
        {
            ObserveAutomaticRgb(method, __args);


        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[LOCAL] " + ex.Message);
        }

        // Ninguna llamada original escribe en el dispositivo.
        return false;
    }

    public static void Attach(
        object deviceCenter, ulong id, string path)
    {
        center = deviceCenter;
        deviceId = id;
        devicePath = path;
        activeKeyPreview = null;
        ResetAutomaticRgb();

        knownButtons = null;
        knownMacros = null;

        lock (PendingButtons)
            PendingButtons.Clear();

       knownLiftOff = null;
       actualMotionSync = null;
       actualAngleSnap = null;

        Console.WriteLine("[MODO PROTEGIDO] Ctrl+Enter para aplicar");

        _ = SynchronizeDeviceAsync();
        StartBatteryTelemetry();
    }

    private static object? FindPanel(string name)
    {
        if (center == null)
            return null;

        var devices = center.GetType()
            .GetMethod("GetAllDevices")!
            .Invoke(center, null);

        var device = Items(devices).FirstOrDefault(d =>
            Convert.ToUInt64(
                Get(Get(d, "DeviceInfo"), "BaseId")) == deviceId);

        var content = Get(device, "ContentViewModel");

        return Items(Get(content, "TabItems"))
            .Select(tab => Get(tab, "Content"))
            .FirstOrDefault(vm => vm?.GetType().Name == name);
    }

    private static Task<string> Read(string command)
    {
        return LinuxDeviceDiscovery.ExecuteAsync(
            "-d", Model, command
        );
    }

    private static async Task<string> VerifyDevice()
    {
        if (devicePath == null)
            throw new InvalidOperationException(
                "No hay dispositivo asociado");

        string devices =
            await LinuxDeviceDiscovery.ExecuteAsync("devices");

        var matches = Regex.Matches(
            devices, @"(?m)^(/dev/hidraw\d+)\b");

        if (matches.Count != 1 ||
            matches[0].Groups[1].Value != devicePath ||
            !devices.Contains(
                "03f0:0cbd",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "La identidad del dispositivo ha cambiado");

        string status = await Read("status");

        if (!status.Contains(devicePath) ||
            !Regex.IsMatch(status, @"State:\s*connected\b"))
            throw new InvalidOperationException(
                "El raton no esta conectado");

        var identity = Regex.Match(
            status, @"Device ID:\s*(\S+)");

        if (!identity.Success)
            throw new InvalidOperationException(
                "No se pudo verificar la identidad");

        return identity.Groups[1].Value;
    }


    private static void Set(
        object target,
        string property,
        object? value)
    {
        var member = target.GetType().GetProperty(
            property,
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Instance
        );

        if (member == null || !member.CanWrite)
            throw new InvalidOperationException(
                "Propiedad no disponible: " + property);

        member.SetValue(target, value);
    }

    private static async Task SynchronizeDeviceAsync()
    {
        busy = true;

        try
        {
            await SyncBrightnessAsync();
            await SynchronizeSensorAsync();
            await SynchronizeButtonsAsync();
            InitializeAutomaticRgb();
        }
        finally
        {
            busy = false;
        }
    }

    private static async Task SynchronizeSensorAsync()
    {
        sensorReady = false;

        try
        {
            string identity = await VerifyDevice();

            string dpi = await Read("dpi");
            var advanced = await SensorBridgeAsync("read");

            var rows = Regex.Matches(
                dpi,
                @"(?m)^[ \t]*(\*?)[ \t]*(\d+)[ \t]+(\d+)[ \t]+(#[0-9a-fA-F]{6})[^\r\n]*$"
            );

            var rate = Regex.Match(
                dpi, @"Polling rate:\s*(\d+)\s*Hz");

            if (rows.Count == 0 || !rate.Success)
                throw new InvalidOperationException(
                    "Respuesta DPI incompleta");

            int hz = int.Parse(rate.Groups[1].Value);

            if (identity != await VerifyDevice())
                throw new InvalidOperationException(
                    "La identidad del raton ha cambiado");

            var sensor = FindPanel("SensorControlViewModel")
                ?? throw new InvalidOperationException(
                    "Panel original del sensor no encontrado");

            var levels = Items(Get(sensor, "DpiLevelItems"));

            if (levels.Length < rows.Count)
                throw new InvalidOperationException(
                    "El panel no admite todas las etapas reales");

            int active = -1;

            for (int i = 0; i < rows.Count; i++)
            {
                if (int.Parse(rows[i].Groups[2].Value) != i + 1)
                    throw new InvalidOperationException(
                        "Orden de etapas DPI inesperado");

                if (rows[i].Groups[1].Value == "*")
                    active = i;
            }

            if (active < 0)
                throw new InvalidOperationException(
                    "No se ha identificado la etapa activa");

            string rateTarget = hz >= 1000
                ? $"Rate{hz / 1000}KHz"
                : $"Rate{hz}Hz";

            var rateItem = Items(
                Get(sensor, "PollingRateItems"))
                .FirstOrDefault(item =>
                    Get(item, "TargetType")?.ToString()
                        == rateTarget);

            if (rateItem == null)
                throw new InvalidOperationException(
                    "Configuracion real no disponible en el panel");

            var notificationFlag = sensor.GetType().GetField(
                "_triggeredByNotification",
                BindingFlags.Instance |
                BindingFlags.NonPublic
            ) ?? throw new MissingFieldException(
                "_triggeredByNotification");

            object? previousFlag =
                notificationFlag.GetValue(sensor);

            notificationFlag.SetValue(sensor, true);

            try
            {
                for (int i = 0; i < levels.Length; i++)
                {
                    bool enabled = i < rows.Count;

                    Set(levels[i], "IsEnabled", enabled);

                    if (!enabled)
                        continue;

                    int value = int.Parse(
                        rows[i].Groups[3].Value);

                    var color = Color.Parse(
                        rows[i].Groups[4].Value);

                    Set(levels[i], "X", value);
                    Set(levels[i], "Color", color);

                    Console.WriteLine(
                        $"[DPI REAL] {i + 1}: {value} {color}");
                }

                Set(sensor, "DpiLevelItemActive", null);
                Set(sensor, "DpiLevelItemSelected", null);

                Set(sensor, "DpiLevelItemActive", levels[active]);
                Set(sensor, "DpiLevelItemSelected", levels[active]);

                Set(sensor, "SelectedPollingRateItem", rateItem);
               UpdateAdvancedPanel(sensor, advanced);
            }
            finally
            {
                notificationFlag.SetValue(
                    sensor, previousFlag);
            }

            sensorReady = true;

            Console.WriteLine(
                $"[DPI ACTIVO REAL] Etapa {active + 1}");

            Console.WriteLine(
                $"[POLLING REAL] {hz} Hz");


            Console.WriteLine(
                "[SENSOR SINCRONIZADO] Solo lectura inicial");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[SENSOR SINCRONIZACION] " + ex);
        }
    }

    private static async Task SyncBrightnessAsync()
    {
        try
        {
            await VerifyDevice();

            string output = await Read("brightness");

            var match = Regex.Match(
                output, @"Brightness:\s*(\d+)\s*%");

            var panel = FindPanel("LightsSWControlViewModel");

            if (match.Success && panel != null)
            {
                panel.GetType().GetProperty("GlobalBrightness")!
                    .SetValue(panel, int.Parse(match.Groups[1].Value));

                Console.WriteLine(
                    "[BRILLO REAL] " + match.Groups[1].Value);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[LECTURA BRILLO] " + ex.Message);
        }
    }

    public static void Bind(Window window)
    {
        buttonOwner = window;
        window.Closed += (_, _) =>
        {
            StopAutomaticRgb();
            StopBatteryTelemetry();
            LinuxLiveRgb.Stop();
        };

        window.AddHandler(
            InputElement.PointerPressedEvent,
            (object? sender, PointerPressedEventArgs e) =>
            {
                if (e.GetCurrentPoint(window)
                    .Properties.IsLeftButtonPressed)
                    CheckStageGesture(window, e.Source);
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );

        window.AddHandler(
            InputElement.PointerReleasedEvent,
            (object? sender, PointerReleasedEventArgs e) =>
                CheckStageGesture(window, e.Source, settled: true),
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );


        window.AddHandler(
            InputElement.KeyDownEvent,
            (object? sender, KeyEventArgs e) =>
            {
                if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
                   (e.Key == Key.Enter ||
                    e.Key == Key.Left ||
                    e.Key == Key.Right ||
                    e.Key == Key.Up ||
                    e.Key == Key.Down ||
                    e.Key == Key.Space))
               {
                   CheckStageGesture(
                       window, e.Source,
                       settled: true,
                       keyboard: true);
               }

               if (e.Key == Key.Enter &&
                   e.KeyModifiers.HasFlag(KeyModifiers.Control))
                {
                    e.Handled = true;

                    if (busy)
                        return;

                    LinuxLiveRgb.Stop();

                    if (!LinuxLiveRgb.Active)
                        _ = ShowAsync(window);
                }
            },
            RoutingStrategies.Tunnel
        );
    }


    private static void CheckStageGesture(
       Window owner,
       object? source,
       bool settled = false,
       bool keyboard = false)
    {
        if (!sensorReady || busy)
            return;

        var sensor = FindPanel("SensorControlViewModel");

        if (sensor == null)
            return;

        var levels = Items(Get(sensor, "DpiLevelItems"));

        bool insideSensor = false;

        for (Visual? visual = source as Visual;
             visual != null;
             visual = visual.GetVisualParent())
        {
            if (visual is Control control &&
                (ReferenceEquals(control.DataContext, sensor) ||
                 levels.Any(level =>
                    ReferenceEquals(control.DataContext, level))))
            {
                insideSensor = true;
                break;
            }
        }

        if (!insideSensor)
            return;

        var localDpi = CaptureLocalDpi(sensor);

       if (!settled)
           dpiPressState = localDpi;

       var tableBefore =
           settled && !keyboard &&
           ReferenceEquals(dpiPressState?.Sensor, sensor)
               ? dpiPressState
               : localDpi;

       if (settled)
           dpiPressState = null;

       var stagesBefore = CaptureStages(sensor);

       var before = Get(sensor, "DpiLevelItemActive");
       var advancedBefore = GetAdvancedState(sensor);

        Dispatcher.UIThread.Post(() =>
        {
            if (busy || !sensorReady || !owner.IsVisible)
                return;

            if (!ReferenceEquals(
                sensor,
                FindPanel("SensorControlViewModel")))
                return;

            var stagesAfter = CaptureStages(sensor);

           if (stagesBefore.Rows.Length != stagesAfter.Rows.Length)
           {
               _ = ApplyStageCountAsync(
                   owner, stagesBefore, stagesAfter);
               return;
           }

           var advancedChange = AdvancedGesture(
               advancedBefore, GetAdvancedState(sensor));

           if (advancedChange != null)
           {
               _ = ApplyDirectAdvancedAsync(owner, advancedChange);
               return;
           }

           var dpiEdit = DetectDpiEdit(
               tableBefore, CaptureLocalDpi(sensor), settled);

           if (dpiEdit != null && tableBefore != null)
           {
               _ = ApplyDirectDpiEditAsync(
                   owner, dpiEdit, tableBefore);
               return;
           }

           var after = Get(sensor, "DpiLevelItemActive");

            if (after == null ||
                ReferenceEquals(before, after))
                return;

            _ = ApplyDirectStageAsync(owner, sensor, after);

        }, DispatcherPriority.Background);
    }

    private static async Task ApplyDirectStageAsync(
        Window owner,
        object sensor,
        object target)
    {
        if (busy || !sensorReady)
            return;

        busy = true;

        bool resumeRgb = LinuxLiveRgb.Active;
        bool verified = false;
        bool writeAttempted = false;

        string? identity = null;

        try
        {
            if (resumeRgb)
                LinuxLiveRgb.Stop();

            if (LinuxLiveRgb.Active)
                throw new InvalidOperationException(
                    "No se pudo liberar el transporte RGB");

            identity = await VerifyDevice();

            string current = await Read("dpi");

            var rows = Regex.Matches(
                current,
                @"(?m)^[ \t]*(\*?)[ \t]*(\d+)[ \t]+(\d+)[ \t]+(#[0-9a-fA-F]{6})[^\r\n]*$"
            );

            var levels = Items(Get(sensor, "DpiLevelItems"))
                .Where(level => Get(level, "IsEnabled") is true)
                .ToArray();

            if (rows.Count == 0 ||
                rows.Count != levels.Length)
                throw new InvalidOperationException(
                    "La tabla DPI local no coincide con el raton. " +
                    "Utiliza Ctrl+Enter para revisar los cambios.");

            int selected = Array.FindIndex(
                levels, item => ReferenceEquals(item, target));

            if (selected < 0)
                throw new InvalidOperationException(
                    "Etapa DPI no habilitada");

            for (int i = 0; i < rows.Count; i++)
            {
                int index = int.Parse(rows[i].Groups[2].Value);

                int actual = int.Parse(rows[i].Groups[3].Value);

                int local = Convert.ToInt32(
                    Get(levels[i], "X"));

                if (index != i + 1 || actual != local)
                    throw new InvalidOperationException(
                        "Existen cambios DPI pendientes. " +
                        "Utiliza Ctrl+Enter.");

                if (Get(levels[i], "Color") is not Color color)
                    throw new InvalidOperationException(
                        "Color DPI desconocido");

                string hex =
                    $"#{color.R:x2}{color.G:x2}{color.B:x2}";

                if (!hex.Equals(
                    rows[i].Groups[4].Value,
                    StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Existen colores DPI pendientes. " +
                        "Utiliza Ctrl+Enter.");
            }

            int stage = selected + 1;

            if (identity != await VerifyDevice())
                throw new InvalidOperationException(
                    "La identidad del raton ha cambiado");

            if (!owner.IsVisible)
                return;

            if (rows[selected].Groups[1].Value != "*")
            {
                writeAttempted = true;

                Console.WriteLine(
                    $"[DPI DIRECTO] Activando etapa {stage}");

                await LinuxDeviceDiscovery.ExecuteConfirmedAsync(
                    "dpi", "select", stage.ToString());
            }

            string result = await Read("dpi");

            var active = Regex.Match(
                result,
                @"(?m)^[ \t]*\*[ \t]*(\d+)[ \t]+(\d+)\b"
            );

            if (!active.Success ||
                int.Parse(active.Groups[1].Value) != stage ||
                int.Parse(active.Groups[2].Value) !=
                    Convert.ToInt32(Get(target, "X")))
                throw new InvalidOperationException(
                    "No se ha verificado la etapa solicitada");

            Set(sensor, "DpiLevelItemActive", target);

            verified = true;

            Console.WriteLine(
                $"[DPI DIRECTO VERIFICADO] " +
                $"Etapa {stage}: {active.Groups[2].Value} DPI");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                "[DPI DIRECTO ERROR] " + ex);

            if (writeAttempted && !LinuxLiveRgb.Active)
                await SynchronizeSensorAsync();

            if (owner.IsVisible)
                await Message(owner, ex.Message);
        }
        finally
        {
            try
            {
                if (verified &&
                    resumeRgb &&
                    owner.IsVisible &&
                    identity != null)
                {
                    if (identity == await VerifyDevice())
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
                busy = false;
            }
        }
    }

    private static async Task ShowAsync(Window owner)
    {
        if (busy)
            return;

        busy = true;

        try
        {
            string identity = await VerifyDevice();

            var operations = new List<Operation>();
            var notes = new List<string>();

            await CollectLights(operations, notes);
            await CollectSensor(operations, notes);
            await CollectButtons(operations, notes);



            var panel = new StackPanel
            {
                Spacing = 9,
                Margin = new Thickness(20)
            };

            panel.Children.Add(new TextBlock
            {
                Text = "Aplicar cambios al dispositivo",
                FontSize = 21
            });

            panel.Children.Add(new TextBlock
            {
                Text =
                    "Selecciona una operacion concreta. " +
                    "Nada se aplicara automaticamente. " +
                    "No se guardara en la memoria permanente.",
                TextWrapping = TextWrapping.Wrap
            });

            var dialog = new Window
            {
                Title = "NGENUITY Linux - Aplicacion protegida",
                Width = 720,
                Height = 540,
                WindowStartupLocation =
                    WindowStartupLocation.CenterOwner
            };

            if (operations.Count == 0)
                panel.Children.Add(new TextBlock
                {
                    Text = "No hay operaciones pendientes."
                });

            foreach (var operation in operations)
            {
                var button = new Button
                {
                    Content = operation.Label
                };

                button.Click += (_, _) => dialog.Close(operation);

                panel.Children.Add(button);
            }

            foreach (string note in notes)
                panel.Children.Add(new TextBlock
                {
                    Text = note,
                    TextWrapping = TextWrapping.Wrap
                });

            var cancel = new Button
            {
                Content = "Cancelar sin modificar el raton"
            };

            cancel.Click += (_, _) => dialog.Close();

            panel.Children.Add(cancel);

            dialog.Content = new ScrollViewer
            {
                Content = panel
            };

            var selected =
                await dialog.ShowDialog<Operation?>(owner);

            if (selected == null)
                return;

            if (identity != await VerifyDevice())
                throw new InvalidOperationException(
                    "El dispositivo ha cambiado");

            string output =
                selected.Arguments[0] == "polling"
                    ? await ApplyPollingVerifiedAsync(
                        selected.Arguments, identity)
                    : selected.Arguments[0] == "sensor"
                       ? await ApplyAdvancedAsync(
                            selected.Arguments, identity)
                        : await LinuxDeviceDiscovery.ExecuteConfirmedAsync(
                            selected.Arguments
                        );

            string? verification = selected.Arguments[0] switch
            {
                "brightness" => "brightness",
                "dpi" => "dpi",
                "polling" => null,
                "sensor" => null,
                "button" => "button",
                _ => null
            };

            if (verification != null)
                output += "\n" + await Read(verification);

            Console.WriteLine(
                "[OPERACION CONFIRMADA] " +
                string.Join(" ", selected.Arguments));

            await Message(owner, output);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[OPERACION] " + ex);

            await Message(owner,
                ex.Message +
                "\n\nNo se reintentara automaticamente. " +
                "Si hubo una escritura previa al error, " +
                "su resultado puede ser parcial.");
        }
        finally
        {
            busy = false;
        }
    }

    private static Task CollectLights(
        List<Operation> operations,
        List<string> notes)
    {
        notes.Add(
            "RGB: control automatico desde Iluminacion. " +
            "El brillo autonomo no responde al firmware. " +
            "La escritura de efectos internos esta bloqueada."
        );

        return Task.CompletedTask;
    }


    private static async Task<string> ApplyPollingVerifiedAsync(
        string[] arguments,
        string identity)
    {
        if (arguments.Length != 2 ||
            !int.TryParse(arguments[1], out int requested))
            throw new InvalidOperationException(
                "Frecuencia solicitada invalida");

        string result;

        Console.WriteLine(
            $"[POLLING SOLICITADO] {requested} Hz");

        // Una sola escritura. Nunca se repite.
        try
        {
            result =
                await LinuxDeviceDiscovery.ExecuteConfirmedAsync(
                    arguments);
        }
        catch (Exception ex)
        {
            result = ex.Message;

            Console.WriteLine(
                "[POLLING RESPUESTA INCOMPLETA] " +
                ex.Message);
        }

        int[] delays = { 300, 600, 1200, 2000 };

        string lastResult = "Sin respuesta";

        foreach (int delay in delays)
        {
            await Task.Delay(delay);

            try
            {
                if (identity != await VerifyDevice())
                    throw new InvalidOperationException(
                        "La identidad del dispositivo ha cambiado");

                string dpi = await Read("dpi");

                var match = Regex.Match(
                    dpi,
                    @"Polling rate:\s*(\d+)\s*Hz");

                if (!match.Success)
                {
                    lastResult = "Respuesta incompleta";
                    continue;
                }

                int actual = int.Parse(
                    match.Groups[1].Value);

                lastResult = $"Frecuencia leida: {actual} Hz";

                Console.WriteLine(
                    $"[POLLING LEIDO] {actual} Hz");

                if (actual != requested)
                    continue;

                Console.WriteLine(
                    $"[POLLING VERIFICADO] {actual} Hz");

                return
                    $"Frecuencia aplicada y verificada: {actual} Hz"
                    + "\n\n" + dpi;
            }
            catch (Exception ex)
            {
                lastResult = ex.Message;

                Console.WriteLine(
                    "[POLLING VERIFICACION] " + ex.Message);
            }
        }

        throw new InvalidOperationException(
            "No se pudo verificar el cambio de frecuencia."
            + "\n\n" + lastResult
            + "\n\nResultado inicial:\n" + result
            + "\n\nNo se ha repetido la escritura.");
    }


    private static async Task CollectSensor(
        List<Operation> operations,
        List<string> notes)
    {

        if (!sensorReady)
        {
            notes.Add(
                "Sensor: sincronizacion inicial no completada. " +
                "Escrituras bloqueadas.");

            return;
        }

        try
        {
            var sensor = FindPanel("SensorControlViewModel");

            if (sensor == null)
                return;

            string dpi = await Read("dpi");

            var rows = Regex.Matches(
                dpi,
                @"(?m)^[ \t]*(\*?)[ \t]*(\d+)[ \t]+(\d+)[ \t]+(#[0-9a-fA-F]{6})[^\r\n]*$"
            );

            var levels = Items(Get(sensor, "DpiLevelItems"))
                .Where(level => Get(level, "IsEnabled") is true)
                .ToArray();

            if (rows.Count == 0 ||
                rows.Count != levels.Length)
            {
                notes.Add(
                    "DPI: numero de etapas distinto. " +
                    "No se modificaran automaticamente.");

                return;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                int stage = int.Parse(rows[i].Groups[2].Value);
                int actual = int.Parse(rows[i].Groups[3].Value);
                int desired = Convert.ToInt32(Get(levels[i], "X"));

                if (actual != desired)
                    operations.Add(new Operation(
                        $"DPI etapa {stage}: {actual} -> {desired}",
                        new[]
                        {
                            "dpi", "set",
                            stage.ToString(), desired.ToString()
                        }
                    ));

                if (Get(levels[i], "Color") is Color color)
                {
                    string hex =
                        $"#{color.R:x2}{color.G:x2}{color.B:x2}";

                    if (!hex.Equals(
                        rows[i].Groups[4].Value,
                        StringComparison.OrdinalIgnoreCase))
                        operations.Add(new Operation(
                            $"Color DPI etapa {stage}: {hex}",
                            new[]
                            {
                                "dpi", "color",
                                stage.ToString(), hex
                            }
                        ));
                }

                if (ReferenceEquals(
                        levels[i], Get(sensor, "DpiLevelItemActive")) &&
                    rows[i].Groups[1].Value != "*")
                    operations.Add(new Operation(
                        $"Activar etapa DPI {stage}",
                        new[] { "dpi", "select", stage.ToString() }
                    ));
            }

            string rateName = Get(
                Get(sensor, "SelectedPollingRateItem"),
                "TargetType")?.ToString() ?? "";

            var rate = Regex.Match(
                rateName, @"Rate(\d+)(KHz|Hz)");

            var current = Regex.Match(
                dpi, @"Polling rate:\s*(\d+)");

            if (rate.Success && current.Success)
            {
                int hz = int.Parse(rate.Groups[1].Value) *
                    (rate.Groups[2].Value == "KHz" ? 1000 : 1);

                if (hz != int.Parse(current.Groups[1].Value))
                    operations.Add(new Operation(
                        $"Polling rate: {hz} Hz",
                        new[] { "polling", hz.ToString() }
                    ));
            }

           await CollectAdvancedAsync(sensor, operations, notes);
        }
        catch (Exception ex)
        {
            notes.Add("Sensor: " + ex.Message);
        }
    }

    private static Task CollectButtons(
        List<Operation> operations,
        List<string> notes)
    {
        notes.Add(
            knownButtons == null
                ? "Botones: contenido desconocido."
                : "Botones: puente conectado."
        );

        return Task.CompletedTask;
    }

    private static async Task Message(
        Window owner, string message)
    {
        var dialog = new Window
        {
            Title = "Resultado del dispositivo",
            Width = 600,
            Height = 320,
            WindowStartupLocation =
                WindowStartupLocation.CenterOwner
        };

        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12
        };

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap
        });

        var close = new Button
        {
            Content = "Cerrar"
        };

        close.Click += (_, _) => dialog.Close();

        panel.Children.Add(close);

        dialog.Content = new ScrollViewer
        {
            Content = panel
        };

        await dialog.ShowDialog(owner);
    }
}
