using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace OledMonitor;

/// <summary>Decalage courant applique au dessin, pour preserver l'ecran OLED.</summary>
public readonly record struct Decalage(int X, int Y)
{
    public static readonly Decalage Zero = new(0, 0);
}

/// <summary>Dessine les pages et les convertit au format attendu par l'ecran : 1 bit par pixel.</summary>
public sealed partial class Rendu : IDisposable
{
    private readonly Font _etiquette = new("Segoe UI", 10, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _valeur = new("Segoe UI", 25, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _moyen = new("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel);

    /// <summary>Pour un titre reparti sur deux lignes : deux lignes de 14 px ne tiendraient pas.</summary>
    private readonly Font _enroule = new("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
    private readonly Font _petit = new("Segoe UI", 11, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly SolidBrush _blanc = new(Color.White);
    private readonly Pen _trait = new(Color.White, 1);

    private static readonly StringFormat Gauche = new()
    {
        Alignment = StringAlignment.Near,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
    };

    private static readonly StringFormat Droite = new()
    {
        Alignment = StringAlignment.Far,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
    };

    /// <summary>
    /// Marge reservee tout autour du dessin. C'est elle qui rend le decalage
    /// anti-marquage possible : le contenu est compose dans une zone plus petite
    /// que l'ecran, et peut donc glisser dans les deux sens sans jamais etre rogne.
    /// </summary>
    public int Marge { get; set; } = 2;

    /// <summary>Largeur reellement disponible pour le dessin, marge deduite.</summary>
    public int LargeurUtile => 128 - 2 * Marge;

    private readonly Bitmap _pourMesure = new(1, 1, PixelFormat.Format32bppArgb);
    private readonly Graphics _mesure;

    public Rendu() => _mesure = Graphics.FromImage(_pourMesure);

    private Graphics Toile(Bitmap bmp, Decalage d)
    {
        var g = Graphics.FromImage(bmp);
        g.Clear(Color.Black);
        // Pas d'antialiasing : l'ecran est monochrome, le lissage ne produirait que du bruit.
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.TranslateTransform(Marge + d.X, Marge + d.Y);
        return g;
    }

    private static string Ent(double? v) => v is null ? "--" : ((int)Math.Round(v.Value)).ToString();

    /// <summary>Page 1 : les deux temperatures qui comptent, en gros.</summary>
    public Bitmap PageTemperatures(Releve r, Decalage d)
    {
        var bmp = new Bitmap(128, 40, PixelFormat.Format32bppArgb);
        using var g = Toile(bmp, d);
        var hauteur = 40 - 2 * Marge;
        var milieu = LargeurUtile / 2f;
        var demi = milieu - 3;

        g.DrawLine(_trait, milieu, 3, milieu, hauteur - 3);
        DemiTemperature(g, 0, demi, hauteur, "CPU", r.TempCpu);
        DemiTemperature(g, milieu + 3, demi, hauteur, "GPU", r.TempGpu);
        return bmp;
    }

    private void DemiTemperature(Graphics g, float x0, float largeur, float hauteur, string etiquette, double? valeur)
    {
        g.DrawString(etiquette, _etiquette, _blanc, new RectangleF(x0 + 1, 0, largeur - 2, 11), Gauche);
        g.DrawString(Ent(valeur), _valeur, _blanc, new RectangleF(x0, 9, largeur - 11, hauteur - 9), Droite);
        // Le rond du degre, dessine plutot qu'ecrit : a cette taille un glyphe serait illisible.
        g.DrawEllipse(_trait, x0 + largeur - 8, 15, 4, 4);
    }

    /// <summary>Page 2 : les regimes des ventilateurs.</summary>
    public Bitmap PageVentilateurs(Releve r, Config cfg, Decalage d)
    {
        var bmp = new Bitmap(128, 40, PixelFormat.Format32bppArgb);
        using var g = Toile(bmp, d);
        var hauteurLigne = (40 - 2 * Marge) / 3f;

        var ligne = 0;
        foreach (var (capteur, etiquette) in cfg.Ventilateurs)
        {
            if (ligne >= 3) break;
            var y = ligne * hauteurLigne;
            var rpm = r.Ventilateurs.TryGetValue(capteur, out var v) ? ((int)v).ToString() : "--";
            g.DrawString(etiquette, _petit, _blanc, new RectangleF(0, y, 32, hauteurLigne), Gauche);
            g.DrawString(rpm, _moyen, _blanc, new RectangleF(28, y, 58, hauteurLigne), Droite);
            g.DrawString("rpm", _petit, _blanc, new RectangleF(90, y, 32, hauteurLigne), Gauche);
            ligne++;
        }
        if (ligne == 0)
            g.DrawString("aucun ventilo lu", _petit, _blanc, new RectangleF(0, 0, LargeurUtile, 40 - 2 * Marge), Gauche);
        return bmp;
    }

    /// <summary>Page 3 : charges et consommation.</summary>
    public Bitmap PageCharges(Releve r, Decalage d)
    {
        var bmp = new Bitmap(128, 40, PixelFormat.Format32bppArgb);
        using var g = Toile(bmp, d);
        var hauteur = 40 - 2 * Marge;
        var demi = (hauteur - 2) / 2f;

        LigneCharge(g, 0, demi, "CPU", r.ChargeCpu, r.WattsCpu);
        g.DrawLine(_trait, 0, demi + 1, LargeurUtile, demi + 1);
        LigneCharge(g, demi + 2, demi, "GPU", r.ChargeGpu, r.WattsGpu);
        return bmp;
    }

    private void LigneCharge(Graphics g, float y, float hauteur, string etiquette, double? pourcent, double? watts)
    {
        g.DrawString(etiquette, _petit, _blanc, new RectangleF(0, y, 28, hauteur), Gauche);
        g.DrawString(Ent(pourcent) + "%", _moyen, _blanc, new RectangleF(22, y, 44, hauteur), Droite);
        g.DrawString(Ent(watts) + "W", _moyen, _blanc, new RectangleF(68, y, 54, hauteur), Droite);
    }

    public static Bitmap PageNoire(int hauteur) => new(128, hauteur, PixelFormat.Format32bppArgb);

    /// <summary>
    /// Empaquette l'image en 1 bit par pixel : un octet pour huit pixels, bit de
    /// poids fort a gauche, lignes de haut en bas. 1 = pixel allume.
    /// </summary>
    public static byte[] Empaqueter(Bitmap bmp)
    {
        var largeur = bmp.Width;
        var hauteur = bmp.Height;
        if (largeur % 8 != 0)
            throw new ArgumentException("La largeur doit etre un multiple de 8.", nameof(bmp));

        var sortie = new byte[largeur * hauteur / 8];

        var donnees = bmp.LockBits(new Rectangle(0, 0, largeur, hauteur),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                var basePtr = (byte*)donnees.Scan0;
                var index = 0;
                for (var y = 0; y < hauteur; y++)
                {
                    var ligne = basePtr + y * donnees.Stride;
                    for (var xo = 0; xo < largeur; xo += 8)
                    {
                        byte octet = 0;
                        for (var b = 0; b < 8; b++)
                        {
                            var px = ligne + (xo + b) * 4;
                            var lum = (px[0] + px[1] + px[2]) / 3;
                            if (lum > 127) octet |= (byte)(0x80 >> b);
                        }
                        sortie[index++] = octet;
                    }
                }
            }
        }
        finally
        {
            bmp.UnlockBits(donnees);
        }
        return sortie;
    }

    public void Dispose()
    {
        _mesure.Dispose();
        _pourMesure.Dispose();
        _etiquette.Dispose();
        _valeur.Dispose();
        _moyen.Dispose();
        _enroule.Dispose();
        _petit.Dispose();
        _blanc.Dispose();
        _trait.Dispose();
    }
}
