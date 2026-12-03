using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ShareEverything;

/// <summary>Une adresse de ce PC que le téléphone peut joindre.</summary>
/// <param name="Passerelle">L'interface mène à une box : c'est le réseau de la maison ou du bureau.</param>
public sealed record Adresse(string Nom, IPAddress Ip, bool Passerelle, bool SansFil)
{
    /// <summary>Tailscale donne des adresses en 100.64.0.0/10 : joignables de partout, par les appareils du compte.</summary>
    public bool Tailscale
    {
        get
        {
            var o = Ip.GetAddressBytes();
            return o.Length == 4 && o[0] == 100 && o[1] >= 64 && o[1] <= 127;
        }
    }

    public override string ToString() => $"{(Tailscale ? "Tailscale" : Nom)} · {Ip}";
}

/// <summary>Les adresses IPv4 de ce PC, la plus probable d'abord.</summary>
public static class Reseau
{
    public static List<Adresse> Adresses()
    {
        var liste = new List<Adresse>();
        foreach (var carte in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (carte.OperationalStatus != OperationalStatus.Up) continue;
            if (carte.NetworkInterfaceType is NetworkInterfaceType.Loopback) continue;
            IPInterfaceProperties proprietes;
            try { proprietes = carte.GetIPProperties(); }
            catch (NetworkInformationException) { continue; }
            var passerelle = proprietes.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var u in proprietes.UnicastAddresses)
            {
                if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                liste.Add(new Adresse(carte.Name, u.Address, passerelle, carte.NetworkInterfaceType == NetworkInterfaceType.Wireless80211));
            }
        }
        return Classer(liste);
    }

    /// <summary>
    /// D'abord les réseaux qui mènent à une box (le Wi-Fi avant le câble), puis Tailscale, puis le reste (cartes
    /// virtuelles de Hyper-V, de Docker…). Les adresses automatiques 169.254 ne mènent nulle part : écartées.
    /// </summary>
    public static List<Adresse> Classer(IEnumerable<Adresse> adresses) => adresses
        .Where(a => !IPAddress.IsLoopback(a.Ip) && !a.Ip.ToString().StartsWith("169.254.", StringComparison.Ordinal))
        .OrderBy(a => a.Passerelle && !a.Tailscale ? 0 : a.Tailscale ? 1 : 2)
        .ThenBy(a => a.SansFil ? 0 : 1)
        .ThenBy(a => a.Nom, StringComparer.OrdinalIgnoreCase)
        .ToList();
}
