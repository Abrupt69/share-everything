using QRCoder;

namespace ShareEverything;

/// <summary>Le QR code d'une adresse, en PNG noir sur blanc (les téléphones lisent mal un QR code inversé).</summary>
public static class Qr
{
    public static byte[] Png(string texte, int pixelsParModule = 10)
    {
        using var generateur = new QRCodeGenerator();
        using var donnees = generateur.CreateQrCode(texte, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(donnees).GetGraphic(pixelsParModule);
    }
}
