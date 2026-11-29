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
    Histogramme? Onde = null,
    double[]? Niveaux = null);

/// <summary>
/// Les mises en forme de l'ecran du GameDAC (128x52).
///
/// Aucune n'affiche d'en-tete "Lecture" : sur 48 pixels utiles, une bande qui
/// repete ce que l'utilisateur sait deja coute un tiers de la hauteur.
/// </summary>
public sealed partial class Rendu
{
    public static readonly string[] StylesMusique =
        { "Spectre", "Onde", "Titre", "Centre", "Compteur", "Laterale", "Geant" };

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
            case "Spectre": StyleSpectre(g, info, defilement, fige, l, h); break;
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
    /// <summary>Pas des colonnes : un pixel de barre, un pixel de vide.</summary>
    private const int PasGrille = 2;

    /// <summary>
    /// Analyseur de spectre temps reel. Toute la largeur represente le son de
    /// l'instant : les graves a gauche, les aigus a droite, reparti par octaves.
    /// Rien n'est memorise, chaque image est recalculee.
    ///
    /// L'avancement dans le morceau garde une ligne d'un pixel tout en bas, pour
    /// ne pas perdre l'information en liberant la barre.
    /// </summary>
    private void StyleSpectre(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, -1, l, 16, centre: false);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 14, l, 12), Gauche);

        var basse = (int)h - 3;
        var sommet = 26;
        var hauteurMax = basse - sommet + 1;
        var niveaux = m.Niveaux;

        if (niveaux is { Length: > 0 })
        {
            for (var i = 0; i < niveaux.Length; i++)
            {
                var x = i * PasGrille;
                if (x >= l) break;
                var hauteur = (int)Math.Round(niveaux[i] * hauteurMax);
                if (hauteur < 1) continue; // une colonne muette ne laisse rien
                g.FillRectangle(_blanc, x, basse - hauteur + 1, 1, hauteur);
            }
        }

        // Avancement, sur la derniere ligne seulement.
        var bas = (int)h - 1;
        var position = (int)(l * Math.Clamp(m.Avancement ?? 0, 0, 1));
        if (position >= 1) g.FillRectangle(_blanc, 0, bas, position, 1);
        for (var x = position; x < l; x += 4) g.FillRectangle(_blanc, x, bas, 1, 1);
    }

    private void StyleOnde(Graphics g, InfoMusique m, float defilement, bool fige, float l, float h)
    {
        TitreDefilant(g, m.Titre, defilement, fige, -1, l, 16, centre: false);
        g.DrawString(m.Artiste, _petit, _blanc, new RectangleF(0, 14, l, 12), Gauche);

        var basse = (int)h - 1;  // ligne du bas de l'histogramme
        var sommet = 27;         // premiere ligne qu'il peut occuper
        var hauteurMax = basse - sommet + 1;

        var onde = m.Onde;
        var cases = onde?.NombreDeCases ?? (int)(l / PasGrille);
        var jusqua = (int)(Math.Clamp(m.Avancement ?? 0, 0, 1) * cases);

        for (var i = 0; i < cases; i++)
        {
            var x = i * PasGrille;
            if (x >= l) break;

            var niveau = onde?.Hauteur(i);
            if (niveau is null)
            {
                // Pas encore entendu : une colonne sur deux, reduite au pixel du
                // bas, pour montrer ce qui reste du morceau sans le confondre
                // avec un passage silencieux.
                if (i > jusqua && i % 2 == 0) g.FillRectangle(_blanc, x, basse, 1, 1);
                continue;
            }

            // Colonne pleine : sur un ecran de cette taille, c'est ce qui se voit
            // le mieux. Toujours au moins un pixel, pour garder la ligne de base.
            var hauteur = Math.Max(1, (int)Math.Round(niveau.Value * hauteurMax));
            g.FillRectangle(_blanc, x, basse - hauteur + 1, 1, hauteur);
        }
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
