using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OledMonitor;

// L'API GameSense emploie des cles a tirets, qui ne sont pas des noms de membre
// valides en C#. On les declare donc explicitement plutot que de bricoler le JSON
// apres coup.
internal sealed record Trame(
    [property: JsonPropertyName("has-text")] bool HasText,
    [property: JsonPropertyName("image-data")] int[] ImageData);

internal sealed record Handler(
    [property: JsonPropertyName("device-type")] string DeviceType,
    [property: JsonPropertyName("zone")] string Zone,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("datas")] Trame[] Datas);

internal sealed record Liaison(
    [property: JsonPropertyName("game")] string Game,
    [property: JsonPropertyName("event")] string Event,
    [property: JsonPropertyName("min_value")] int MinValue,
    [property: JsonPropertyName("max_value")] int MaxValue,
    [property: JsonPropertyName("icon_id")] int IconId,
    [property: JsonPropertyName("value_optional")] bool ValueOptional,
    [property: JsonPropertyName("handlers")] Handler[] Handlers);

/// <summary>
/// Client de l'API locale GameSense de SteelSeries.
/// L'adresse n'est jamais codee en dur : elle est lue dans coreProps.json, que
/// SteelSeries Engine reecrit a chaque demarrage avec un port different.
/// </summary>
public sealed class GameSense : IDisposable
{
    public const string Jeu = "HW_MONITOR";
    public const string EvtClavier = "TEMPS";
    public const string EvtGameDac = "MUSIQUE";

    /// <summary>
    /// Fichier ou SteelSeries Engine publie l'adresse de son serveur local.
    /// Le dossier est demande a Windows plutot qu'ecrit en dur : ProgramData
    /// n'est pas toujours sur C:.
    /// </summary>
    private static readonly string CheminCoreProps = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SteelSeries", "SteelSeries Engine 3", "coreProps.json");

    // Le delai est fixe par appel, pas globalement : les deux familles de
    // requetes n'ont rien a voir.
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// Envoi d'une image. Le serveur est sur la machine et ne fait que
    /// retransmettre : au-dela, c'est qu'il ne repondra pas, et l'appel bloque
    /// le fil d'execution de l'interface.
    /// </summary>
    private static readonly TimeSpan DelaiImage = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Inscription et liaison d'evenements. SteelSeries ecrit dans sa base de
    /// donnees : c'est lent, surtout juste apres l'ouverture de session. Ces
    /// appels sont rares, ils peuvent attendre.
    /// </summary>
    private static readonly TimeSpan DelaiInscription = TimeSpan.FromSeconds(10);
    private string _base = "";
    private DateTime _pasAvant = DateTime.MinValue;

    public string Adresse => _base;

    /// <summary>
    /// Delai d'attente apres un echec. Sans lui, Engine arrete ou fige ferait
    /// bloquer chaque tour de boucle sur le delai d'expiration complet, et
    /// l'application paraitrait plantee.
    /// </summary>
    public TimeSpan PauseApresEchec { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Relit l'adresse du serveur local. A rappeler si les envois commencent a echouer.</summary>
    public bool LireAdresse()
    {
        try
        {
            if (!File.Exists(CheminCoreProps)) return false;
            var noeud = JsonNode.Parse(File.ReadAllText(CheminCoreProps));
            var adresse = noeud?["address"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(adresse)) return false;
            _base = $"http://{adresse}";
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Detail du dernier echec : route, code HTTP et reponse du serveur. Sans
    /// cela, un refus de l'API est indiscernable d'un Engine absent, et on
    /// cherche la panne du mauvais cote.
    /// </summary>
    public string DernierDetail { get; private set; } = "";

    private bool Poster(string route, string json, TimeSpan delai)
    {
        if (DateTime.UtcNow < _pasAvant)
        {
            DernierDetail = $"{route} : en attente apres un echec precedent";
            return false;
        }
        if (_base.Length == 0 && !LireAdresse())
        {
            DernierDetail = $"{route} : adresse introuvable dans coreProps.json";
            return false;
        }

        try
        {
            using var contenu = new StringContent(json, Encoding.UTF8, "application/json");
            using var annulation = new CancellationTokenSource(delai);
            using var reponse = _http
                .PostAsync($"{_base}/{route}", contenu, annulation.Token)
                .GetAwaiter().GetResult();
            if (reponse.IsSuccessStatusCode)
            {
                DernierDetail = "";
                return true;
            }

            var corps = reponse.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (corps.Length > 300) corps = corps[..300];
            DernierDetail = $"{route} : HTTP {(int)reponse.StatusCode} {corps}";
        }
        catch (Exception ex)
        {
            DernierDetail = $"{route} : {ex.GetBaseException().Message}";
        }

        _pasAvant = DateTime.UtcNow + PauseApresEchec;
        return false;
    }

    /// <summary>
    /// Enregistre l'application et lie l'ecran du clavier.
    ///
    /// L'ecran du GameDAC n'est volontairement PAS lie ici : il sert aussi de
    /// menu de reglages a l'appareil, et tant qu'une liaison existe, SteelSeries
    /// y laisse notre derniere image et l'utilisateur perd son menu. On ne le lie
    /// donc que le temps d'une salve, au changement de morceau.
    /// </summary>
    public bool Enregistrer()
    {
        if (!LireAdresse()) return false;

        var meta = JsonSerializer.Serialize(new
        {
            game = Jeu,
            game_display_name = "OledMonitor",
            developer = "OledMonitor",
            deinitialize_timer_length_ms = 15000,
        });
        if (!Poster("game_metadata", meta, DelaiInscription)) return false;

        return LierEcran(EvtClavier, 128, 40);
    }

    /// <summary>Prend la main sur l'ecran du GameDAC, pour la duree d'une salve.</summary>
    public bool OuvrirGameDac() => LierEcran(EvtGameDac, 128, 52);

    /// <summary>
    /// Rend l'ecran du GameDAC a l'appareil. Couper les envois ne suffit pas :
    /// tant que la liaison existe, la derniere image reste affichee.
    /// </summary>
    public void FermerGameDac() =>
        Poster("remove_game_event", $"{{\"game\":\"{Jeu}\",\"event\":\"{EvtGameDac}\"}}", DelaiInscription);

    /// <summary>
    /// Lie un evenement a un handler d'ecran en mode image. L'image par defaut est
    /// noire ; chaque evenement envoie ensuite ses 640 (ou 832) octets dans la trame.
    /// </summary>
    private bool LierEcran(string evenement, int largeur, int hauteur)
    {
        var noir = new int[largeur * hauteur / 8];
        var liaison = new Liaison(
            Jeu, evenement, 0, 100, 0, true,
            new[]
            {
                new Handler(
                    $"screened-{largeur}x{hauteur}", "one", "screen",
                    new[] { new Trame(false, noir) }),
            });
        return Poster("bind_game_event", JsonSerializer.Serialize(liaison), DelaiInscription);
    }

    /// <summary>Envoie une image deja empaquetee en 1 bit par pixel.</summary>
    public bool EnvoyerImage(string evenement, byte[] bits, int largeur, int hauteur)
    {
        var sb = new StringBuilder(bits.Length * 4 + 160);
        sb.Append("{\"game\":\"").Append(Jeu).Append("\",\"event\":\"").Append(evenement)
          .Append("\",\"data\":{\"value\":1,\"frame\":{\"image-data-")
          .Append(largeur).Append('x').Append(hauteur).Append("\":[");
        for (var i = 0; i < bits.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(bits[i]);
        }
        sb.Append("]}}}");
        return Poster("game_event", sb.ToString(), DelaiImage);
    }

    public void Battement() => Poster("game_heartbeat", $"{{\"game\":\"{Jeu}\"}}", DelaiImage);

    /// <summary>Retire l'application : SteelSeries reprend la main sur les ecrans.</summary>
    public void Retirer() => Poster("remove_game", $"{{\"game\":\"{Jeu}\"}}", DelaiInscription);

    public void Dispose() => _http.Dispose();
}
