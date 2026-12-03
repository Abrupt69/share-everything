using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ShareEverything;
using Xunit;

namespace ShareEverything.Tests;

/// <summary>
/// Un vrai serveur, sur 127.0.0.1 seulement (écouter sur le réseau ferait poser la question du pare-feu de Windows),
/// interrogé comme le ferait le téléphone.
/// </summary>
public sealed class ServeurTests : IAsyncLifetime
{
    private readonly string _dossier = Directory.CreateTempSubdirectory("share-essai-").FullName;
    private readonly List<string> _journal = [];
    private readonly Serveur _serveur;
    private readonly HttpClient _client = new();
    private string _base = "";

    public ServeurTests()
    {
        _serveur = new Serveur(l => { lock (_journal) _journal.Add(l); }) { NomDuPc = "PC-ESSAI <&>" };
    }

    public async Task InitializeAsync()
    {
        _serveur.DossierDeReception = Path.Combine(_dossier, "recus");
        await _serveur.Demarrer(IPAddress.Loopback, 0);
        _base = _serveur.AdressePour(IPAddress.Loopback);
    }

    public async Task DisposeAsync()
    {
        await _serveur.DisposeAsync();
        _client.Dispose();
        Directory.Delete(_dossier, true);
    }

    private string Ecrire(string nom, int octets)
    {
        var chemin = Path.Combine(_dossier, nom);
        var contenu = new byte[octets];
        new Random(octets).NextBytes(contenu);
        File.WriteAllBytes(chemin, contenu);
        return chemin;
    }

    [Fact]
    public void L_adresse_porte_le_port_choisi_et_le_jeton()
    {
        Assert.True(_serveur.Port > 0);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/[A-Za-z0-9]{16}/$", _base);
        Assert.Matches("^[a-km-zA-HJ-NP-Z2-9]{16}$", _serveur.Jeton);   // ni 0, O, 1, l, I : rien à confondre
    }

    [Fact]
    public async Task Sans_le_jeton_le_serveur_ne_repond_rien()
    {
        var racine = $"http://127.0.0.1:{_serveur.Port}/";
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(racine)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(racine + "liste")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(racine + "AAAAAAAAAAAAAAAA/liste")).StatusCode);
    }

    [Fact]
    public async Task La_page_est_en_francais_et_le_nom_du_pc_y_est_echappe()
    {
        var page = await _client.GetStringAsync(_base);
        Assert.Contains("<html lang=\"fr\">", page);
        Assert.Contains("Partagé par PC-ESSAI &lt;&amp;&gt;", page);
        Assert.DoesNotContain("PC-ESSAI <&>", page);
    }

    [Fact]
    public async Task La_liste_donne_les_fichiers_et_si_le_pc_accepte_les_envois()
    {
        _serveur.Ajouter(Ecrire("photo.jpg", 1000));
        _serveur.Ajouter(Ecrire("vidéo été.mp4", 3000));
        _serveur.Ajouter(Path.Combine(_dossier, "absent.txt"));   // un fichier qui n'existe pas n'entre pas
        using var d = JsonDocument.Parse(await _client.GetStringAsync(_base + "liste"));
        var fichiers = d.RootElement.GetProperty("fichiers").EnumerateArray().ToList();
        Assert.Equal(["photo.jpg", "vidéo été.mp4"], fichiers.Select(f => f.GetProperty("nom").GetString()));
        Assert.Equal(3000, fichiers[1].GetProperty("taille").GetInt64());
        Assert.False(d.RootElement.GetProperty("envois").GetBoolean());
    }

    [Fact]
    public async Task Un_fichier_se_telecharge_entier_et_par_morceaux()
    {
        var chemin = Ecrire("vidéo été.mp4", 200_000);
        var f = _serveur.Ajouter(chemin)!;
        using var reponse = await _client.GetAsync(_base + "f/" + f.Id);
        Assert.Equal(File.ReadAllBytes(chemin), await reponse.Content.ReadAsByteArrayAsync());
        Assert.Equal("vidéo été.mp4", reponse.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(1, _serveur.Telecharges);

        // La reprise d'un téléchargement coupé (Range), et elle ne compte pas un téléchargement de plus.
        using var demande = new HttpRequestMessage(HttpMethod.Get, _base + "f/" + f.Id);
        demande.Headers.Range = new RangeHeaderValue(100, 199);
        using var morceau = await _client.SendAsync(demande);
        Assert.Equal(HttpStatusCode.PartialContent, morceau.StatusCode);
        Assert.Equal(File.ReadAllBytes(chemin)[100..200], await morceau.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, _serveur.Telecharges);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(_base + "f/999")).StatusCode);
        _serveur.Retirer(f.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(_base + "f/" + f.Id)).StatusCode);
    }

    [Fact]
    public async Task Tout_part_en_un_zip_sans_doublon_de_nom()
    {
        var a = Ecrire("photo.jpg", 5000);
        Directory.CreateDirectory(Path.Combine(_dossier, "autre"));
        var b = Path.Combine(_dossier, "autre", "photo.jpg");
        File.WriteAllBytes(b, [1, 2, 3]);
        _serveur.Ajouter(a);
        _serveur.Ajouter(b);
        await using var flux = await _client.GetStreamAsync(_base + "tout.zip");
        using var copie = new MemoryStream();
        await flux.CopyToAsync(copie);
        copie.Position = 0;
        using var zip = new ZipArchive(copie);
        Assert.Equal(["photo.jpg", "photo (2).jpg"], zip.Entries.Select(e => e.FullName));
        Assert.Equal(3, zip.Entries[1].Length);
    }

    private static MultipartFormDataContent Envoi(params (string Nom, byte[] Contenu)[] fichiers)
    {
        var contenu = new MultipartFormDataContent();
        foreach (var (nom, octets) in fichiers) contenu.Add(new ByteArrayContent(octets), "fichiers", nom);
        return contenu;
    }

    [Fact]
    public async Task Le_pc_refuse_les_envois_tant_qu_on_ne_les_accepte_pas()
    {
        var r = await _client.PostAsync(_base + "envoi", Envoi(("a.txt", [1])));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.False(Directory.Exists(_serveur.DossierDeReception));
    }

    [Fact]
    public async Task Les_envois_du_telephone_arrivent_sans_rien_ecraser_ni_sortir_du_dossier()
    {
        _serveur.AccepteLesEnvois = true;
        var gros = new byte[3_000_000];
        new Random(1).NextBytes(gros);
        var r = await _client.PostAsync(_base + "envoi", Envoi(("IMG_0001.jpg", gros), ("../../evil.txt", [9]), ("IMG_0001.jpg", [7])));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var recus = _serveur.DossierDeReception;
        Assert.True(File.Exists(Path.Combine(recus, "IMG_0001.jpg")), "Reçus : " + string.Join(" | ", Directory.Exists(recus) ? Directory.GetFiles(recus).Select(Path.GetFileName) : ["(pas de dossier)"]) + " / " + await r.Content.ReadAsStringAsync());
        Assert.Equal(gros, File.ReadAllBytes(Path.Combine(recus, "IMG_0001.jpg")));
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(recus, "IMG_0001 (2).jpg")));
        Assert.True(File.Exists(Path.Combine(recus, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(_dossier, "evil.txt")));
        Assert.Empty(Directory.GetFiles(recus, "*.partiel"));
        Assert.Equal(3, _serveur.Recus);
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        Assert.Equal(["IMG_0001.jpg", "evil.txt", "IMG_0001 (2).jpg"], d.RootElement.GetProperty("recus").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Arreter_coupe_tout_et_redemarrer_change_le_jeton()
    {
        var ancien = _serveur.Jeton;
        var ancienneAdresse = _base;
        await _serveur.Arreter();
        Assert.False(_serveur.EnLigne);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => _client.GetAsync(ancienneAdresse));
        await _serveur.Demarrer(IPAddress.Loopback, 0);
        Assert.NotEqual(ancien, _serveur.Jeton);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(_serveur.AdressePour(IPAddress.Loopback))).StatusCode);
    }

    [Fact]
    public async Task Un_port_deja_pris_est_remplace_par_un_libre()
    {
        var autre = new Serveur(_ => { });
        await autre.Demarrer(IPAddress.Loopback, _serveur.Port);
        Assert.NotEqual(_serveur.Port, autre.Port);
        await autre.DisposeAsync();
    }
}

public class NomsTests
{
    [Theory]
    [InlineData("photo.jpg", "photo.jpg")]
    [InlineData("../../evil.txt", "evil.txt")]
    [InlineData(@"C:\Windows\system.ini", "system.ini")]
    [InlineData("a:b*c?.txt", "a_b_c_.txt")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("com1", "_com1")]
    [InlineData("...", "fichier")]
    [InlineData("", "fichier")]
    [InlineData("nom. ", "nom")]
    public void Un_nom_envoye_devient_un_nom_de_fichier_sur(string envoye, string attendu) =>
        Assert.Equal(attendu, Serveur.NomPropre(envoye));

    [Fact]
    public void Un_nom_trop_long_garde_son_extension()
    {
        var nom = Serveur.NomPropre(new string('a', 300) + ".jpg");
        Assert.Equal(180, nom.Length);
        Assert.EndsWith(".jpg", nom);
    }
}

public class ReseauTests
{
    private static Adresse A(string nom, string ip, bool passerelle, bool sansFil = false) => new(nom, IPAddress.Parse(ip), passerelle, sansFil);

    [Fact]
    public void Le_wifi_de_la_maison_passe_avant_tailscale_et_les_cartes_virtuelles()
    {
        var classees = Reseau.Classer([
            A("vEthernet (WSL)", "172.20.0.1", false),
            A("Tailscale", "100.120.34.54", false),
            A("Ethernet", "192.168.1.20", true),
            A("Wi-Fi", "192.168.1.40", true, sansFil: true),
            A("Ethernet 2", "169.254.10.3", false),
        ]);
        Assert.Equal(["192.168.1.40", "192.168.1.20", "100.120.34.54", "172.20.0.1"], classees.Select(a => a.Ip.ToString()));
        Assert.True(classees[2].Tailscale);
        Assert.Equal("Tailscale · 100.120.34.54", classees[2].ToString());
    }

    [Fact]
    public void Ce_pc_a_au_moins_une_adresse() => Assert.NotEmpty(Reseau.Adresses());
}

public class QrTests
{
    [Fact]
    public void Le_qr_code_est_une_image_png()
    {
        var png = Qr.Png("http://192.168.1.40:4747/abcdefghijkmnpqr/");
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, png[..4]);
        Assert.True(png.Length > 200);
    }
}

public class TaillesTests
{
    [Theory]
    [InlineData(100, "1 Ko")]
    [InlineData(870_000, "850 Ko")]
    [InlineData(4_404_019, "4,2 Mo")]
    [InlineData(38_797_312, "37 Mo")]
    [InlineData(1_395_864_371, "1,3 Go")]
    public void Une_taille_se_dit_comme_sur_la_page_du_telephone(long octets, string attendu) =>
        Assert.Equal(attendu, Tailles.Texte(octets));
}
