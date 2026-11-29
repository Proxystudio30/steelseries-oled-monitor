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
        // Toutes les mises en forme du GameDAC, avec un titre court puis un titre long.
        var courte = new InfoMusique("Nightcall", "Kavinsky", 0.37,
            TimeSpan.FromSeconds(154), TimeSpan.FromSeconds(258));
        var longue = new InfoMusique("Tous les memes - version longue", "Stromae", 0.72,
            TimeSpan.FromSeconds(212), TimeSpan.FromSeconds(295));

        courte = courte with { Onde = OndeFactice(0.37), Niveaux = SpectreFactice(3) };
        longue = longue with { Onde = OndeFactice(0.72), Niveaux = SpectreFactice(11) };

        foreach (var style in Rendu.StylesMusique)
        {
            Ecrire(dossier, $"musique-{style}-court",
                rendu.PageMusique(style, courte, 0, Decalage.Zero, fige: true));
            Ecrire(dossier, $"musique-{style}-long",
                rendu.PageMusique(style, longue, 0, Decalage.Zero, fige: true));
        }
        PlancheMusique(dossier, rendu, courte, longue);

        // Les deux extremes du decalage : si rien n'est rogne ici, rien ne le sera jamais.
        var a = cfg.AmplitudeDecalage;
        Ecrire(dossier, "7-decalage-min", rendu.PageTemperatures(charge, new Decalage(-a, -a)));
        Ecrire(dossier, "8-decalage-max", rendu.PageTemperatures(charge, new Decalage(a, a)));

        var d = new DecalageOled(cfg.AmplitudeDecalage, cfg.PeriodeDecalageSecondes);
        Console.WriteLine($"Apercus ecrits dans {dossier}");
        Console.WriteLine($"Decalage : {d.NombrePositions} positions, cycle complet en {d.DureeCycle.TotalMinutes:0} minutes.");
    }

    /// <summary>
    /// Planche de contact : toutes les mises en forme du GameDAC cote a cote,
    /// avec un titre court et un titre long, pour pouvoir choisir d'un coup d'oeil.
    /// </summary>
    /// <summary>
    /// Un histogramme plausible pour l'apercu, rempli jusqu'a l'avancement donne.
    /// A l'usage, il se remplit avec le son reellement joue.
    /// </summary>
    /// <summary>
    /// Un spectre plausible pour l'apercu : beaucoup d'energie dans les graves,
    /// une decroissance vers les aigus, et du relief. A l'usage, il vient de la
    /// transformee de Fourier du son reellement joue.
    /// </summary>
    private static double[] SpectreFactice(int graine)
    {
        var alea = new Random(graine);
        var colonnes = new double[Rendu.CasesOnde];
        for (var i = 0; i < colonnes.Length; i++)
        {
            var part = (double)i / colonnes.Length;
            var pente = Math.Pow(1 - part, 1.3);
            var relief = 0.55 + 0.45 * alea.NextDouble();
            colonnes[i] = Math.Clamp(pente * relief + 0.05, 0, 1);
        }
        return colonnes;
    }

    private static Histogramme OndeFactice(double avancement)
    {
        var onde = new Histogramme(Rendu.CasesOnde);
        var alea = new Random(7);
        var jusqua = (int)(avancement * Rendu.CasesOnde);
        for (var i = 0; i < jusqua; i++)
        {
            // Un couplet plus calme, un refrain plus fort, et du relief par-dessus.
            // Plusieurs echantillons par case, comme a l'usage reel.
            var structure = 0.40 + 0.30 * Math.Sin(i / 7.0) + 0.12 * Math.Sin(i / 2.3);
            for (var k = 0; k < 20; k++)
            {
                var relief = alea.NextDouble() * 0.35;
                onde.Enregistrer((i + 0.5) / Rendu.CasesOnde, Math.Clamp(structure + relief, 0.02, 1));
            }
        }
        return onde;
    }

    private static void PlancheMusique(string dossier, Rendu rendu, InfoMusique courte, InfoMusique longue)
    {
        const int zoom = 3;
        const int largeurTuile = 128 * zoom;
        const int hauteurTuile = 52 * zoom;
        const int colonneTexte = 132;
        const int marge = 18;
        const int enTete = 44;

        var styles = Rendu.StylesMusique;
        var largeur = colonneTexte + 2 * largeurTuile + 4 * marge;
        var hauteur = enTete + styles.Length * (hauteurTuile + marge) + marge;

        using var planche = new Bitmap(largeur, hauteur, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(planche);
        g.Clear(Color.FromArgb(18, 18, 22));
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using var policeNom = new Font("Segoe UI", 15, FontStyle.Bold, GraphicsUnit.Pixel);
        using var policeTitre = new Font("Segoe UI", 14, FontStyle.Regular, GraphicsUnit.Pixel);
        using var encre = new SolidBrush(Color.White);
        using var encrePale = new SolidBrush(Color.FromArgb(150, 150, 160));

        g.DrawString("Mises en forme du GameDAC (128x52)", policeNom, encre, marge, 14);
        g.DrawString("titre court", policeTitre, encrePale, colonneTexte + 2 * marge, enTete - 18);
        g.DrawString("titre long", policeTitre, encrePale,
            colonneTexte + 3 * marge + largeurTuile, enTete - 18);

        for (var i = 0; i < styles.Length; i++)
        {
            var y = enTete + i * (hauteurTuile + marge);
            g.DrawString(styles[i], policeNom, encre, marge, y + hauteurTuile / 2f - 10);

            Coller(g, rendu, styles[i], courte, colonneTexte + 2 * marge, y, zoom);
            Coller(g, rendu, styles[i], longue, colonneTexte + 3 * marge + largeurTuile, y, zoom);
        }

        planche.Save(Path.Combine(dossier, "0-planche-musique.png"), ImageFormat.Png);
    }

    private static void Coller(Graphics g, Rendu rendu, string style, InfoMusique info, int x, int y, int zoom)
    {
        using var page = rendu.PageMusique(style, info, 0, Decalage.Zero, fige: true);
        var bits = Rendu.Empaqueter(page);
        using var relu = Depaqueter(bits, page.Width, page.Height);
        g.DrawImage(relu, x, y, page.Width * zoom, page.Height * zoom);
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
