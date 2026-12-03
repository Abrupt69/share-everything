# Share Everything

Le passe-plat de la famille Everything : **on glisse des fichiers dans la fenêtre, le téléphone scanne un QR code et
les télécharge.** Dans l'autre sens, le téléphone peut aussi envoyer ses photos au PC. Rien à installer sur le
téléphone (une page s'ouvre dans son navigateur), aucun câble, aucun compte, et rien ne passe par Internet.
Un seul `.exe` (Windows 10 et 11), sans installation : .NET et son serveur web voyagent dedans.
© Dorian BOYER. Créé le 03/12/2026 dans l'atelier d'applis.

![La fenêtre](captures/fenetre.png)

## S'en servir

**Télécharger l'exe** : page [Releases](https://github.com/Abrupt69/share-everything/releases/latest), fichier
`ShareEverything.exe`. On le lance, c'est tout (rien à installer, rien à compiler).

1. **À partager** : on glisse des fichiers ou des dossiers dans la fenêtre (ou **Ajouter des fichiers…**). Toutes
   tailles, même plusieurs Go. On peut aussi glisser des fichiers sur l'icône de l'exe.
2. **Réception** : **Accepter** si le téléphone doit pouvoir envoyer au PC. Ce qu'il envoie arrive dans
   `Téléchargements\Share Everything` (**Changer…** pour un autre dossier). Rien n'est jamais écrasé : un deuxième
   `IMG_0001.jpg` devient `IMG_0001 (2).jpg`.
3. **Réseau** : le Wi-Fi de la maison est choisi tout seul. Les autres adresses du PC sont dans la liste.
4. **Partager.** Le QR code apparaît : on le vise avec l'appareil photo du téléphone, et la page s'ouvre. Un fichier
   se télécharge d'un toucher, ou tout d'un coup en ZIP. La page suit la liste du PC : un fichier glissé pendant le
   partage y apparaît trois secondes plus tard.
5. **Arrêter le partage** (ou fermer la fenêtre) coupe tout : l'ancienne adresse ne répond plus.

**La seule condition : le téléphone et le PC sur le même réseau**, c'est-à-dire la même box (le PC peut être en câble,
le téléphone en Wi-Fi). Trois pièges :

- **En 4G ou 5G, le téléphone ne voit pas le PC.** Il faut le Wi-Fi.
- **Le Wi-Fi « invité »** d'une box isole souvent les appareils les uns des autres : il faut le Wi-Fi principal.
- **Au premier partage, Windows demande** si Share Everything peut utiliser le réseau : cocher **Réseaux privés** et
  **Autoriser**. Si le Wi-Fi est réglé en « Public » dans Windows, le passer en « Privé ».

**De partout, avec Tailscale.** Si le PC et le téléphone ont l'appli Tailscale avec le même compte, on choisit
l'adresse « Tailscale » dans la liste Réseau, et le partage marche de n'importe où, même en 4G.

## Pour le développeur

```powershell
dotnet test tests                       # 28 tests, dont un vrai serveur interrogé sur 127.0.0.1
..\..\outils\construire.ps1 . -Nom ShareEverything -Version 1.0.0   # l'exe dans ..\..\sorties\ShareEverything\app
pwsh -File creer-icone.ps1 [-Apercu apercu.png]                     # redessine icone.ico (avion en papier)
```

| Fichier | Rôle |
|---|---|
| `Serveur.cs` | Le serveur web (Kestrel) : la page, la liste, les téléchargements (reprise possible), le ZIP, la réception, et les noms de fichiers rendus sûrs. |
| `Page.cs` | La page du téléphone, d'un seul tenant (HTML, style et script), sans rien à charger d'ailleurs. |
| `Reseau.cs` | Les adresses du PC, classées : le Wi-Fi ou le câble de la box d'abord, Tailscale ensuite, les cartes virtuelles à la fin. |
| `Qr.cs` | Le QR code de l'adresse (QRCoder). |
| `FenetrePrincipale.xaml(.cs)` | La fenêtre. |

### Comment ça marche, et pourquoi (décisions du 03/12/2026)

- **Un petit serveur web dans l'appli, ouvert seulement sur le bouton Partager.** C'est ce qui permet de n'installer
  rien sur le téléphone : son navigateur suffit. Le serveur est Kestrel, celui de .NET, embarqué dans l'exe ; il écoute
  sur toutes les cartes réseau (le Wi-Fi comme Tailscale), sur le port 4747, ou un autre s'il est pris.
- **Un jeton secret dans l'adresse.** Chaque partage tire 16 lettres et chiffres au hasard (95 bits, sans 0, O, 1, l ni
  I pour qu'on puisse la recopier à la main) : `http://192.168.1.40:4747/jeton/`. Sans le jeton, le serveur répond
  « introuvable » à tout. Un voisin sur le même Wi-Fi ne peut ni deviner l'adresse ni lister les fichiers, et l'adresse
  meurt à l'arrêt du partage.
- **Rien ne sort de la liste.** Le téléphone ne demande que des numéros de la liste, jamais des chemins : aucun autre
  fichier du PC n'est joignable. Ce qu'il envoie est nettoyé (chemin retiré, caractères interdits, noms réservés de
  Windows comme `CON`), écrit d'abord en `.partiel` puis renommé : un envoi coupé ne laisse pas de fichier tronqué.
- **Pas de HTTPS.** Un certificat sur une adresse de la maison ferait afficher un avertissement effrayant au
  téléphone. Le trafic reste dans la maison, et le jeton suffit à fermer la porte. Avec Tailscale, le trajet est
  chiffré de toute façon.
- **Les gros fichiers en flux.** Rien n'est chargé en mémoire : les téléchargements sont servis par morceaux (et peuvent
  reprendre où ils ont été coupés), le ZIP s'écrit au fil de l'envoi sans recompresser (photos et vidéos sont déjà
  compressées), et les envois du téléphone vont droit sur le disque.
- **Les essais n'ouvrent que 127.0.0.1**, pour ne jamais faire poser la question du pare-feu pendant les tests.
- **Le logo**, choisi par Dorian : un avion en papier, l'aile blanche et le pli ambre.

## Licence

Le code de Share Everything est sous **licence MIT** (voir `LICENSE`), libre et open source.

## Licences des bibliothèques embarquées

.NET et ASP.NET Core (MIT), QRCoder (MIT).
