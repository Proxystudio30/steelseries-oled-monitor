using System.Drawing;
using System.Drawing.Imaging;

namespace OledMonitor;

/// <summary>Ce qu'il y a a montrer sur l'ecran du GameDAC.</summary>
public readonly record struct InfoMusique(
    string Titre,
    string Artiste,
    double? Avancement,
    TimeSpan? Ecoule,
    TimeSpan? Duree,
    Histogramme? Onde = null);

/// <summary>
/// Les mises en forme de l'ecran du GameDAC (128x52).
///
/// Aucune n'affiche d'en-tete "Lecture" : sur 48 pixels utiles, une bande qui
/// repete ce que l'utilisateur sait deja coute un tiers de la hauteur.
/// </summary>
public sealed partial class Rendu
{
    public static readonly string[] StylesMusique =
        { "Onde", "Titre", "Centre", "Compteur", "Laterale", "Geant" };

    /// <summary>
    /// Nombre de barres de l'histogramme. Choisi pour un pas de 2 pixels sur les
    /// 124 pixels utiles : une barre pleine et un pixel de respiration.
    /// </summary>
    public const int CasesOnde = 62;

    private static readonly StringFormat Enveloppe = new()
    {
        Alignment = StringAlignment.Near,
        LineAlignment = StringAlignment.Near,
        Trimming = StringTrimming.EllipsisCharacter,
    };

    private static readonly StringFormat Centre = new()
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
    };

    private static string Horloge(TimeSpan? t) =>
        t is null ? "--:--" : $"{(int)t.Value.TotalMinutes}:{t.Value.Seconds:00}";

    public Bitmap PageMusique(string style, InfoMusique info, float defilement, Decalage d, bool fige)
    {
        var bmp = new Bitmap(128, 52, PixelFormat.Format32bppArgb);
        using var g = Toile(bmp, d);
        var l = LargeurUtile;
        var h = 52 - 2 * Marge;

        switch (style)
        {
            case "Onde": StyleOnde(g, info, defilement, fige, l, h); break;
            case "Centre": StyleCentre(g, info, defilement, fige, l, h); break;
            case "Compteur": StyleCompteur(g, info, defilement, fige, l, h); break;
            case "Laterale": StyleLaterale(g, info, defilement, fige, l, h); break;
            case "Geant": StyleGeant(g, info, defilement, fige, l, h); break;
            default: StyleTitre(g, info, defilement, fige, l, h); break;
        }
        return bmp;
    }

    /// <summary>
    /// Titre sur deux lignes, artiste dessous, barre fine tout en bas.
    /// Le titre ne defile pas : il s'enroule, ce qui laisse lire la plupart des
    /// titres d'un coup d'oeil sans jamais rien ecrire de plus.
    /// </summary>
    private void StyleTitre(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        g.DrawString(m.Titre, _enroule, _blanc, new RectangleF(0, -2, l, 34), Enveloppe);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 32, l, 13), Gauche);
        Barre(g, 0, h - 3, l, 3, m.Avancement);
    }

    /// <summary>
    /// Titre, artiste, puis l'histogramme du morceau a la place de la barre.
    ///
    /// Il n'y a pas de curseur : la frontiere entre la ligne de base pleine et
    /// la ligne pointillee marque la position, et les barres ne existent que la
    /// ou le morceau a deja ete entendu. L'avancement et la forme de l'onde sont
    /// donc lus d'un seul coup d'oeil.
    /// </summary>
    private void StyleOnde(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, -1, l, 17, centre: false);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 15, l, 13), Gauche);

        var basse = h - 1;
        var hauteurMax = basse - 29;

        if (m.Onde is { } onde && hauteurMax > 1)
        {
            var pas = l / onde.NombreDeCases;
            var epaisseur = Math.Max(1, pas - 1);
            for (var i = 0; i < onde.NombreDeCases; i++)
            {
                if (onde.Hauteur(i) is not { } niveau) continue;
                var hb = (float)Math.Max(1, niveau * hauteurMax);
                g.FillRectangle(_blanc, i * pas, basse - hb, epaisseur, hb);
            }
        }

        // Ligne de base : pleine sur la partie ecoutee, pointillee sur le reste.
        var position = (float)(l * Math.Clamp(m.Avancement ?? 0, 0, 1));
        if (position >= 1) g.DrawLine(_trait, 0, basse, position, basse);
        for (var x = position; x < l; x += 3) g.FillRectangle(_blanc, x, basse, 1, 1);
    }

    /// <summary>Tout centre, barre epaisse en bas. Le titre defile s'il deborde.</summary>
    private void StyleCentre(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, 2, l, 20, centre: true);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 24, l, 14), Centre);
        Barre(g, 0, h - 5, l, 4, m.Avancement);
    }

    /// <summary>Titre, artiste, puis temps ecoule et duree de part et d'autre de la barre.</summary>
    private void StyleCompteur(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, -1, l, 17, centre: false);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 15, l, 13), Gauche);
        Barre(g, 0, 31, l, 3, m.Avancement);
        g.DrawString(Horloge(m.Ecoule), _petit, _blanc, new RectangleF(0, 35, l / 2, 13), Gauche);
        g.DrawString(Horloge(m.Duree), _petit, _blanc, new RectangleF(l / 2, 35, l / 2, 13), Droite);
    }

    /// <summary>
    /// Avancement en barre verticale a gauche, qui se remplit du bas vers le haut.
    /// Le texte recupere toute la hauteur.
    /// </summary>
    private void StyleLaterale(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        const float largeurBarre = 5f;
        g.DrawRectangle(_trait, 0, 0, largeurBarre, h - 1);
        if (m.Avancement is { } a)
        {
            var remplie = (float)(Math.Clamp(a, 0, 1) * (h - 3));
            if (remplie >= 1) g.FillRectangle(_blanc, 1, h - 2 - remplie, largeurBarre - 1, remplie);
        }

        var x = largeurBarre + 5;
        var reste = l - x;
        g.DrawString(m.Titre, _enroule, _blanc, new RectangleF(x, -2, reste, 34), Enveloppe);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(x, 32, reste, 13), Gauche);
    }

    /// <summary>Le titre seul, en grand, et rien d'autre qu'une barre. Pas d'artiste.</summary>
    private void StyleGeant(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, 4, l, 32, centre: true, grand: true);
        Barre(g, 0, h - 4, l, 4, m.Avancement);
    }

    /// <summary>Une ligne de titre qui defile si elle deborde, se fige tronquee sinon.</summary>
    private void TitreDefilant(Graphics g, string titre, float defilement, bool fige,
        float y, float l, float hauteur, bool centre, bool grand = false)
    {
        var police = grand ? _valeur : _moyen;
        var largeur = g.MeasureString(titre, police).Width;

        if (largeur <= l)
        {
            g.DrawString(titre, police, _blanc, new RectangleF(0, y, l, hauteur),
                centre ? Centre : Gauche);
            return;
        }

        if (fige)
        {
            g.DrawString(Tronquer(g, titre, l, police), police, _blanc,
                new RectangleF(0, y, l, hauteur), centre ? Centre : Gauche);
            return;
        }

        var cycle = largeur + EspaceDefilement;
        var x = -(defilement % cycle);
        g.DrawString(titre, police, _blanc, new RectangleF(x, y, cycle * 2, hauteur), Gauche);
        g.DrawString(titre, police, _blanc, new RectangleF(x + cycle, y, cycle * 2, hauteur), Gauche);
    }

    /// <summary>
    /// Barre d'avancement horizontale : un rail fin sur toute la largeur, un bloc
    /// plein pour la partie ecoulee. Sans duree connue, seul le rail est dessine.
    /// </summary>
    private void Barre(Graphics g, float x, float y, float largeur, float epaisseur, double? avancement)
    {
        g.DrawLine(_trait, x, y + epaisseur - 1, x + largeur, y + epaisseur - 1);
        if (avancement is null) return;

        var remplie = (float)(largeur * Math.Clamp(avancement.Value, 0, 1));
        if (remplie >= 1) g.FillRectangle(_blanc, x, y, remplie, epaisseur);
    }

    /// <summary>Coupe un texte trop long et le termine par des points de suspension.</summary>
    private string Tronquer(Graphics g, string texte, float largeurMax, Font police)
    {
        if (g.MeasureString(texte, police).Width <= largeurMax) return texte;
        for (var n = texte.Length - 1; n > 0; n--)
        {
            var essai = texte[..n].TrimEnd() + "…";
            if (g.MeasureString(essai, police).Width <= largeurMax) return essai;
        }
        return "…";
    }

    /// <summary>Largeur qu'occuperait ce titre, en pixels. Sert a calibrer le defilement.</summary>
    public float LargeurTitre(string titre) => _mesure.MeasureString(titre, _moyen).Width;

    /// <summary>Blanc insere entre les deux copies d'un titre qui defile.</summary>
    public const float EspaceDefilement = 28f;
}
