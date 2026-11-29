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
            var duree = (_fin - _debut).TotalSeconds;
            if (duree <= 0) return null;

            var ecoule = (_position - _debut).TotalSeconds;
            if (EnLecture) ecoule += (DateTimeOffset.Now - _majLe).TotalSeconds;
            return Math.Clamp(ecoule / duree, 0, 1);
        }
    }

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
