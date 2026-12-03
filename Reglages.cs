using System.IO;

namespace ShareEverything;

/// <summary>Les choix de la fenêtre, gardés d'une fois sur l'autre dans un petit fichier « clé=valeur » du profil.</summary>
public sealed class Reglages(string fichier)
{
    private readonly Dictionary<string, string> _valeurs = Lire(fichier);

    private static Dictionary<string, string> Lire(string fichier)
    {
        var valeurs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var ligne in File.ReadAllLines(fichier))
            {
                var i = ligne.IndexOf('=');
                if (i > 0) valeurs[ligne[..i].Trim()] = ligne[(i + 1)..].Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return valeurs;
    }

    public string Texte(string cle, string defaut) => _valeurs.TryGetValue(cle, out var v) && v.Length > 0 ? v : defaut;

    public void Mettre(string cle, string valeur) => _valeurs[cle] = valeur;

    public void Enregistrer()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
            File.WriteAllLines(fichier, _valeurs.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
