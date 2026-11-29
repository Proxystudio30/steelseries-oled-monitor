using LibreHardwareMonitor.Hardware;

namespace OledMonitor;

/// <summary>Instantane des valeurs qui nous interessent.</summary>
public sealed class Releve
{
    public double? TempCpu, TempGpu, TempSysteme, TempVram;
    public double? ChargeCpu, ChargeGpu;
    public double? WattsCpu, WattsGpu;
    public readonly Dictionary<string, double> Ventilateurs = new();

    /// <summary>Vrai si au moins une temperature a pu etre lue (donc si l'elevation est effective).</summary>
    public bool CpuLisible => TempCpu is > 0;
}

/// <summary>Lecture des capteurs materiels via LibreHardwareMonitorLib.</summary>
public sealed class Capteurs : IDisposable
{
    private readonly Computer _pc;
    private readonly Config _config;

    public Capteurs(Config config)
    {
        _config = config;
        _pc = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
        };
        _pc.Open();
    }

    private static void Rafraichir(IHardware hw)
    {
        hw.Update();
        foreach (var sous in hw.SubHardware) Rafraichir(sous);
    }

    private static IEnumerable<(IHardware Hw, ISensor S)> Parcourir(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return (hw, s);
        foreach (var sous in hw.SubHardware)
            foreach (var x in Parcourir(sous))
                yield return x;
    }

    public Releve Lire()
    {
        foreach (var hw in _pc.Hardware) Rafraichir(hw);
        var r = new Releve();

        foreach (var hw in _pc.Hardware)
        foreach (var (proprietaire, s) in Parcourir(hw))
        {
            var val = s.Value;
            if (val is null || double.IsNaN(val.Value)) continue;
            var v = (double)val.Value;
            var type = proprietaire.HardwareType;

            switch (s.SensorType)
            {
                case SensorType.Temperature when type == HardwareType.Cpu && s.Name == _config.CapteurTempCpu:
                    r.TempCpu = v; break;
                case SensorType.Temperature when type == HardwareType.GpuNvidia && s.Name == "GPU Core":
                    r.TempGpu = v; break;
                case SensorType.Temperature when type == HardwareType.GpuNvidia && s.Name.Contains("Memory Junction"):
                    r.TempVram = v; break;
                case SensorType.Temperature when type == HardwareType.Motherboard || type == HardwareType.SuperIO:
                    // La sonde systeme de la carte mere : on prend la premiere qui ressemble a "System".
                    if (r.TempSysteme is null && (s.Name.Contains("System") || s.Name.Contains("Temperature #2")))
                        r.TempSysteme = v;
                    break;

                case SensorType.Load when type == HardwareType.Cpu && s.Name == "CPU Total":
                    r.ChargeCpu = v; break;
                case SensorType.Load when type == HardwareType.GpuNvidia && s.Name == "GPU Core":
                    r.ChargeGpu = v; break;

                case SensorType.Power when type == HardwareType.Cpu && s.Name == "Package":
                    r.WattsCpu = v; break;
                case SensorType.Power when type == HardwareType.GpuNvidia && s.Name.StartsWith("GPU Package"):
                    r.WattsGpu = v; break;

                case SensorType.Fan when v > 0:
                    r.Ventilateurs[s.Name] = v; break;
            }
        }

        return r;
    }

    /// <summary>Ecrit la liste complete des capteurs, pour pouvoir ajuster config.json.</summary>
    public void EcrireInventaire(string chemin)
    {
        foreach (var hw in _pc.Hardware) Rafraichir(hw);
        using var w = new StreamWriter(chemin, false);
        w.WriteLine($"Inventaire des capteurs - {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        w.WriteLine(new string('-', 78));
        foreach (var hw in _pc.Hardware)
        {
            w.WriteLine();
            w.WriteLine($"[{hw.HardwareType}] {hw.Name}");
            foreach (var (proprietaire, s) in Parcourir(hw))
                w.WriteLine($"    {proprietaire.Name,-34} {s.SensorType,-12} {s.Name,-26} {s.Value}");
        }
    }

    public void Dispose() => _pc.Close();
}
