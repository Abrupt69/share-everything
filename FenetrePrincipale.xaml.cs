using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ShareEverything;

/// <summary>Une ligne de la liste « À partager ».</summary>
public sealed record Ligne(string Id, string Nom, string Chemin, string Taille);

/// <summary>
/// La fenêtre : ce qu'on partage, si le téléphone peut envoyer, par quelle adresse, et le bouton Partager. Le serveur ne
/// s'ouvre que sur ce bouton, jamais tout seul, et se ferme avec la fenêtre.
/// </summary>
public partial class FenetrePrincipale : Window
{
    private const int PortHabituel = 4747;

    private readonly Reglages _reglages = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Share Everything", "reglages.txt"));
    private readonly Serveur _serveur;
    private readonly ObservableCollection<Ligne> _lignes = [];
    private bool _fermetureEnCours;

    public FenetrePrincipale()
    {
        _serveur = new Serveur(l => Dispatcher.BeginInvoke(() => Ecrire(l)));
        _serveur.Changement += () => Dispatcher.BeginInvoke(MontrerLesCompteurs);
        InitializeComponent();

        LogoPlaque.Source = Logo.Charger("icone.ico", 24);
        var version = typeof(FenetrePrincipale).Assembly.GetName().Version;
        TexteVersion.Text = version is null ? "" : $"v{version.Major}.{version.Minor}";
        Liste.ItemsSource = _lignes;

        var telechargements = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        _serveur.DossierDeReception = _reglages.Texte("dossier", Path.Combine(telechargements, "Share Everything"));
        TexteDossier.Text = _serveur.DossierDeReception;
        if (_reglages.Texte("reception", "oui") == "non") ChoixRefuser.IsChecked = true;
        _serveur.AccepteLesEnvois = ChoixAccepter.IsChecked == true;

        var adresses = Reseau.Adresses();
        ListeAdresses.ItemsSource = adresses;
        var retenue = _reglages.Texte("adresse", "");
        ListeAdresses.SelectedItem = adresses.FirstOrDefault(a => a.Ip.ToString() == retenue) ?? adresses.FirstOrDefault();
        if (adresses.Count == 0)
        {
            TexteEtat.Text = "Ce PC n'est relié à aucun réseau : branche-le sur le Wi-Fi ou la box.";
            BoutonPartager.IsEnabled = false;
        }

        // Les fichiers passés à l'exe (glissés sur son icône, ou envoyés par Everything).
        AjouterDesChemins(Environment.GetCommandLineArgs().Skip(1));
        MontrerLaListe();
        MontrerLesCompteurs();
    }

    // ---- La liste à partager ----

    private void AjouterDesChemins(IEnumerable<string> chemins)
    {
        var avant = _lignes.Count;
        foreach (var chemin in chemins)
        {
            if (Directory.Exists(chemin))
            {
                // Un dossier : tous ses fichiers, sous-dossiers compris.
                IEnumerable<string> contenu;
                try { contenu = Directory.EnumerateFiles(chemin, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Ecrire($"Dossier illisible : {chemin}"); continue; }
                foreach (var f in contenu) AjouterUnFichier(f);
            }
            else AjouterUnFichier(chemin);
        }
        if (_lignes.Count > avant) Ecrire($"{_lignes.Count - avant} fichier{(_lignes.Count - avant > 1 ? "s" : "")} ajouté{(_lignes.Count - avant > 1 ? "s" : "")} au partage.");
        MontrerLaListe();
    }

    private void AjouterUnFichier(string chemin)
    {
        if (_serveur.Ajouter(chemin) is not { } f || _lignes.Any(l => l.Id == f.Id)) return;
        _lignes.Add(new Ligne(f.Id, f.Nom, f.Chemin, Tailles.Texte(f.Taille)));
    }

    private void MontrerLaListe()
    {
        var vide = _lignes.Count == 0;
        ZoneVide.Visibility = vide ? Visibility.Visible : Visibility.Collapsed;
        ZoneListe.Visibility = vide ? Visibility.Collapsed : Visibility.Visible;
        BoutonVider.IsEnabled = !vide;
    }

    private void SurvolerAvecUnDepot(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void RecevoirUnDepot(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] chemins) AjouterDesChemins(chemins);
        e.Handled = true;
    }

    private void ChoisirDesFichiers(object sender, RoutedEventArgs e)
    {
        var choix = new OpenFileDialog { Multiselect = true, Title = "Fichiers à partager avec le téléphone" };
        if (choix.ShowDialog(this) == true) AjouterDesChemins(choix.FileNames);
    }

    private void RetirerUnFichier(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string id) return;
        _serveur.Retirer(id);
        if (_lignes.FirstOrDefault(l => l.Id == id) is { } ligne) _lignes.Remove(ligne);
        MontrerLaListe();
    }

    private void ViderLaListe(object sender, RoutedEventArgs e)
    {
        _serveur.Vider();
        _lignes.Clear();
        MontrerLaListe();
    }

    // ---- La réception ----

    private void ChangerLaReception(object sender, RoutedEventArgs e)
    {
        if (_serveur is null) return;   // pendant InitializeComponent
        _serveur.AccepteLesEnvois = ChoixAccepter.IsChecked == true;
        _reglages.Mettre("reception", _serveur.AccepteLesEnvois ? "oui" : "non");
    }

    private void ChoisirLeDossier(object sender, RoutedEventArgs e)
    {
        var choix = new OpenFolderDialog { Title = "Où ranger ce que le téléphone envoie", InitialDirectory = DossierExistant(_serveur.DossierDeReception) };
        if (choix.ShowDialog(this) != true) return;
        _serveur.DossierDeReception = TexteDossier.Text = choix.FolderName;
        _reglages.Mettre("dossier", choix.FolderName);
    }

    private static string DossierExistant(string dossier)
    {
        for (var d = dossier; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
            if (Directory.Exists(d)) return d;
        return "";
    }

    private void OuvrirLaReception(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_serveur.DossierDeReception);
        using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_serveur.DossierDeReception}\"") { UseShellExecute = true });
    }

    // ---- Le partage ----

    private async void PartagerOuArreter(object sender, RoutedEventArgs e)
    {
        BoutonPartager.IsEnabled = false;
        try
        {
            if (_serveur.EnLigne)
            {
                await _serveur.Arreter();
                Ecrire("Partage arrêté.");
            }
            else
            {
                // Toutes les cartes réseau : le Wi-Fi comme Tailscale. Windows demande la première fois l'accord du pare-feu.
                await _serveur.Demarrer(IPAddress.Any, PortHabituel);
                Ecrire($"Partage ouvert sur le port {_serveur.Port}.");
            }
        }
        catch (Exception ex)
        {
            TexteEtat.Text = "Le partage n'a pas pu s'ouvrir : " + ex.Message;
            Ecrire(TexteEtat.Text);
            Journal.Visibility = Visibility.Visible;
        }
        finally
        {
            BoutonPartager.IsEnabled = true;
            MontrerLePartage();
        }
    }

    private void ChangerDAdresse(object sender, SelectionChangedEventArgs e)
    {
        if (ListeAdresses.SelectedItem is Adresse a) _reglages.Mettre("adresse", a.Ip.ToString());
        if (TexteEtat is not null) MontrerLePartage();
    }

    private void MontrerLePartage()
    {
        var adresse = ListeAdresses.SelectedItem as Adresse;
        TexteAide.Text = adresse?.Tailscale == true
            ? "Le téléphone doit avoir l'appli Tailscale allumée, avec le même compte que ce PC. Ça marche alors de partout, même en 4G."
            : "Le téléphone doit être sur le même Wi-Fi que le PC. Il scanne le QR code avec son appareil photo, et une page s'ouvre : rien à installer.";

        if (!_serveur.EnLigne || adresse is null)
        {
            BoutonPartager.Content = "_Partager";
            CadreQr.Visibility = TexteAdresse.Visibility = BoutonCopier.Visibility = Visibility.Collapsed;
            TexteSansQr.Visibility = Visibility.Visible;
            if (BoutonPartager.IsEnabled) TexteEtat.Text = _serveur.Telecharges + _serveur.Recus > 0 ? "Partage arrêté" : "Prêt";
            return;
        }

        var url = _serveur.AdressePour(adresse.Ip);
        ImageQr.Source = Image(Qr.Png(url));
        TexteAdresse.Text = url;
        CadreQr.Visibility = TexteAdresse.Visibility = BoutonCopier.Visibility = Visibility.Visible;
        TexteSansQr.Visibility = Visibility.Collapsed;
        BoutonPartager.Content = "_Arrêter le partage";
        TexteEtat.Text = "En ligne : scanne le QR code avec le téléphone";
    }

    private static BitmapImage Image(byte[] png)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void CopierLAdresse(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(TexteAdresse.Text); Ecrire("Adresse copiée."); }
        catch (System.Runtime.InteropServices.ExternalException) { Ecrire("Le presse-papiers est occupé, réessaie."); }
    }

    private void MontrerLesCompteurs()
    {
        TexteCompteurs.Text = _serveur.Telecharges + _serveur.Recus == 0 ? ""
            : $"{_serveur.Telecharges} parti{(_serveur.Telecharges > 1 ? "s" : "")} · {_serveur.Recus} reçu{(_serveur.Recus > 1 ? "s" : "")}";
    }

    // ---- Journal et fermeture ----

    private void Ecrire(string ligne)
    {
        Journal.AppendText($"{DateTime.Now:HH:mm:ss}  {ligne}\n");
        Journal.ScrollToEnd();
    }

    private void BasculerLeJournal(object sender, RoutedEventArgs e) =>
        Journal.Visibility = Journal.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private async void FermerProprement(object? sender, CancelEventArgs e)
    {
        _reglages.Enregistrer();
        if (!_serveur.EnLigne || _fermetureEnCours) return;
        // On ferme d'abord le serveur (deux secondes au plus), puis la fenêtre.
        e.Cancel = true;
        _fermetureEnCours = true;
        await _serveur.Arreter();
        Close();
    }
}
