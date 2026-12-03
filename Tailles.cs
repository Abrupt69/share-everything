namespace ShareEverything;

/// <summary>Une taille de fichier dite comme on la lit : « 850 Ko », « 4,2 Mo », « 37 Mo », « 1,3 Go ». La même règle que la page du téléphone.</summary>
public static class Tailles
{
    public static string Texte(long octets) => octets switch
    {
        >= 1L << 30 => $"{octets / (double)(1L << 30):0.0} Go".Replace('.', ','),
        >= 10L << 20 => $"{Math.Round(octets / (double)(1L << 20)):0} Mo",
        >= 1L << 20 => $"{octets / (double)(1L << 20):0.0} Mo".Replace('.', ','),
        _ => $"{Math.Max(1, Math.Round(octets / 1024.0)):0} Ko",
    };
}
