using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace ShareEverything;

/// <summary>Un fichier proposé au téléphone.</summary>
public sealed record Fichier(string Id, string Chemin, string Nom, long Taille);

/// <summary>
/// Le petit serveur web que le téléphone ouvre en scannant le QR code. Toutes les adresses commencent par un jeton tiré
/// au hasard à chaque partage : sans lui, le serveur ne répond rien. Il ne sert que les fichiers de la liste et, si on
/// l'accepte, reçoit ce que le téléphone envoie dans le dossier de réception. Ne connaît pas la fenêtre, d'où les tests.
/// </summary>
public sealed class Serveur(Action<string> journal) : IAsyncDisposable
{
    private readonly object _verrou = new();
    private readonly List<Fichier> _fichiers = [];
    private WebApplication? _appli;
    private int _suivant;

    /// <summary>Le jeton du partage en cours : 16 lettres et chiffres, soit 95 bits de hasard.</summary>
    public string Jeton { get; private set; } = NouveauJeton();

    public int Port { get; private set; }
    public bool EnLigne => _appli is not null;
    public bool AccepteLesEnvois { get; set; }
    public string DossierDeReception { get; set; } = "";

    /// <summary>Le nom du PC, montré en haut de la page du téléphone.</summary>
    public string NomDuPc { get; init; } = Environment.MachineName;

    /// <summary>Un fichier est parti vers le téléphone, ou en est arrivé.</summary>
    public event Action? Changement;

    public int Telecharges { get; private set; }
    public int Recus { get; private set; }

    public IReadOnlyList<Fichier> Fichiers
    {
        get { lock (_verrou) return _fichiers.ToList(); }
    }

    public static string NouveauJeton()
    {
        const string Signes = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(16, 0, (s, _) =>
        {
            for (var i = 0; i < s.Length; i++) s[i] = Signes[RandomNumberGenerator.GetInt32(Signes.Length)];
        });
    }

    public Fichier? Ajouter(string chemin)
    {
        var info = new FileInfo(chemin);
        if (!info.Exists) return null;
        lock (_verrou)
        {
            if (_fichiers.FirstOrDefault(f => string.Equals(f.Chemin, info.FullName, StringComparison.OrdinalIgnoreCase)) is { } deja) return deja;
            var f = new Fichier((++_suivant).ToString(), info.FullName, info.Name, info.Length);
            _fichiers.Add(f);
            return f;
        }
    }

    public void Retirer(string id)
    {
        lock (_verrou) _fichiers.RemoveAll(f => f.Id == id);
    }

    public void Vider()
    {
        lock (_verrou) _fichiers.Clear();
    }

    /// <summary>L'adresse à mettre dans le QR code.</summary>
    public string AdressePour(IPAddress ip) => $"http://{ip}:{Port}/{Jeton}/";

    /// <summary>
    /// Ouvre le serveur sur cette adresse (IPAddress.Any : toutes les cartes réseau) et ce port (0 : un port libre au
    /// hasard). Si le port voulu est pris, un autre est choisi. Un nouveau jeton est tiré à chaque fois.
    /// </summary>
    public async Task Demarrer(IPAddress ecoute, int port)
    {
        if (_appli is not null) return;
        Jeton = NouveauJeton();
        try
        {
            _appli = await Lancer(ecoute, port);
        }
        catch (Exception e) when (port != 0 && e is IOException or InvalidOperationException)
        {
            journal($"Le port {port} est déjà pris, un autre est choisi.");
            _appli = await Lancer(ecoute, 0);
        }
        Port = new Uri(_appli.Urls.First()).Port;
    }

    public async Task Arreter()
    {
        if (_appli is null) return;
        var appli = _appli;
        _appli = null;
        using (var delai = new CancellationTokenSource(TimeSpan.FromSeconds(2))) await appli.StopAsync(delai.Token);
        await appli.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await Arreter();

    private async Task<WebApplication> Lancer(IPAddress ecoute, int port)
    {
        var constructeur = WebApplication.CreateSlimBuilder();
        constructeur.Logging.ClearProviders();
        constructeur.WebHost.ConfigureKestrel(o =>
        {
            o.Listen(ecoute, port);
            o.Limits.MaxRequestBodySize = null;   // une vidéo de 4 Go doit passer
            o.AddServerHeader = false;
        });
        var appli = constructeur.Build();
        var racine = $"/{Jeton}";

        // Le routage ne distingue pas « /jeton » de « /jeton/ ». La page a besoin de la barre finale : ses liens
        // (« liste », « f/3 ») sont relatifs.
        appli.MapGet(racine + "/", (HttpContext c) =>
        {
            if (!c.Request.Path.Value!.EndsWith('/')) return Results.Redirect(racine + "/");
            journal($"Page ouverte par {Appareil(c)}.");
            return Results.Content(Page.Html(NomDuPc), "text/html; charset=utf-8");
        });
        appli.MapGet(racine + "/liste", () => Results.Json(new
        {
            pc = NomDuPc,
            envois = AccepteLesEnvois,
            fichiers = Fichiers.Select(f => new { id = f.Id, nom = f.Nom, taille = f.Taille }),
        }));
        appli.MapGet(racine + "/f/{id}", (string id, HttpContext c) =>
        {
            var f = Fichiers.FirstOrDefault(x => x.Id == id);
            if (f is null || !File.Exists(f.Chemin)) return Results.NotFound();
            // Une reprise (Range) d'un téléchargement déjà compté ne le recompte pas.
            if (string.IsNullOrEmpty(c.Request.Headers.Range))
            {
                journal($"{f.Nom} part vers {Appareil(c)}.");
                Telecharges++;
                Changement?.Invoke();
            }
            return Results.File(f.Chemin, "application/octet-stream", f.Nom, enableRangeProcessing: true);
        });
        appli.MapGet(racine + "/tout.zip", Zip);
        // Converti en Delegate : sinon Recevoir passe pour un RequestDelegate, et son résultat (le refus 403…) n'est
        // jamais écrit.
        appli.MapPost(racine + "/envoi", (Delegate)(Func<HttpContext, Task<IResult>>)Recevoir);
        // Tout le reste, et tout ce qui n'a pas le jeton : rien.
        appli.MapFallback(() => Results.NotFound());

        try
        {
            await appli.StartAsync();
        }
        catch
        {
            await appli.DisposeAsync();
            throw;
        }
        return appli;
    }

    private static string Appareil(HttpContext c) => c.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "un appareil";

    /// <summary>Tous les fichiers d'un coup, dans un ZIP écrit au fil de l'eau (sans compresser : photos et vidéos le sont déjà).</summary>
    private async Task Zip(HttpContext c)
    {
        var fichiers = Fichiers.Where(f => File.Exists(f.Chemin)).ToList();
        journal($"Les {fichiers.Count} fichiers partent vers {Appareil(c)}, en ZIP.");
        Telecharges += fichiers.Count;
        Changement?.Invoke();
        c.Response.ContentType = "application/zip";
        c.Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = $"Partage de {NomDuPc}.zip" }.ToString();
        c.Features.Get<IHttpBodyControlFeature>()!.AllowSynchronousIO = true;
        using var zip = new ZipArchive(c.Response.Body, ZipArchiveMode.Create, leaveOpen: true);
        var pris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in fichiers)
        {
            var nom = f.Nom;
            for (var n = 2; !pris.Add(nom); n++) nom = $"{Path.GetFileNameWithoutExtension(f.Nom)} ({n}){Path.GetExtension(f.Nom)}";
            var entree = zip.CreateEntry(nom, CompressionLevel.NoCompression);
            entree.LastWriteTime = File.GetLastWriteTime(f.Chemin);
            await using var source = File.OpenRead(f.Chemin);
            await using var cible = entree.Open();
            await source.CopyToAsync(cible, c.RequestAborted);
        }
    }

    /// <summary>
    /// Ce que le téléphone envoie, lu morceau par morceau et écrit directement sur le disque (rien n'est gardé en
    /// mémoire). Chaque fichier arrive d'abord en « .partiel » : un envoi coupé ne laisse pas de fichier tronqué.
    /// </summary>
    private async Task<IResult> Recevoir(HttpContext c)
    {
        if (!AccepteLesEnvois) return Results.StatusCode(403);
        if (!MediaTypeHeaderValue.TryParse(c.Request.ContentType, out var type) || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 } frontiere)
            return Results.BadRequest();
        Directory.CreateDirectory(DossierDeReception);
        var lecteur = new MultipartReader(frontiere, c.Request.Body);
        var recus = new List<string>();
        while (await lecteur.ReadNextSectionAsync(c.RequestAborted) is { } section)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)) continue;
            var nomEnvoye = HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
            if (string.IsNullOrEmpty(nomEnvoye)) continue;
            var cible = NomLibre(DossierDeReception, NomPropre(nomEnvoye));
            var partiel = cible + ".partiel";
            try
            {
                await using (var sortie = new FileStream(partiel, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, true))
                    await section.Body.CopyToAsync(sortie, c.RequestAborted);
                // Un autre envoi a pu prendre le nom entre-temps (sans jamais écraser : Move refuse un fichier existant).
                if (File.Exists(cible)) cible = NomLibre(DossierDeReception, Path.GetFileName(cible));
                File.Move(partiel, cible);
            }
            catch
            {
                try { File.Delete(partiel); } catch (IOException) { }
                throw;
            }
            recus.Add(Path.GetFileName(cible));
            Recus++;
            journal($"{Path.GetFileName(cible)} reçu de {Appareil(c)}.");
            Changement?.Invoke();
        }
        return Results.Json(new { recus });
    }

    /// <summary>
    /// Un nom de fichier sans chemin ni caractère interdit par Windows. « ../../evil.txt » devient « evil.txt »,
    /// un nom vide « fichier ».
    /// </summary>
    public static string NomPropre(string nom)
    {
        nom = nom.Replace('\\', '/');
        nom = nom[(nom.LastIndexOf('/') + 1)..];
        var interdits = Path.GetInvalidFileNameChars();
        var propre = new StringBuilder(nom.Length);
        foreach (var c in nom) propre.Append(interdits.Contains(c) || char.IsControl(c) ? '_' : c);
        var resultat = propre.ToString().Trim().TrimEnd('.');
        if (resultat.Length == 0 || resultat.All(c => c == '.')) return "fichier";
        // Les noms réservés de Windows (CON, NUL, COM1…) ne peuvent pas être des fichiers.
        var tete = Path.GetFileNameWithoutExtension(resultat).ToUpperInvariant();
        if (tete is "CON" or "PRN" or "AUX" or "NUL" || (tete.Length == 4 && (tete.StartsWith("COM") || tete.StartsWith("LPT")) && char.IsDigit(tete[3])))
            resultat = "_" + resultat;
        return resultat.Length > 180 ? resultat[..(180 - Path.GetExtension(resultat).Length)] + Path.GetExtension(resultat) : resultat;
    }

    /// <summary>« photo.jpg », ou « photo (2).jpg » si le premier existe déjà : rien n'est jamais écrasé.</summary>
    public static string NomLibre(string dossier, string nom)
    {
        var chemin = Path.Combine(dossier, nom);
        for (var n = 2; File.Exists(chemin) || File.Exists(chemin + ".partiel"); n++)
            chemin = Path.Combine(dossier, $"{Path.GetFileNameWithoutExtension(nom)} ({n}){Path.GetExtension(nom)}");
        return chemin;
    }
}
