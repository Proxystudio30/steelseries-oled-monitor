using Windows.Media.Control;

namespace OledMonitor;

/// <summary>
/// Lit le titre en cours via l'API media de Windows. Elle donne ce que joue
/// n'importe quelle application (Spotify, navigateur, lecteur local), sans
/// integration specifique.
/// </summary>
public sealed class Musique
{
    private GlobalSystemMediaTransportControlsSessionManager? _gestionnaire;

    public string Titre { get; private set; } = "";
    public string Artiste { get; private set; } = "";
    public bool EnLecture { get; private set; }

    private TimeSpan _debut, _fin, _position;
    private DateTimeOffset _majLe;

    /// <summary>
    /// Avancement dans le morceau, de 0 a 1, ou null si la source ne le publie
    /// pas (flux en direct, lecteur qui ne renseigne pas sa timeline).
    ///
    /// La position n'est mise a jour par Windows que par a-coups : on extrapole
    /// donc a partir de l'horodatage du dernier rapport, sinon la barre avancerait
    /// par sauts au lieu de progresser regulierement.
    /// </summary>
    public double? Avancement
    {
        get
        {
            var duree = Duree?.TotalSeconds ?? 0;
            return duree <= 0 ? null : Math.Clamp(Ecoule!.Value.TotalSeconds / duree, 0, 1);
        }
    }

    /// <summary>Duree totale du morceau, ou null si la source ne la publie pas.</summary>
    public TimeSpan? Duree
    {
        get
        {
            var d = _fin - _debut;
            return d.TotalSeconds > 0 ? d : null;
        }
    }

    /// <summary>Temps ecoule, extrapole entre deux rapports de Windows.</summary>
    public TimeSpan? Ecoule
    {
        get
        {
            if (Duree is not { } duree) return null;
            var ecoule = _position - _debut;
            if (EnLecture) ecoule += DateTimeOffset.Now - _majLe;
            return TimeSpan.FromSeconds(Math.Clamp(ecoule.TotalSeconds, 0, duree.TotalSeconds));
        }
    }

    /// <summary>Tout ce que l'ecran a besoin de savoir, en une fois.</summary>
    public InfoMusique Info => new(Titre, Artiste, Avancement, Ecoule, Duree);

    public void Initialiser()
    {
        try
        {
            _gestionnaire = GlobalSystemMediaTransportControlsSessionManager
                .RequestAsync().GetAwaiter().GetResult();
        }
        catch
        {
            _gestionnaire = null;
        }
    }

    public void Rafraichir()
    {
        try
        {
            var session = _gestionnaire?.GetCurrentSession();
            if (session is null)
            {
                EnLecture = false;
                return;
            }

            var lecture = session.GetPlaybackInfo();
            EnLecture = lecture?.PlaybackStatus
                == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var props = session.TryGetMediaPropertiesAsync().GetAwaiter().GetResult();
            Titre = props?.Title ?? "";
            Artiste = props?.Artist ?? "";

            var ligne = session.GetTimelineProperties();
            if (ligne is not null)
            {
                _debut = ligne.StartTime;
                _fin = ligne.EndTime;
                _position = ligne.Position;
                _majLe = ligne.LastUpdatedTime;
            }
        }
        catch
        {
            EnLecture = false;
        }
    }
}
