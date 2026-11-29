using System.Diagnostics;
using System.Drawing;

namespace OledMonitor;

internal static class Program
{
    private static readonly string Dossier = AppContext.BaseDirectory;

    internal static string FichierConfig => Path.Combine(Dossier, "config.json");
    internal static string FichierInventaire => Path.Combine(Dossier, "capteurs.txt");
    private static readonly string CheminJournal = Path.Combine(Dossier, "journal.txt");

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--apercu"))
        {
            Apercu.Generer(Path.Combine(Dossier, "apercu"));
            return;
        }

        if (args.Contains("--rawinput"))
        {
            // Sonde d'etude : ecoute les rapports HID bruts et s'arrete seule.
            var duree = 30;
            var i = Array.IndexOf(args, "--rawinput");
            if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var d)) duree = Math.Clamp(d, 5, 300);

            ApplicationConfiguration.Initialize();
            SondeRawInput.Executer(Path.Combine(Dossier, "rawinput.txt"), duree);
            return;
        }

        using var unique = new Mutex(true, "OledMonitor_instance_unique", out var premier);
        if (!premier) return;

        ApplicationConfiguration.Initialize();
        Application.Run(new Contexte());
    }

    internal static void Journaliser(string message)
    {
        try
        {
            File.AppendAllText(CheminJournal, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch { /* le journal ne doit jamais faire tomber l'application */ }
    }
}

/// <summary>Application sans fenetre : une icone dans la zone de notification et deux boucles de rafraichissement.</summary>
internal sealed class Contexte : ApplicationContext
{
    private Config _config;
    private DecalageOled _decalage = new(0, 90); // remplace par AppliquerDecalage
    private readonly Capteurs _capteurs;
    private readonly GameSense _gs = new();
    private readonly Rendu _rendu = new();
    private readonly Musique _musique = new();
    private readonly NiveauAudio _niveau = new();
    private readonly Histogramme _onde = new(Rendu.CasesOnde);
    private readonly Spectre _spectre = new();

    // La lecture des capteurs prend des dizaines de millisecondes : faite sur le
    // fil de l'interface, elle hacherait le spectre une fois par seconde. Elle
    // tourne donc a cote, et l'affichage se sert du dernier releve disponible.
    private readonly object _verrouCapteurs = new();
    private volatile Releve? _dernierReleve;
    private Task? _lectureCapteurs;
    private readonly NotifyIcon _icone;
    private readonly System.Windows.Forms.Timer _minuteur;
    private readonly System.Windows.Forms.Timer _minuteurMusique;
    private readonly Stopwatch _chrono = Stopwatch.StartNew();

    private DateTime _dateConfig;
    private bool _enPause;
    private DateTime _derniereActivite = DateTime.Now;
    private bool _ecranAllume = true;
    private bool _elevationSignalee;

    // Etat de l'affichage sur le GameDAC.
    private string _titreAffiche = "";
    private bool _lieGameDac;
    private bool _defilementActif;
    private double _defilementDebut;
    private double _defilementDuree;
    private double _dernierEnvoi = double.NegativeInfinity;
    private string _dernierEchecDac = "";
    private DateTime _libereJusqua = DateTime.MinValue;

    public Contexte()
    {
        try
        {
            _config = Config.Charger(Program.FichierConfig);
        }
        catch (Exception ex)
        {
            // Au demarrage il n'y a pas d'anciens reglages a conserver : on part
            // sur les defauts, mais en le DISANT.
            _config = new Config();
            Program.Journaliser($"config.json illisible, reglages par defaut : {ex.Message}");
        }
        _dateConfig = DateConfig();
        AppliquerDecalage();

        _capteurs = new Capteurs(_config);
        _musique.Initialiser();
        AppliquerReglagesSpectre();

        try { lock (_verrouCapteurs) _capteurs.EcrireInventaire(Program.FichierInventaire); } catch { }

        var enregistre = _gs.Enregistrer();
        Program.Journaliser(enregistre
            ? $"Enregistre aupres de GameSense sur {_gs.Adresse} - decalage : {_decalage.NombrePositions} positions, cycle de {_decalage.DureeCycle.TotalMinutes:0} min"
            : $"Echec de l'enregistrement GameSense. {_gs.DernierDetail}");

        _icone = new NotifyIcon
        {
            Icon = SystemIcons.Information,
            Visible = true,
            Text = "OledMonitor",
            ContextMenuStrip = ConstruireMenu(),
        };

        _minuteur = new System.Windows.Forms.Timer { Interval = Math.Max(250, _config.IntervalleMs) };
        _minuteur.Tick += (_, _) => Battre();
        _minuteur.Start();

        // Boucle separee et beaucoup plus rapide pour le GameDAC : c'est elle qui
        // rend le defilement du titre fluide, sans multiplier les lectures de capteurs.
        _minuteurMusique = new System.Windows.Forms.Timer { Interval = Math.Max(15, _config.IntervalleMusiqueMs) };
        _minuteurMusique.Tick += (_, _) => RythmerMusique();
        if (_config.MusiqueSurGameDac) _minuteurMusique.Start();
    }

    /// <summary>
    /// Applique le decalage anti-marquage, amplitude bornee.
    ///
    /// Le plafond n'est pas cosmetique : l'amplitude est retranchee des deux
    /// cotes de chaque image, et le nombre de positions croit comme son carre.
    /// Une faute de frappe dans config.json viderait l'ecran ou ferait allouer
    /// des millions de positions a chaque rechargement.
    /// </summary>
    private void AppliquerDecalage()
    {
        var amplitude = Math.Clamp(_config.AmplitudeDecalage, 0, 6);
        if (amplitude != _config.AmplitudeDecalage)
            Program.Journaliser($"AmplitudeDecalage={_config.AmplitudeDecalage} hors bornes, ramene a {amplitude}.");

        _decalage = new DecalageOled(amplitude, _config.PeriodeDecalageSecondes);
        _rendu.Marge = amplitude;
    }

    /// <summary>Reporte les reglages de l'analyseur sur l'objet qui les applique.</summary>
    private void AppliquerReglagesSpectre()
    {
        _spectre.Fenetre = _config.FenetreAnalyse;
        _spectre.FrequenceMin = Math.Clamp(_config.FrequenceMinHz, 20, 2000);
        _spectre.FrequenceMax = Math.Clamp(_config.FrequenceMaxHz, _spectre.FrequenceMin * 2, 22000);
        _spectre.PlageDb = Math.Clamp(_config.PlageDynamiqueDb, 10, 120);
        _spectre.Descente = _config.DescenteSpectre;
    }

    private static DateTime DateConfig()
    {
        try { return File.GetLastWriteTimeUtc(Program.FichierConfig); }
        catch { return DateTime.MinValue; }
    }

    private ContextMenuStrip ConstruireMenu()
    {
        var menu = new ContextMenuStrip();
        var pause = new ToolStripMenuItem("Mettre en pause");
        pause.Click += (_, _) =>
        {
            _enPause = !_enPause;
            pause.Text = _enPause ? "Reprendre" : "Mettre en pause";
            if (_enPause) Eteindre();
        };
        menu.Items.Add(pause);
        menu.Items.Add("Afficher le titre sur le GameDAC", null, (_, _) =>
        {
            // On oublie le titre courant : le prochain tour le traitera comme un nouveau.
            _libereJusqua = DateTime.MinValue;
            _titreAffiche = "";
        });
        menu.Items.Add("Liberer l'ecran du GameDAC", null, (_, _) =>
            _libereJusqua = DateTime.Now.AddSeconds(Math.Max(1, _config.LiberationManuelleSecondes)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Ouvrir config.json", null, (_, _) => Ouvrir(Program.FichierConfig));
        menu.Items.Add("Voir les capteurs detectes", null, (_, _) =>
        {
            try { lock (_verrouCapteurs) _capteurs.EcrireInventaire(Program.FichierInventaire); } catch { }
            Ouvrir(Program.FichierInventaire);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => Quitter());
        return menu;
    }

    private static void Ouvrir(string chemin)
    {
        try { Process.Start(new ProcessStartInfo(chemin) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Relit config.json s'il a change, pour eviter d'avoir a redemarrer.</summary>
    private void RechargerConfigSiBesoin()
    {
        var date = DateConfig();
        if (date == _dateConfig) return;
        try
        {
            _config = Config.Charger(Program.FichierConfig);
            // Charger reecrit le fichier : on relit la date APRES, sinon on
            // rechargerait en boucle a chaque tour.
            _dateConfig = DateConfig();
            AppliquerDecalage();
            _minuteur.Interval = Math.Max(250, _config.IntervalleMs);
            _minuteurMusique.Interval = Math.Max(15, _config.IntervalleMusiqueMs);
            if (_config.MusiqueSurGameDac)
            {
                _minuteurMusique.Start();
            }
            else
            {
                _minuteurMusique.Stop();
                if (_lieGameDac) RelacherGameDac();
            }
            AppliquerReglagesSpectre();
            Program.Journaliser("config.json recharge.");
        }
        catch (Exception ex)
        {
            _dateConfig = date;
            Program.Journaliser($"config.json illisible, anciens reglages conserves : {ex.Message}");
        }
    }

    private void Battre()
    {
        // La relecture passe AVANT la pause : sinon une modification de
        // config.json resterait sans effet tant que l'application est en pause.
        RechargerConfigSiBesoin();
        if (_enPause) return;

        if (_lectureCapteurs is null or { IsCompleted: true })
            _lectureCapteurs = Task.Run(() =>
            {
                try
                {
                    lock (_verrouCapteurs) _dernierReleve = _capteurs.Lire();
                }
                catch (Exception ex)
                {
                    Program.Journaliser($"Lecture des capteurs impossible : {ex.Message}");
                }
            });

        // Avant toute sortie anticipee : la musique ne depend pas des capteurs,
        // et une panne de lecture materielle ne doit pas figer l'autre ecran.
        _musique.Rafraichir();

        if (_dernierReleve is not { } releve) return; // premier releve pas encore pret

        if (!releve.CpuLisible && !_elevationSignalee)
        {
            _elevationSignalee = true;
            Program.Journaliser("Temperature CPU illisible : l'application doit tourner en administrateur.");
        }

        // --- Faut-il allumer l'ecran du clavier ? ---
        var enCharge =
            releve.TempCpu >= _config.SeuilCpuC ||
            releve.TempGpu >= _config.SeuilGpuC ||
            releve.ChargeCpu >= _config.SeuilChargePct ||
            releve.ChargeGpu >= _config.SeuilChargePct;

        if (enCharge) _derniereActivite = DateTime.Now;
        var reposDepuis = (DateTime.Now - _derniereActivite).TotalSeconds;
        var doitAllumer = !_config.EteindreAuRepos || reposDepuis < _config.DelaiExtinctionSecondes;

        if (!doitAllumer)
        {
            if (_ecranAllume) Eteindre();
            _gs.Battement();
            return;
        }
        _ecranAllume = true;

        var d = _decalage.Courant();
        var pages = _config.Pages.Count > 0 ? _config.Pages : new List<string> { "Temperatures" };
        var index = _config.RotationPageSecondes > 0
            ? (int)(_chrono.Elapsed.TotalSeconds / _config.RotationPageSecondes) % pages.Count
            : 0;

        using var image = pages[index] switch
        {
            "Ventilateurs" => _rendu.PageVentilateurs(releve, _config, d),
            "Charges" => _rendu.PageCharges(releve, d),
            _ => _rendu.PageTemperatures(releve, d),
        };

        if (!_gs.EnvoyerImage(GameSense.EvtClavier, Rendu.Empaqueter(image), 128, 40))
        {
            // Engine a peut-etre redemarre : son port change a chaque fois.
            if (_gs.LireAdresse()) _gs.Enregistrer();
        }

        // L'alerte d'elevation reste visible tant qu'elle vaut : sinon elle
        // serait ecrasee par les temperatures au tour meme ou on la pose.
        _icone.Text = releve.CpuLisible
            ? $"CPU {Fmt(releve.TempCpu)}  GPU {Fmt(releve.TempGpu)}"
            : $"GPU {Fmt(releve.TempGpu)} - a lancer en administrateur";
    }

    private static string Fmt(double? v) => v is null ? "--" : $"{(int)Math.Round(v.Value)}°";

    /// <summary>
    /// Pilote l'ecran du GameDAC.
    ///
    /// Le principe tient en une phrase : on n'ecrit que quand il y a quelque chose
    /// de neuf a montrer, puis on se tait. L'ecran du GameDAC est aussi son menu de
    /// reglages ; tant que personne n'ecrit, l'appareil peut l'afficher des que
    /// l'utilisateur touche la molette, et la derniere image reste sinon en place.
    ///
    /// Un nouveau titre declenche donc une phase de defilement, puis une image
    /// figee, puis plus rien jusqu'au morceau suivant.
    /// </summary>
    private void RythmerMusique()
    {
        if (_enPause || !_config.MusiqueSurGameDac)
        {
            if (_lieGameDac) RelacherGameDac();
            return;
        }

        // L'ecran du GameDAC est aussi son menu. On s'efface quand l'utilisateur
        // a visiblement la main dessus : variation de volume (la molette pilote
        // le volume de Windows) ou liberation demandee depuis l'icone.
        if (_config.PauseApresVolumeSecondes > 0
            && (DateTime.Now - _niveau.DerniereVariationVolume).TotalSeconds < _config.PauseApresVolumeSecondes)
            _libereJusqua = _niveau.DerniereVariationVolume.AddSeconds(_config.PauseApresVolumeSecondes);

        if (DateTime.Now < _libereJusqua)
        {
            if (_lieGameDac)
            {
                RelacherGameDac();
                // Le prochain tour apres la pause retraitera le titre comme neuf,
                // donc reliera l'ecran et redessinera.
                _titreAffiche = "";
            }
            return;
        }

        var titre = _musique.Titre;

        // L'echantillonnage tourne a la cadence de ce minuteur, independamment
        // de la cadence d'affichage : l'histogramme se remplit en continu meme
        // quand on n'ecrit sur l'ecran que toutes les quelques secondes.
        if (!EstVivant && _musique.EnLecture
            && _musique.Avancement is { } ou && _niveau.Crete() is { } crete)
            _onde.Enregistrer(ou, crete);

        if (!_musique.EnLecture || titre.Length == 0)
        {
            // Plus de musique : l'ecran revient entierement a l'appareil.
            if (_lieGameDac) RelacherGameDac();
            _titreAffiche = "";
            return;
        }

        if (titre != _titreAffiche)
        {
            if (!_lieGameDac)
            {
                _lieGameDac = _gs.OuvrirGameDac();
                if (!_lieGameDac)
                {
                    // On ne retient PAS le titre : sans cela, un echec passager
                    // condamnerait ce morceau a ne jamais s'afficher.
                    var detail = _gs.DernierDetail;
                    if (detail != _dernierEchecDac)
                    {
                        _dernierEchecDac = detail;
                        Program.Journaliser($"Prise en main du GameDAC impossible. {detail}");
                    }
                    return;
                }
                _dernierEchecDac = "";
            }
            _titreAffiche = titre;
            _onde.Reinitialiser(); // l'histogramme appartient au morceau

            var largeur = _rendu.LargeurTitre(titre);
            if (largeur > _rendu.LargeurUtile && _config.VitesseDefilementPxParSeconde > 0)
            {
                // Un passage complet, c'est la largeur du titre plus le blanc qui
                // le separe de sa copie. Le plafond n'est la que par securite.
                var cycle = largeur + Rendu.EspaceDefilement;
                _defilementActif = true;
                _defilementDebut = _chrono.Elapsed.TotalSeconds;
                _defilementDuree = Math.Min(
                    cycle / _config.VitesseDefilementPxParSeconde + 1.0,
                    Math.Max(1, _config.DureeDefilementMaxSecondes));
            }
            else
            {
                // Titre court : une seule image suffit, inutile de le faire defiler.
                _defilementActif = false;
                EnvoyerMusique(titre, 0, fige: true);
                return;
            }
        }

        var defilement = 0f;
        if (_defilementActif)
        {
            var ecoule = _chrono.Elapsed.TotalSeconds - _defilementDebut;
            if (ecoule >= _defilementDuree && !_config.DefilementContinu) _defilementActif = false;
            else defilement = (float)(ecoule * _config.VitesseDefilementPxParSeconde);
        }

        // Le spectre represente le son de l'instant : il doit etre redessine a
        // chaque tour, sinon il n'a aucun sens. Les autres mises en forme se
        // contentent d'un rafraichissement lent, qui laisse le menu du GameDAC
        // accessible entre deux images.
        if (EstVivant)
        {
            EnvoyerMusique(titre, defilement, fige: !_defilementActif);
            return;
        }

        if (!_defilementActif)
        {
            if (_chrono.Elapsed.TotalSeconds - _dernierEnvoi >= _config.RetourMusiqueSecondes)
                EnvoyerMusique(titre, 0, fige: true);
            return;
        }

        EnvoyerMusique(titre, defilement, fige: false);
    }

    /// <summary>Vrai pour les mises en forme qui doivent etre redessinees en continu.</summary>
    private bool EstVivant => _config.StyleMusique == "Spectre";

    private void EnvoyerMusique(string titre, float defilement, bool fige)
    {
        _dernierEnvoi = _chrono.Elapsed.TotalSeconds;
        using var image = _rendu.PageMusique(
            _config.StyleMusique,
            _musique.Info with
            {
                Titre = titre,
                Onde = _onde,
                Niveaux = EstVivant ? _spectre.Lire(Rendu.CasesOnde) : null,
            },
            defilement, _decalage.Courant(), fige);

        if (!_gs.EnvoyerImage(GameSense.EvtGameDac, Rendu.Empaqueter(image), 128, 52))
        {
            // Engine a pu redemarrer : la liaison n'existe plus cote SteelSeries
            // alors qu'on la croit toujours ouverte. On oublie tout pour que le
            // prochain tour relie l'ecran et redessine.
            _lieGameDac = false;
            _titreAffiche = "";
        }
    }

    private void RelacherGameDac()
    {
        _lieGameDac = false;
        _defilementActif = false;
        // On oublie le titre en meme temps : c'est lui qui declenche la
        // reliaison. Le garder ferait croire a l'ecran qu'il est deja a jour,
        // et il resterait mort jusqu'au morceau suivant.
        _titreAffiche = "";
        _gs.FermerGameDac();
    }

    private void Eteindre()
    {
        _ecranAllume = false;
        using var noir = Rendu.PageNoire(40);
        _gs.EnvoyerImage(GameSense.EvtClavier, Rendu.Empaqueter(noir), 128, 40);
    }

    private void Quitter()
    {
        _minuteur.Stop();
        _minuteurMusique.Stop();
        if (_lieGameDac) RelacherGameDac();
        _gs.Retirer();
        _icone.Visible = false;
        _icone.Dispose();
        _rendu.Dispose();
        lock (_verrouCapteurs) _capteurs.Dispose();
        _niveau.Dispose();
        _spectre.Dispose();
        _gs.Dispose();
        ExitThread();
    }
}
