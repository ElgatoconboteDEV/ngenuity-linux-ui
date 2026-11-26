
using Avalonia.Controls;
using Avalonia.Media;
using HXN.ViewModels.Effects.Software;

namespace LinuxOriginal;

internal static class Lights
{
    public static string Rgb(Color color) => $"#{color.R:x2}{color.G:x2}{color.B:x2}";
    public static (Control View, SWEffectViewModelBase Model) Create(string name)
    {
        var type = name switch {
            "solid" => "Solid", "breathing" => "Breathing", "alternating" => "Alternating",
            "confetti" => "Confetti", "spectrum" => "SpectrumWave", "wave" => "Wave", "sunrise" => "Sunrise",
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        var assembly = typeof(SolidViewModel).Assembly;
        var vm = (SWEffectViewModelBase)Activator.CreateInstance(assembly.GetType($"HXN.ViewModels.Effects.Software.{type}ViewModel", true)!)!;
        var view = (Control)Activator.CreateInstance(assembly.GetType($"HXN.Views.Effects.Software.{type}View", true)!)!;
        if (vm is AlternatingViewModel) vm.IsActive = true;
        if (vm is SpectrumWaveViewModel spectrum) spectrum.DirectionIsEnabled = false;
        if (vm is WaveViewModel wave) wave.DirectionIsEnabled = false;
        view.DataContext = vm;
        return (view, vm);
    }

    public static string[] Command(string name, SWEffectViewModelBase vm)
    {
        var args = new List<string> { "lighting", name };
        if (vm.Angle != 0 || vm.IsRandomize) throw new InvalidOperationException("Este ajuste de dirección o color aleatorio no está disponible en el CLI.");
        if (vm.Opacity != 100) throw new InvalidOperationException("El CLI admite opacidad del efecto al 100 %. Ajusta el brillo global por separado.");
        switch (vm) {
            case SolidViewModel or BreathingViewModel:
                args.Add(Rgb(vm.PaletteCurrentColor.SolidColor)); break;
            case AlternatingViewModel alternating:
                args.Add(Rgb(alternating.Color1)); args.Add(Rgb(alternating.Color2));
                if (alternating.IsGradient) args.Add("--gradient");
                if (alternating.MinUnits != 4) throw new InvalidOperationException("El CLI solo admite el tamaño de alternancia predeterminado.");
                break;
            case SpectrumWaveViewModel spectrum: args.AddRange(spectrum.GradientCurrentColor.Colors.Select(c => Rgb(c.Color))); break;
            case WaveViewModel wave:
                var stops = wave.GradientCurrentColor.Colors;
                if (stops.Count < 2 || stops.Where((c, i) => Math.Abs(c.Position - (double)i / (stops.Count - 1)) > 0.002).Any())
                    throw new InvalidOperationException("El CLI admite puntos de color espaciados uniformemente.");
                args.AddRange(stops.Select(c => Rgb(c.Color))); break;
        }
        if (name != "solid") args.AddRange(["--speed", ((int)Math.Round(vm.SpeedPercentage)).ToString()]);
        return args.ToArray();
    }
}

