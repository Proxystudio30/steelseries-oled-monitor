using NAudio.CoreAudioApi;

namespace OledMonitor;

/// <summary>
/// Niveau sonore instantane de la sortie audio de Windows, via le compteur de
/// crete que le peripherique de rendu expose deja. On ne capture aucun son : on
/// ne lit qu'une valeur de 0 a 1, donc rien n'est enregistre ni transmis.
/// </summary>
public sealed class NiveauAudio : IDisposable
{
    private MMDeviceEnumerator? _enumerateur;
    private MMDevice? _peripherique;
    private string? _idPeripherique;
    private DateTime _prochaineTentative = DateTime.MinValue;

    // Si Windows change de sortie par defaut sans que l'ancienne disparaisse
    // (choix manuel, sortie du casque qui revient), lire l'ancienne ne leve
    // aucune erreur : elle renvoie simplement 0. On reverifie donc la sortie
    // par defaut a intervalle regulier.
    private DateTime _prochaineVerification = DateTime.MinValue;
    private static readonly TimeSpan IntervalleVerification = TimeSpan.FromSeconds(2);

    public NiveauAudio() => Acquerir();

    private void Acquerir()
    {
        Liberer();
        try
        {
            _enumerateur ??= new MMDeviceEnumerator();
            _peripherique = _enumerateur.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _idPeripherique = _peripherique.ID;
        }
        catch
        {
            Liberer();
            // Pas de peripherique de sortie, ou changement en cours : on reessaiera.
            _prochaineTentative = DateTime.UtcNow.AddSeconds(5);
        }
    }

    private void Liberer()
    {
        try { _peripherique?.Dispose(); } catch { }
        _peripherique = null;
        _idPeripherique = null;
    }

    /// <summary>Identifiant de la sortie par defaut actuelle, ou null s'il n'y en a pas.</summary>
    private string? IdSortieParDefaut()
    {
        try
        {
            _enumerateur ??= new MMDeviceEnumerator();
            using var sortie = _enumerateur.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return sortie.ID;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Crete courante, de 0 a 1, ou null si la sortie n'est pas lisible.
    /// La valeur est brute : c'est a l'affichage de la mettre a l'echelle.
    /// </summary>
    public float? Crete()
    {
        if (_peripherique is null)
        {
            if (DateTime.UtcNow < _prochaineTentative) return null;
            Acquerir();
            if (_peripherique is null) return null;
        }
        else if (DateTime.UtcNow >= _prochaineVerification)
        {
            _prochaineVerification = DateTime.UtcNow + IntervalleVerification;
            if (IdSortieParDefaut() is { } id && id != _idPeripherique)
            {
                Acquerir();
                if (_peripherique is null) return null;
            }
        }

        try
        {
            return _peripherique.AudioMeterInformation.MasterPeakValue;
        }
        catch
        {
            // Le peripherique a disparu (casque debranche...) : on en reprend
            // un au prochain essai.
            Liberer();
            _prochaineTentative = DateTime.UtcNow.AddSeconds(2);
            return null;
        }
    }

    public void Dispose()
    {
        Liberer();
        _enumerateur?.Dispose();
    }
}


/// <summary>
/// Histogramme du morceau en cours.
///
/// L'onde d'un titre ne peut pas etre connue a l'avance : on l'ecrit au fil de
/// l'ecoute, en rangeant le niveau de sortie dans la case correspondant a la
/// position de lecture. L'histogramme se decouvre donc tout seul.
///
/// Deux choix comptent pour que le resultat ressemble a une onde et non a un mur :
///
/// 1. Chaque case retient la MOYENNE des niveaux entendus, pas leur maximum. Une
///    case couvre plusieurs secondes ; sur une telle duree, le niveau de crete
///    est presque toujours proche du maximum du morceau, et toutes les barres
///    sortiraient a la meme hauteur. La moyenne suit l'intensite du passage.
///
/// 2. L'echelle est RELATIVE au morceau. Une reference suit le niveau le plus
///    fort rencontre et redescend lentement, de sorte qu'un titre discret
///    remplisse l'ecran comme un titre compresse, et qu'un passage calme reste
///    visiblement plus bas qu'un refrain.
/// </summary>
public sealed class Histogramme
{
    private readonly double[] _somme;
    private readonly int[] _nombre;

    /// <summary>En dessous, on considere que c'est du silence et non un morceau discret.</summary>
    private const double PlancherReference = 0.015;

    /// <summary>
    /// Decroissance de la reference a chaque echantillon. Assez lente pour ne pas
    /// suivre les transitoires, assez vive pour s'adapter en une dizaine de
    /// secondes si le morceau change d'intensite.
    /// </summary>
    private const double DecroissanceReference = 0.9985;

    /// <summary>
    /// Derive du plancher a chaque echantillon : il remonte tout seul, pour ne
    /// pas rester bloque sur un silence entendu au debut du morceau.
    /// </summary>
    private const double DeriveDuPlancher = 1.0004;

    private double _reference = PlancherReference;
    private double _plancher = 1;

    public Histogramme(int nombreDeCases)
    {
        _somme = new double[nombreDeCases];
        _nombre = new int[nombreDeCases];
    }

    public int NombreDeCases => _somme.Length;

    /// <summary>Case en cours d'ecriture, ou -1 si rien n'a encore ete entendu.</summary>
    public int IndexCourant { get; private set; } = -1;

    /// <summary>
    /// Niveau instantane de la case en cours. Il fait vivre la barre de tete :
    /// une case couvre plusieurs secondes, donc sans cela l'affichage resterait
    /// fige entre deux barres.
    /// </summary>
    public double NiveauCourant { get; private set; }

    public void Reinitialiser()
    {
        Array.Clear(_somme);
        Array.Clear(_nombre);
        IndexCourant = -1;
        NiveauCourant = 0;
        _reference = PlancherReference;
        _plancher = 1;
    }

    /// <summary>Range un niveau dans la case correspondant a l'avancement donne.</summary>
    public void Enregistrer(double avancement, double niveau)
    {
        var i = (int)(Math.Clamp(avancement, 0, 0.9999) * _somme.Length);
        _somme[i] += niveau;
        _nombre[i]++;
        IndexCourant = i;

        // Descente amortie : une crete retombe moins vite qu'elle ne monte,
        // sinon la barre de tete clignoterait au lieu de suivre la musique.
        NiveauCourant = niveau > NiveauCourant ? niveau : NiveauCourant * 0.6 + niveau * 0.4;

        // Sensibilite adaptative, aux DEUX bouts. Caler l'echelle sur le seul
        // niveau le plus fort ne suffit pas : la difference d'intensite entre un
        // couplet et un refrain est faible en valeur absolue, et toutes les
        // barres sortiraient tassees en haut. En suivant aussi le niveau le plus
        // bas, on etale la plage reellement utilisee par le morceau sur toute la
        // hauteur de l'ecran.
        var moyenne = _somme[i] / _nombre[i];

        _reference = Math.Max(_reference * DecroissanceReference, PlancherReference);
        if (moyenne > _reference) _reference = moyenne;
        if (NiveauCourant > _reference) _reference = NiveauCourant;

        _plancher *= DeriveDuPlancher;
        if (moyenne < _plancher) _plancher = moyenne;
        // On garde une plage utile : sans cela, un morceau tres regulier ferait
        // se rejoindre les deux bornes et l'affichage deviendrait erratique.
        _plancher = Math.Min(_plancher, _reference * 0.75);
    }

    /// <summary>
    /// Hauteur a dessiner pour une case, de 0 a 1, ou null si rien n'a encore ete
    /// entendu a cet endroit du morceau.
    ///
    /// La valeur est ramenee dans la plage reellement utilisee par le morceau,
    /// puis legerement redressee : une racine complete tasserait tout en haut.
    /// </summary>
    public double? Hauteur(int index)
    {
        if (index < 0 || index >= _somme.Length || _nombre[index] == 0) return null;

        var brut = index == IndexCourant ? NiveauCourant : _somme[index] / _nombre[index];
        var plage = Math.Max(1e-6, _reference - _plancher);
        var part = Math.Clamp((brut - _plancher) / plage, 0, 1);
        return Math.Pow(part, 0.7);
    }
}
