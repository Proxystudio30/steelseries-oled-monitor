namespace OledMonitor;

/// <summary>
/// Decalage anti-marquage.
///
/// Un OLED s'use la ou il est allume. Un chiffre affiche toujours aux memes
/// pixels finit par y laisser une trace permanente. On fait donc glisser tout
/// le dessin de quelques pixels, periodiquement.
///
/// Deux details comptent :
/// - le decalage va dans les deux sens (-amplitude a +amplitude), sinon le
///   contenu deriverait toujours du meme cote et le benefice serait nul ;
/// - les positions sont parcourues dans un ordre melange mais fixe, de sorte
///   que chaque position du damier est visitee exactement une fois par cycle.
///   Une progression reguliere laisserait des colonnes plus usees que d'autres.
/// </summary>
public sealed class DecalageOled
{
    private readonly Decalage[] _positions;
    private readonly int _periodeSecondes;

    public DecalageOled(int amplitude, int periodeSecondes)
    {
        _periodeSecondes = Math.Max(5, periodeSecondes);

        if (amplitude <= 0)
        {
            _positions = new[] { Decalage.Zero };
            return;
        }

        var liste = new List<Decalage>();
        for (var x = -amplitude; x <= amplitude; x++)
        for (var y = -amplitude; y <= amplitude; y++)
            liste.Add(new Decalage(x, y));

        // Graine fixe : l'ordre est toujours le meme, donc reproductible,
        // mais il ne dessine aucun motif regulier sur l'ecran.
        var melangeur = new Random(20261129);
        for (var i = liste.Count - 1; i > 0; i--)
        {
            var j = melangeur.Next(i + 1);
            (liste[i], liste[j]) = (liste[j], liste[i]);
        }

        _positions = liste.ToArray();
    }

    /// <summary>Nombre de positions distinctes du cycle.</summary>
    public int NombrePositions => _positions.Length;

    /// <summary>Duree d'un cycle complet.</summary>
    public TimeSpan DureeCycle => TimeSpan.FromSeconds((double)_periodeSecondes * _positions.Length);

    /// <summary>
    /// Position courante. Elle depend de l'heure et non d'un compteur interne :
    /// un redemarrage de l'application ne remet donc pas l'usure au meme endroit.
    /// </summary>
    public Decalage Courant()
    {
        if (_positions.Length == 1) return Decalage.Zero;
        var pas = (long)(DateTime.Now.TimeOfDay.TotalSeconds / _periodeSecondes);
        return _positions[(int)(pas % _positions.Length)];
    }
}
