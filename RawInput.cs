using System.Runtime.InteropServices;
using System.Text;

namespace OledMonitor;

/// <summary>
/// Sonde Raw Input : ecoute les rapports HID bruts que Windows veut bien
/// recopier aux applications, y compris ceux qu'il consomme pour son propre
/// compte, comme les commandes de volume.
///
/// Une lecture directe du peripherique ne donne rien quand un client du systeme
/// s'est deja installe sur la collection. Raw Input est la voie officielle pour
/// en recevoir une copie, et <c>RIDEV_INPUTSINK</c> la livre meme sans le focus,
/// ce qu'il faut a une application de barre des taches.
///
/// Cette sonde n'ecrit jamais sur un peripherique : elle lit.
/// </summary>
internal static class SondeRawInput
{
    private const int WM_INPUT = 0x00FF;
    private const int RID_INPUT = 0x10000003;
    private const int RIM_TYPEHID = 2;
    private const int RIDEV_INPUTSINK = 0x00000100;
    private const int RIDI_DEVICENAME = 0x20000007;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort UsagePage;
        public ushort Usage;
        public int Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public int Type;
        public int Size;
        public IntPtr Device;
        public IntPtr Parametre;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] devices, int nombre, int taille);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetRawInputData(
        IntPtr entree, int commande, IntPtr donnees, ref int taille, int tailleEntete);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetRawInputDeviceInfoW(
        IntPtr peripherique, int commande, IntPtr donnees, ref int taille);

    private sealed class FenetreMessages : NativeWindow
    {
        private readonly Action<IntPtr> _surEntree;

        public FenetreMessages(Action<IntPtr> surEntree)
        {
            _surEntree = surEntree;
            // Fenetre de messages seule : invisible, sans barre des taches,
            // elle n'existe que pour recevoir WM_INPUT.
            CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT) _surEntree(m.LParam);
            base.WndProc(ref m);
        }
    }

    public static void Executer(string chemin, int secondes)
    {
        var journal = new StringBuilder();
        var noms = new Dictionary<IntPtr, string>();
        var recus = 0;

        void Noter(string ligne)
        {
            journal.AppendLine(ligne);
            Console.WriteLine(ligne);
        }

        Noter($"Sonde Raw Input - {DateTime.Now:yyyy-MM-dd HH:mm:ss} - {secondes} s");
        Noter("Tourne la molette du GameDAC, appuie dessus, navigue dans son menu.");
        Noter(new string('-', 70));

        var fenetre = new FenetreMessages(entree => Traiter(entree, noms, Noter, ref recus));

        // Page 0x0C = controles consommateur (volume, lecture, pistes).
        // Page 0x01 usage 0x80 = controles systeme. On prend les deux : si la
        // molette passe par HID, elle est forcement dans l'une des deux.
        var demandes = new[]
        {
            new RAWINPUTDEVICE { UsagePage = 0x0C, Usage = 0x01, Flags = RIDEV_INPUTSINK, Target = fenetre.Handle },
            new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x80, Flags = RIDEV_INPUTSINK, Target = fenetre.Handle },
        };

        if (!RegisterRawInputDevices(demandes, demandes.Length, Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            Noter($"ECHEC de l'inscription Raw Input : erreur {Marshal.GetLastWin32Error()}");
            File.WriteAllText(chemin, journal.ToString());
            return;
        }
        Noter("Inscription Raw Input acceptee. En ecoute...");

        var minuteur = new System.Windows.Forms.Timer { Interval = secondes * 1000 };
        minuteur.Tick += (_, _) => { minuteur.Stop(); Application.ExitThread(); };
        minuteur.Start();
        Application.Run();

        Noter(new string('-', 70));
        Noter($"TERMINE : {recus} rapport(s) recu(s).");
        File.WriteAllText(chemin, journal.ToString());
    }

    private static void Traiter(IntPtr entree, Dictionary<IntPtr, string> noms,
        Action<string> noter, ref int recus)
    {
        var taille = 0;
        var entete = Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(entree, RID_INPUT, IntPtr.Zero, ref taille, entete) != 0 || taille <= 0) return;

        var tampon = Marshal.AllocHGlobal(taille);
        try
        {
            if (GetRawInputData(entree, RID_INPUT, tampon, ref taille, entete) != taille) return;

            var tete = Marshal.PtrToStructure<RAWINPUTHEADER>(tampon);
            if (tete.Type != RIM_TYPEHID) return;

            var corps = tampon + entete;
            var tailleRapport = Marshal.ReadInt32(corps);
            var nombre = Marshal.ReadInt32(corps + 4);
            var donnees = corps + 8;

            var octets = new byte[Math.Min(tailleRapport * nombre, 64)];
            Marshal.Copy(donnees, octets, 0, octets.Length);

            if (!noms.TryGetValue(tete.Device, out var nom))
            {
                nom = NomPeripherique(tete.Device);
                noms[tete.Device] = nom;
            }

            recus++;
            var hex = string.Join(' ', octets.Select(o => o.ToString("X2")));
            noter($"{DateTime.Now:HH:mm:ss.fff}  {nom}");
            noter($"    {nombre} rapport(s) de {tailleRapport} octets : {hex}");
        }
        finally
        {
            Marshal.FreeHGlobal(tampon);
        }
    }

    private static string NomPeripherique(IntPtr peripherique)
    {
        var taille = 0;
        if (GetRawInputDeviceInfoW(peripherique, RIDI_DEVICENAME, IntPtr.Zero, ref taille) != 0 || taille <= 0)
            return "(peripherique inconnu)";

        var tampon = Marshal.AllocHGlobal(taille * 2);
        try
        {
            if (GetRawInputDeviceInfoW(peripherique, RIDI_DEVICENAME, tampon, ref taille) < 0)
                return "(nom illisible)";

            var nom = Marshal.PtrToStringUni(tampon) ?? "";
            var marque = nom.Contains("1038", StringComparison.OrdinalIgnoreCase) ? " <<< SteelSeries" : "";
            return nom + marque;
        }
        finally
        {
            Marshal.FreeHGlobal(tampon);
        }
    }
}
