using System.Drawing;
using System.Drawing.Imaging;

namespace OledMonitor;

/// <summary>
/// Mode apercu : dessine chaque page avec des valeurs plausibles et les enregistre
/// en PNG, agrandies, pour juger la mise en page sans toucher aux ecrans.
/// Les images sont reconstruites a partir des octets reellement envoyes, donc
/// elles montrent ce que l'ecran recoit et non une maquette.
/// </summary>
internal static class Apercu
{
    public static void Generer(string dossier)
    {
        Directory.CreateDirectory(dossier);
        var cfg = new Config();
        using var rendu = new Rendu { Marge = cfg.AmplitudeDecalage };

        var charge = new Releve
        {
            TempCpu = 86, TempGpu = 71, TempSysteme = 48, TempVram = 74,
            ChargeCpu = 98, ChargeGpu = 99, WattsCpu = 168, WattsGpu = 547,
        };
        charge.Ventilateurs["System Fan #1"] = 1680;
        charge.Ventilateurs["System Fan #2"] = 1240;
        charge.Ventilateurs["System Fan #3"] = 1390;

        var repos = new Releve
        {
            TempCpu = 62, TempGpu = 30, TempSysteme = 35, TempVram = 38,
            ChargeCpu = 10, ChargeGpu = 1, WattsCpu = 79, WattsGpu = 74,
        };
        repos.Ventilateurs["System Fan #1"] = 972;
        repos.Ventilateurs["System Fan #2"] = 696;
        repos.Ventilateurs["System Fan #3"] = 804;

        Ecrire(dossier, "1-temperatures-charge", rendu.PageTemperatures(charge, Decalage.Zero));
        Ecrire(dossier, "2-temperatures-repos", rendu.PageTemperatures(repos, Decalage.Zero));
        Ecrire(dossier, "3-ventilateurs", rendu.PageVentilateurs(repos, cfg, Decalage.Zero));
        Ecrire(dossier, "4-charges", rendu.PageCharges(charge, Decalage.Zero));
        Ecrire(dossier, "5-musique-courte", rendu.PageMusique(
            "Nightcall", "Kavinsky", 0, Decalage.Zero, fige: true, avancement: 0.37));
        Ecrire(dossier, "6-musique-defilement", rendu.PageMusique(
            "Tous les memes - version longue", "Stromae", 34, Decalage.Zero));
        // L'image qui reste a l'ecran une fois le defilement termine.
        Ecrire(dossier, "6b-musique-figee", rendu.PageMusique(
            "Tous les memes - version longue", "Stromae", 0, Decalage.Zero, fige: true, avancement: 0.72));

        // Les deux extremes du decalage : si rien n'est rogne ici, rien ne le sera jamais.
        var a = cfg.AmplitudeDecalage;
        Ecrire(dossier, "7-decalage-min", rendu.PageTemperatures(charge, new Decalage(-a, -a)));
        Ecrire(dossier, "8-decalage-max", rendu.PageTemperatures(charge, new Decalage(a, a)));

        var d = new DecalageOled(cfg.AmplitudeDecalage, cfg.PeriodeDecalageSecondes);
        Console.WriteLine($"Apercus ecrits dans {dossier}");
        Console.WriteLine($"Decalage : {d.NombrePositions} positions, cycle complet en {d.DureeCycle.TotalMinutes:0} minutes.");
    }

    private static void Ecrire(string dossier, string nom, Bitmap bmp)
    {
        using (bmp)
        {
            var bits = Rendu.Empaqueter(bmp);
            using var relu = Depaqueter(bits, bmp.Width, bmp.Height);
            using var grand = Agrandir(relu, 4);
            grand.Save(Path.Combine(dossier, nom + ".png"), ImageFormat.Png);
        }
    }

    /// <summary>Reconstruit l'image a partir des octets envoyes a l'ecran.</summary>
    private static Bitmap Depaqueter(byte[] bits, int largeur, int hauteur)
    {
        var bmp = new Bitmap(largeur, hauteur, PixelFormat.Format32bppArgb);
        var index = 0;
        for (var y = 0; y < hauteur; y++)
        for (var xo = 0; xo < largeur; xo += 8)
        {
            var octet = bits[index++];
            for (var b = 0; b < 8; b++)
            {
                var allume = (octet & (0x80 >> b)) != 0;
                bmp.SetPixel(xo + b, y, allume ? Color.White : Color.Black);
            }
        }
        return bmp;
    }

    private static Bitmap Agrandir(Bitmap source, int facteur)
    {
        var grand = new Bitmap(source.Width * facteur, source.Height * facteur, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(grand);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(source, 0, 0, grand.Width, grand.Height);
        return grand;
    }
}
