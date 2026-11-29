using System.Text.Json;
using System.Text.Json.Serialization;

namespace OledMonitor;

/// <summary>Reglages lisibles et modifiables dans config.json, a cote de l'executable.</summary>
public sealed class Config
{
    /// <summary>Intervalle de rafraichissement de l'ecran, en millisecondes.</summary>
    public int IntervalleMs { get; set; } = 1000;

    /// <summary>Duree d'affichage de chaque page avant de passer a la suivante, en secondes. 0 = pas de rotation.</summary>
    public int RotationPageSecondes { get; set; } = 6;

    /// <summary>Pages affichees, dans l'ordre. Valeurs possibles : Temperatures, Ventilateurs, Charges.</summary>
    public List<string> Pages { get; set; } = new() { "Temperatures", "Ventilateurs", "Charges" };

    // --- Protection de l'ecran OLED ---

    /// <summary>Eteint l'ecran quand la machine est au repos.</summary>
    public bool EteindreAuRepos { get; set; } = true;

    /// <summary>
    /// Au-dessus de cette temperature CPU, la machine est consideree en charge.
    /// Volontairement haut : un Ryzen X3D fait des pics de 15 degres en une seconde
    /// sur un simple clic, et un seuil bas rallumerait l'ecran sans arret.
    /// </summary>
    public double SeuilCpuC { get; set; } = 80;

    /// <summary>Au-dessus de cette temperature GPU, la machine est consideree en charge.</summary>
    public double SeuilGpuC { get; set; } = 55;

    /// <summary>Au-dessus de cette charge CPU ou GPU (en %), la machine est consideree en charge.</summary>
    public double SeuilChargePct { get; set; } = 35;

    /// <summary>Delai avant extinction une fois la charge retombee, en secondes.</summary>
    public int DelaiExtinctionSecondes { get; set; } = 30;

    /// <summary>Decale le dessin de quelques pixels pour repartir l'usure des pixels.</summary>
    public bool DecalagePixels { get; set; } = true;

    /// <summary>Periode du decalage, en secondes.</summary>
    public int PeriodeDecalageSecondes { get; set; } = 90;

    /// <summary>Amplitude du decalage, en pixels.</summary>
    public int AmplitudeDecalage { get; set; } = 2;

    // --- Musique sur le GameDAC ---

    /// <summary>
    /// Affiche le titre en cours de lecture sur l'ecran du GameDAC (128x52),
    /// par salves : uniquement au changement de morceau, puis l'ecran est rendu
    /// a l'appareil pour que son menu de reglages reste accessible.
    /// </summary>
    public bool MusiqueSurGameDac { get; set; } = true;

    /// <summary>
    /// Mise en forme de l'ecran du GameDAC. Valeurs possibles :
    /// Spectre, Onde, Titre, Centre, Compteur, Laterale, Geant.
    /// Lancer OledMonitor.exe --apercu pour toutes les voir en image.
    /// </summary>
    public string StyleMusique { get; set; } = "Spectre";

    /// <summary>
    /// Garde-fou sur la phase de defilement, en secondes. La duree reelle est
    /// calculee pour que le titre passe une fois en entier ; cette valeur ne sert
    /// qu'a borner un titre aberrant. Ne la baisser que pour ecourter volontairement.
    /// </summary>
    public double DureeDefilementMaxSecondes { get; set; } = 60;

    /// <summary>
    /// Fait defiler le titre en boucle tant que la musique joue, au lieu de le
    /// figer apres un passage.
    ///
    /// A n'activer qu'en connaissance de cause : tant que ca defile, le programme
    /// ecrit en continu sur l'ecran du GameDAC, donc son menu de reglages reste
    /// inaccessible. C'est le compromis inverse de celui par defaut.
    /// </summary>
    public bool DefilementContinu { get; set; } = false;

    /// <summary>
    /// Periode de rafraichissement du titre une fois le defilement termine, en
    /// secondes. C'est elle qui fait vivre l'histogramme et avancer la barre de
    /// progression, et qui redonne la main a la musique apres un passage dans le
    /// menu du GameDAC.
    ///
    /// A 1 seconde, l'affichage est anime mais le programme ecrit sur l'ecran en
    /// permanence : le menu de reglages du GameDAC devient difficile a utiliser.
    /// Monter a 5 pour retrouver un menu confortable, au prix d'un histogramme
    /// qui ne bouge plus qu'une fois toutes les cinq secondes.
    /// </summary>
    public double RetourMusiqueSecondes { get; set; } = 1;

    /// <summary>
    /// Duree pendant laquelle le programme cesse d'ecrire sur l'ecran du GameDAC
    /// apres une variation de volume, en secondes.
    ///
    /// La molette du GameDAC pilote le volume de Windows : quand elle bouge,
    /// c'est que l'utilisateur a la main sur son appareil. On lui rend l'ecran
    /// le temps qu'il consulte ses reglages. Mettre 0 pour desactiver.
    /// </summary>
    public double PauseApresVolumeSecondes { get; set; } = 8;

    /// <summary>Duree de la liberation demandee par le menu de l'icone, en secondes.</summary>
    public double LiberationManuelleSecondes { get; set; } = 30;

    // --- Reglages de l'analyseur de spectre ---

    /// <summary>
    /// Taille de la fenetre d'analyse, en echantillons. Doit etre une puissance
    /// de deux entre 256 et 8192.
    ///
    /// C'est le compromis central de l'analyse : a 48 kHz, 1024 echantillons
    /// couvrent environ 21 ms et separent les frequences par pas de 47 Hz.
    /// Doubler la fenetre affine les graves mais rend l'affichage plus mou ;
    /// la diviser rend le spectre nerveux mais brouillon dans le bas.
    ///
    /// La frequence d'echantillonnage elle-meme, en general 48 kHz, est imposee
    /// par Windows et ne se regle pas ici.
    /// </summary>
    public int FenetreAnalyse { get; set; } = 1024;

    /// <summary>Frequence de la premiere colonne, en hertz.</summary>
    public double FrequenceMinHz { get; set; } = 50;

    /// <summary>Frequence de la derniere colonne, en hertz.</summary>
    public double FrequenceMaxHz { get; set; } = 16000;

    /// <summary>
    /// Vitesse de retombee des colonnes, de 0 a 1. Plus la valeur est haute, plus
    /// la descente est lente. 0 fait clignoter, 0.9 laisse une trainee.
    /// </summary>
    public double DescenteSpectre { get; set; } = 0.72;

    /// <summary>
    /// Plage dynamique affichee, en decibels sous le niveau le plus fort du
    /// moment. Elargir fait apparaitre les details discrets, reduire renforce
    /// le contraste entre les colonnes fortes et les faibles.
    /// </summary>
    public double PlageDynamiqueDb { get; set; } = 55;

    /// <summary>
    /// Cadence de redessin de l'ecran du GameDAC, en millisecondes. Elle est
    /// independante de la lecture des capteurs : c'est elle qui donne sa fluidite
    /// au spectre et au defilement du titre.
    ///
    /// 100 ms font 10 images par seconde. Descendre plus bas n apporte
    /// rien : le minuteur de Windows ne distingue pas les intervalles inferieurs
    /// a une quinzaine de millisecondes, et chaque image est un envoi reseau
    /// synchrone de plus.
    /// </summary>
    public int IntervalleMusiqueMs { get; set; } = 100;

    /// <summary>Vitesse de defilement d'un titre trop long, en pixels par seconde.</summary>
    public double VitesseDefilementPxParSeconde { get; set; } = 26;

    // --- Noms des capteurs, remplis automatiquement au premier lancement ---

    /// <summary>Nom du capteur de temperature CPU, tel que liste dans capteurs.txt.</summary>
    public string CapteurTempCpu { get; set; } = "Core (Tctl/Tdie)";

    /// <summary>
    /// Noms des ventilateurs a afficher, dans l'ordre, avec leur etiquette courte.
    /// Les noms sont ceux du controleur Nuvoton de la carte mere, tels qu'ils
    /// apparaissent dans capteurs.txt.
    /// </summary>
    public Dictionary<string, string> Ventilateurs { get; set; } = new()
    {
        ["System Fan #1"] = "AIO",
        ["System Fan #2"] = "OUT",
        ["System Fan #3"] = "IN",
    };

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Config Charger(string chemin)
    {
        if (!File.Exists(chemin))
        {
            var neuf = new Config();
            neuf.Sauver(chemin);
            return neuf;
        }
        // Volontairement SANS filet : un fichier illisible doit remonter a
        // l'appelant, seul capable de decider s'il garde les reglages en cours
        // ou s'il part sur les defauts. Les avaler ici reviendrait a tout
        // remettre par defaut en silence, en annoncant un rechargement reussi.
        var lu = JsonSerializer.Deserialize<Config>(File.ReadAllText(chemin), Options)
                 ?? throw new InvalidDataException($"{chemin} ne contient aucun reglage.");

        // On reecrit le fichier pour qu'il contienne toujours tous les reglages,
        // y compris ceux ajoutes par une version plus recente du programme.
        lu.Sauver(chemin);
        return lu;
    }

    public void Sauver(string chemin) => File.WriteAllText(chemin, JsonSerializer.Serialize(this, Options));
}
