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
    private DateTime _prochaineTentative = DateTime.MinValue;

    public NiveauAudio() => Acquerir();

    private void Acquerir()
    {
        try
        {
            _peripherique?.Dispose();
            _enumerateur ??= new MMDeviceEnumerator();
            _peripherique = _enumerateur.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        }
        catch
        {
            _peripherique = null;
            // Pas de peripherique de sortie, ou changement en cours : on reessaiera.
            _prochaineTentative = DateTime.UtcNow.AddSeconds(5);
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

        try
        {
            return _peripherique.AudioMeterInformation.MasterPeakValue;
        }
        catch
        {
            // Le peripherique par defaut a change (casque branche, sortie
            // basculee sur le GameDAC...) : on en reprend un au prochain tour.
            _peripherique = null;
            _prochaineTentative = DateTime.UtcNow.AddSeconds(2);
            return null;
        }
    }

    public void Dispose()
    {
        _peripherique?.Dispose();
        _enumerateur?.Dispose();
    }
}

/// <summary>
/// Histogramme du morceau en cours.
///
/// L'onde d'un morceau ne peut pas etre connue a l'avance : on l'ecrit donc au
/// fur et a mesure de l'ecoute. Chaque case correspond a une tranche du morceau,
/// et ne retient que le niveau le plus fort entendu pendant cette tranche.
/// L'histogramme se decouvre ainsi tout seul, au rythme de la lecture.
/// </summary>
public sealed class Histogramme
{
    private readonly float[] _cases;
    private readonly bool[] _remplies;

    public Histogramme(int nombreDeCases)
    {
        _cases = new float[nombreDeCases];
        _remplies = new bool[nombreDeCases];
    }

    public int NombreDeCases => _cases.Length;

    /// <summary>Case en cours d'ecriture, ou -1 si rien n'a encore ete entendu.</summary>
    public int IndexCourant { get; private set; } = -1;

    /// <summary>
    /// Niveau instantane de la case en cours. Il sert a faire vivre la barre de
    /// tete : une case couvre plusieurs secondes de musique, donc sans cela
    /// l'affichage resterait fige entre deux barres.
    /// </summary>
    public float NiveauCourant { get; private set; }

    /// <summary>Remet l'histogramme a zero : a appeler a chaque changement de morceau.</summary>
    public void Reinitialiser()
    {
        Array.Clear(_cases);
        Array.Clear(_remplies);
        IndexCourant = -1;
        NiveauCourant = 0;
    }

    /// <summary>Range un niveau dans la case correspondant a l'avancement donne.</summary>
    public void Enregistrer(double avancement, float niveau)
    {
        var i = (int)(Math.Clamp(avancement, 0, 0.9999) * _cases.Length);
        if (niveau > _cases[i]) _cases[i] = niveau;
        _remplies[i] = true;

        IndexCourant = i;
        // Descente amortie : une crete tombe moins vite qu'elle ne monte, sinon
        // la barre de tete clignote au lieu de suivre la musique.
        NiveauCourant = niveau > NiveauCourant ? niveau : NiveauCourant * 0.6f + niveau * 0.4f;
    }

    /// <summary>
    /// Hauteur a dessiner pour une case, de 0 a 1, ou null si rien n'a encore
    /// ete entendu a cet endroit du morceau.
    ///
    /// La racine carree redresse l'echelle : en lineaire, tout ce qui n'est pas
    /// un pic serait ecrase sur deux pixels.
    /// </summary>
    public double? Hauteur(int index)
    {
        if (index < 0 || index >= _cases.Length || !_remplies[index]) return null;

        // La case en cours affiche le niveau de l'instant, les precedentes le
        // maximum entendu : la tete vit, le passe reste stable.
        var brut = index == IndexCourant ? NiveauCourant : _cases[index];
        return Math.Sqrt(Math.Clamp(brut, 0, 1));
    }
}
