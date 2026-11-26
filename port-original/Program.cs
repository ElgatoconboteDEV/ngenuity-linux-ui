using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using DryIoc;
using Splat;
using Splat.DryIoc;
using Microsoft.Extensions.Configuration;

namespace LinuxOriginal;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Console.Error.WriteLine(e.ExceptionObject);

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            e.SetObserved();
        };

        try
        {
            return AppBuilder
                .Configure<LinuxApp>()
                .UsePlatformDetect()
                .With(new X11PlatformOptions
                {
                    RenderingMode =
                        new[] { X11RenderingMode.Software }
                })

                .WithInterFont()
                .With(new FontManagerOptions
                {
                    DefaultFamilyName = "fonts:Inter#Inter",
                    FontFamilyMappings =
                        new Dictionary<string, FontFamily>
                        {
                            ["Segoe UI"] =
                                new FontFamily("fonts:Inter#Inter")
                        }
                })
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}

public sealed class LinuxApp : HXN.App
{
    private Container? services;

    private static readonly Assembly Original =
        typeof(HXN.App).Assembly;

    private static Type ResolveType(string name)
    {
        return Original.GetType(name, true)!;
    }


    private void RegisterOriginalManager(
        Type contract,
        Type implementation)
    {
        var extension = Original.GetType(
            "DryIoc.ServiceExtension", true)!;

        foreach (var candidate in extension.GetMethods(
            BindingFlags.Public |
            BindingFlags.NonPublic |
            BindingFlags.Static))
        {
            if (candidate.Name != "Register" ||
                !candidate.IsGenericMethodDefinition ||
                candidate.GetGenericArguments().Length != 2)
                continue;

            var method = candidate.MakeGenericMethod(
                contract, implementation);

            var parameters = method.GetParameters();

            if (parameters.Length == 0 ||
                !parameters[0].ParameterType
                    .IsInstanceOfType(services))
                continue;

            var arguments = new object?[parameters.Length];
            arguments[0] = services;

            bool compatible = true;

            for (int i = 1; i < parameters.Length; i++)
            {
                var parameter = parameters[i];

                if (parameter.ParameterType != typeof(object) &&
                    parameter.ParameterType
                        .IsInstanceOfType(Reuse.Singleton))
                {
                    arguments[i] = Reuse.Singleton;
                }
                else if (parameter.HasDefaultValue)
                {
                    arguments[i] = parameter.DefaultValue;
                }
                else
                {
                    compatible = false;
                    break;
                }
            }

            if (!compatible)
                continue;

            method.Invoke(null, arguments);

            Console.WriteLine(
                "[REGISTRO ORIGINAL] " + implementation.FullName);

            return;
        }

        services!.Register(
            contract, implementation, Reuse.Singleton);

        foreach (string key in new[]
        {
            implementation.Name,
            implementation.FullName!,
            implementation.AssemblyQualifiedName!
        }.Distinct())
        {
            services.Register(
                contract,
                implementation,
                Reuse.Singleton,
                serviceKey: key);

            Console.WriteLine("[CONTRATO] " + key);
        }
    }

    public override void RegisterServices()
    {
        Console.WriteLine("[LINUX] Registro de servicios");


        // Inicializar Avalonia sin ejecutar HXN.App.RegisterServices.
        var registerAvalonia = typeof(Application).GetMethod(
            "RegisterServices",
            BindingFlags.Public |
            BindingFlags.Instance |
            BindingFlags.DeclaredOnly
        )!;

        var initializeAvalonia =
            new System.Reflection.Emit.DynamicMethod(
                "InitializeAvaloniaServices",
                typeof(void),
                new[] { typeof(Application) },
                typeof(LinuxApp),
                true
            );

        var il = initializeAvalonia.GetILGenerator();

        il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0);
        il.Emit(System.Reflection.Emit.OpCodes.Call, registerAvalonia);
        il.Emit(System.Reflection.Emit.OpCodes.Ret);

        var initialize =
            (Action<Application>)initializeAvalonia.CreateDelegate(
                typeof(Action<Application>)
            );

        initialize(this);

        Console.WriteLine(
            "[AVALONIA] Servicios graficos originales inicializados"
        );

        services = new Container();

        IConfigurationRoot config =
            new ConfigurationBuilder().Build();

        services.RegisterInstance(config);

        Type manager = ResolveType(
            "HXN.IPC.Managers.IServiceManager"
        );

        foreach (string name in new[]
        {
            "CommunicationHubManager",
            "AudioEngineManager",
            "LightEngineManager"
        })
        {
            Type implementation = ResolveType(
                "HXN.IPC.Managers." + name
            );

            RegisterOriginalManager(manager, implementation);

            Console.WriteLine("[SERVICIO] " + name);
        }

        services.Register(
            ResolveType("HXN.Services.IAppState"),
            ResolveType("HXN.Services.AppState"),
            Reuse.Singleton
        );

        services.Register(
            ResolveType(
                "HXN.ViewModels.General.VirtualDemoViewModel"
            ),
            Reuse.Singleton
        );


        RegisterOriginalManager(
            ResolveType("HXN.Services.Drivers.IDriverService"),
            ResolveType("HXN.Services.Drivers.AudioEngineDriverService")
        );

        Console.WriteLine(
            "[SERVICIO] AudioEngineDriverService registrado sin iniciar"
        );


        services.Register<
            HXN.Platform.Services.Mouse.IMousePropertiesService,
            LinuxMouseProperties
        >(Reuse.Singleton);


        // Preservar los contratos originales de configuracion.
        // No iniciar los servicios de actualizacion.

        LinuxUpdateGuard.Install();

        Type containerService = ResolveType(
            "HXN.Services.Containers.IContainerService"
        );

        foreach (string serviceName in new[]
        {
            "AppUpdateService",
            "NetworkCheckService"
        })
        {
            RegisterOriginalManager(
                containerService,
                ResolveType(
                    "HXN.Services.Containers." + serviceName
                )
            );

            Console.WriteLine(
                "[SERVICIO PASIVO] " + serviceName
            );
        }

        services.Register<
            HXN.Platform.Services.General.IAutoLaunchService,
            LinuxAutoLaunch
        >(Reuse.Singleton);

        Console.WriteLine(
            "[SERVICIO] AutoLaunch Linux XDG"
        );

        services.UseDryIocDependencyResolver();


        Console.WriteLine("[LINUX] Servicios registrados");
    }

    public override void Initialize()
    {
        Console.WriteLine("[ORIGINAL] Cargando App.axaml");

        base.Initialize();

        Console.WriteLine(
            "[XAML] Plantillas globales: " + DataTemplates.Count
        );

        foreach (var template in DataTemplates)
        {
            Console.WriteLine(
                "[PLANTILLA] " + template.GetType().FullName
            );
        }

        Console.WriteLine(
            "[XAML] Estilos globales: " + Styles.Count
        );


        Console.WriteLine("[ORIGINAL] Recursos y estilos cargados");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime
            is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        Console.WriteLine("[ORIGINAL] Creando MainWindow");

        LinuxSafeApply.Install();

        var window = new LinuxMainWindow();
        LinuxSafeApply.Bind(window);

        desktop.MainWindow = window;

        Console.WriteLine("[ORIGINAL] Creando MainWindowViewModel");

        window.DataContext =
            new HXN.ViewModels.MainWindowViewModel();

        desktop.ShutdownMode =
            ShutdownMode.OnLastWindowClose;

        window.Opened += async (_, _) =>
        {
            await LinuxDeviceDiscovery.RefreshAsync();
        };

        window.Opened += (_, _) =>
        {
            Console.WriteLine(
                "[OK] Ventana original de NGENUITY abierta"
            );

            Console.WriteLine(
                "[BACKEND] " +
                Environment.GetEnvironmentVariable("NG_CLI")
            );
        };

        Console.WriteLine("[ORIGINAL] Inicializacion completada");
    }
}

public sealed class LinuxMainWindow : HXN.Views.MainWindow
{
    protected override void OnClosing(
        WindowClosingEventArgs e)
    {
        e.Cancel = false;
    }
}
