using System.Diagnostics.CodeAnalysis;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace OledMonitor;

/// <summary>
/// Analyseur de spectre temps reel sur la sortie audio de Windows.
///
/// Contrairement a <see cref="Histogramme"/>, rien n'est memorise : a chaque
/// lecture, la totalite des colonnes represente le son de l'instant. C'est une
/// photographie, pas une archive.
///
/// La capture se fait en boucle de retour (loopback) sur le peripherique de
/// sortie : on ecoute ce que Windows joue, sans micro et sans toucher au son.
/// Les echantillons ne servent qu'au calcul et ne sont jamais conserves.
/// </summary>
public sealed class Spectre : IDisposable
{
    private readonly object _verrou = new();

    private int _fenetre = 1024;

    /// <summary>Frequence de la premiere colonne, en hertz.</summary>
    public double FrequenceMin { get; set; } = 50;

    /// <summary>Frequence de la derniere colonne, en hertz.</summary>
    public double FrequenceMax { get; set; } = 16000;

    /// <summary>Plage dynamique affichee, en decibels sous le maximum courant.</summary>
    public double PlageDb { get; set; } = 55;

    /// <summary>Vitesse de retombee des colonnes, de 0 (instantanee) a 1 (figee).</summary>
    public double Descente { get; set; } = 0.72;

    /// <summary>
    /// Taille de la fenetre d'analyse, en echantillons, ramenee a la puissance
    /// de deux la plus proche : la transformee de Fourier rapide n'accepte que
    /// celles-la.
    /// </summary>
    public int Fenetre
    {
        get => _fenetre;
        set
        {
            var borne = (int)Math.Clamp(value, 256, 8192);
            var puissance = 1 << (int)Math.Round(Math.Log2(borne));
            if (puissance == _fenetre) return;

            lock (_verrou)
            {
                _fenetre = puissance;
                _tampon = new float[_fenetre];
                _position = 0;
                _ecrits = 0;
            }
        }
    }

    // Tampon circulaire : on ecrit a la position courante et on avance, plutot
    // que de decaler le tableau. A 48 kHz, un decalage par echantillon
    // representerait des dizaines de millions de copies par seconde.
    private float[] _tampon = new float[1024];
    private int _position;
    private int _ecrits;

    private MMDeviceEnumerator? _enumerateur;
    private WasapiRecorder? _capture;
    private WaveFormat? _format;
    private DateTime _prochaineTentative = DateTime.MinValue;

    private double[] _colonnes = Array.Empty<double>();
    private double[] _affiche = Array.Empty<double>();
    private double _reference = 1e-4;

    public Spectre() => Demarrer();

    private void Demarrer()
    {
        try
        {
            Arreter();
            _enumerateur ??= new MMDeviceEnumerator();
            using var sortie = _enumerateur.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            _capture = new WasapiRecorderBuilder()
                .WithDevice(sortie)
                .WithLoopbackCapture()
                .Build();
            _format = _capture.WaveFormat;
            if (!EstFlottant32(_format))
                Program.Journaliser(
                    $"Format de capture inexploitable ({_format?.Encoding}, {_format?.BitsPerSample} bits) : spectre indisponible.");

            _capture.DataAvailable += Recevoir;
            _capture.RecordingStopped += (_, _) => _prochaineTentative = DateTime.UtcNow.AddSeconds(2);
            _capture.StartRecording();
        }
        catch (Exception ex)
        {
            _capture = null;
            _prochaineTentative = DateTime.UtcNow.AddSeconds(5);
            Program.Journaliser($"Capture audio indisponible : {ex.GetBaseException().Message}");
        }
    }

    /// <summary>Sous-format KSDATAFORMAT_SUBTYPE_IEEE_FLOAT.</summary>
    private static readonly Guid SousFormatFlottant = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>
    /// La capture n'est exploitable que si les echantillons sont des flottants
    /// 32 bits, puisque le tampon est reinterprete tel quel. Un format PCM
    /// 32 bits entier passerait un simple test de taille et donnerait des
    /// valeurs de l'ordre du milliard, qui satureraient l'echelle adaptative
    /// et videraient l'affichage sans aucun message.
    /// </summary>
    private static bool EstFlottant32([NotNullWhen(true)] WaveFormat? format) =>
        format is { BitsPerSample: 32 }
        && (format.Encoding == WaveFormatEncoding.IeeeFloat
            || (format is WaveFormatExtensible etendu && etendu.SubFormat == SousFormatFlottant));

    private void Arreter()
    {
        try
        {
            if (_capture is null) return;
            _capture.DataAvailable -= Recevoir;
            _capture.StopRecording();
            _capture.Dispose();
        }
        catch { /* le peripherique a pu disparaitre */ }
        finally { _capture = null; }
    }

    /// <summary>
    /// Appele par NAudio sur son propre fil, directement sur le tampon WASAPI :
    /// on se contente de garder les derniers echantillons, melanges en mono.
    /// Tout le calcul attend l'affichage, et rien n'est conserve au-dela de la
    /// fenetre d'analyse.
    /// </summary>
    private void Recevoir(ReadOnlySpan<byte> tampon, AudioClientBufferFlags drapeaux,
        long positionPeripherique, long positionHorloge)
    {
        var format = _format;
        if (!EstFlottant32(format)) return;

        // WASAPI signale les paquets silencieux sans remplir le tampon : on les
        // traite comme du vrai silence, sinon le spectre resterait fige.
        var silence = (drapeaux & AudioClientBufferFlags.Silent) != 0;
        var canaux = Math.Max(1, format.Channels);
        var echantillons = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(tampon);

        lock (_verrou)
        {
            for (var i = 0; i + canaux <= echantillons.Length; i += canaux)
            {
                float somme = 0;
                if (!silence)
                    for (var c = 0; c < canaux; c++) somme += echantillons[i + c];

                _tampon[_position] = somme / canaux;
                _position = (_position + 1) % _fenetre;
                if (_ecrits < _fenetre) _ecrits++;
            }
        }
    }

    /// <summary>
    /// Niveau de chaque colonne, de 0 a 1, calcule sur le son de l'instant.
    /// Retourne un tableau vide si la capture n'est pas disponible.
    /// </summary>
    public double[] Lire(int colonnes)
    {
        if (_capture is null)
        {
            if (DateTime.UtcNow < _prochaineTentative) return Array.Empty<double>();
            Demarrer();
            if (_capture is null) return Array.Empty<double>();
        }

        if (_colonnes.Length != colonnes)
        {
            _colonnes = new double[colonnes];
            _affiche = new double[colonnes];
        }

        float[] copie;
        lock (_verrou)
        {
            if (_ecrits < _fenetre) return _affiche;
            copie = new float[_fenetre];
            // On remet le tampon circulaire a plat, du plus ancien au plus recent.
            var reste = _fenetre - _position;
            Array.Copy(_tampon, _position, copie, 0, reste);
            Array.Copy(_tampon, 0, copie, reste, _position);
        }

        var fenetre = _fenetre;
        var complexe = new Complex[fenetre];
        for (var i = 0; i < fenetre; i++)
        {
            complexe[i].X = (float)(copie[i] * FastFourierTransform.HammingWindow(i, fenetre));
            complexe[i].Y = 0;
        }
        FastFourierTransform.FFT(true, (int)Math.Log2(fenetre), complexe);

        var echantillonnage = _format?.SampleRate ?? 48000;
        var parCase = (double)echantillonnage / fenetre;
        var utiles = fenetre / 2;

        // Les colonnes sont reparties logarithmiquement : l'oreille entend les
        // octaves, pas les hertz. En lineaire, les trois quarts de l'ecran
        // seraient occupes par des aigus inaudibles.
        var maximum = 0.0;
        for (var c = 0; c < colonnes; c++)
        {
            var basse = FrequenceMin * Math.Pow(FrequenceMax / FrequenceMin, (double)c / colonnes);
            var haute = FrequenceMin * Math.Pow(FrequenceMax / FrequenceMin, (c + 1.0) / colonnes);

            var debut = Math.Clamp((int)(basse / parCase), 1, utiles - 1);
            var fin = Math.Clamp((int)(haute / parCase), debut + 1, utiles);

            var crete = 0.0;
            for (var b = debut; b < fin; b++)
            {
                var amplitude = Math.Sqrt(complexe[b].X * complexe[b].X + complexe[b].Y * complexe[b].Y);
                if (amplitude > crete) crete = amplitude;
            }

            if (crete > maximum) maximum = crete;
            _colonnes[c] = crete;
        }

        // Sensibilite adaptative : l'echelle se cale sur le niveau courant et
        // redescend lentement, pour qu'un morceau discret remplisse l'ecran
        // autant qu'un morceau compresse.
        _reference = Math.Max(_reference * 0.97, 1e-5);
        if (maximum > _reference) _reference = maximum;

        for (var c = 0; c < colonnes; c++)
        {
            var db = 20 * Math.Log10(Math.Max(_colonnes[c], 1e-9) / _reference);
            var part = Math.Clamp(1 + db / PlageDb, 0, 1);

            // Montee immediate, descente amortie : sans cela les colonnes
            // clignoteraient au rythme des transitoires au lieu de retomber.
            _affiche[c] = Math.Max(part, _affiche[c] * Math.Clamp(Descente, 0, 0.98));
        }

        return _affiche;
    }

    public void Dispose()
    {
        Arreter();
        _enumerateur?.Dispose();
        _enumerateur = null;
    }
}
