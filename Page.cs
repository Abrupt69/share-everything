using System.Net;

namespace ShareEverything;

/// <summary>
/// La page que le téléphone ouvre. Une seule page, sans rien à charger d'ailleurs : la liste des fichiers du PC (relue
/// toutes les trois secondes), et, si le PC l'accepte, de quoi lui envoyer des fichiers. Les couleurs de la famille :
/// graphite, un seul ambre.
/// </summary>
public static class Page
{
    public static string Html(string nomDuPc) => Modele.Replace("{{PC}}", WebUtility.HtmlEncode(nomDuPc));

    private const string Modele = """
<!doctype html>
<html lang="fr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex">
<title>Share Everything · {{PC}}</title>
<style>
  :root { color-scheme: dark; --fond:#141414; --champ:#1B1B1B; --filet:#2E2E2E; --texte:#EDEDED; --doux:#A3A3A3; --etiquette:#8A8A8A; --ambre:#FFB000; --ok:#5FD38D; --alerte:#FF6B5E; }
  * { box-sizing: border-box; }
  body { margin:0; background:var(--fond); color:var(--texte); font:16px/1.4 "Segoe UI", system-ui, -apple-system, Roboto, sans-serif; }
  main { max-width:640px; margin:0 auto; padding:16px; }
  header { display:flex; align-items:center; gap:12px; padding:8px 0 16px; border-bottom:1px solid var(--filet); }
  header svg { flex:none; }
  h1 { font-size:15px; letter-spacing:.06em; margin:0; font-weight:600; }
  header p { margin:2px 0 0; color:var(--doux); font-size:13px; }
  h2 { font-size:12px; letter-spacing:.08em; color:var(--etiquette); margin:24px 0 8px; font-weight:600; }
  ul { list-style:none; margin:0; padding:0; }
  li a { display:flex; align-items:center; gap:12px; padding:14px 12px; border-bottom:1px solid var(--filet); color:var(--texte); text-decoration:none; }
  li a:active { background:var(--champ); }
  .nom { flex:1; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  .taille { color:var(--doux); font-variant-numeric:tabular-nums; font-size:14px; }
  .fleche { color:var(--ambre); font-size:20px; line-height:1; }
  .vide { color:var(--doux); padding:14px 0; }
  .bouton { display:block; width:100%; margin-top:16px; padding:14px; border:0; border-radius:2px; background:var(--ambre); color:var(--fond); font:600 16px "Segoe UI", system-ui, sans-serif; text-align:center; text-decoration:none; }
  .bouton.discret { background:transparent; color:var(--texte); border:1px solid #767676; }
  .barre { height:8px; background:var(--filet); margin-top:12px; display:none; }
  .barre div { height:100%; width:0; background:var(--ambre); }
  #etat { color:var(--doux); font-size:14px; margin-top:8px; min-height:1.4em; }
  #etat.ok { color:var(--ok); } #etat.erreur { color:var(--alerte); }
  footer { color:var(--etiquette); font-size:12px; margin-top:32px; }
</style>
</head>
<body>
<main>
  <header>
    <svg width="32" height="32" viewBox="0 0 64 64" aria-hidden="true"><rect width="64" height="64" rx="3" fill="#141414" stroke="#3A3A3A"/><path d="M56 8 8 30l17 7z" fill="#fff"/><path d="M56 8 25 37l7 19z" fill="#FFB000"/></svg>
    <div><h1>SHARE EVERYTHING</h1><p>Partagé par {{PC}}</p></div>
  </header>

  <h2>À PRENDRE</h2>
  <ul id="liste"><li class="vide">Chargement…</li></ul>
  <a id="tout" class="bouton" href="tout.zip" style="display:none">Tout télécharger (ZIP)</a>

  <section id="envoi" style="display:none">
    <h2>ENVOYER AU PC</h2>
    <input id="choix" type="file" multiple hidden>
    <button class="bouton discret" onclick="document.getElementById('choix').click()">Choisir des photos ou des fichiers…</button>
    <div class="barre" id="barre"><div></div></div>
    <div id="etat"></div>
  </section>

  <footer>Les fichiers passent directement du PC au téléphone, sur le réseau de la maison. Rien ne part sur Internet.</footer>
</main>
<script>
  const liste = document.getElementById('liste');
  let dernier = '';
  function taille(o) {
    if (o >= 1073741824) return (o / 1073741824).toFixed(1).replace('.', ',') + ' Go';
    if (o >= 10485760) return Math.round(o / 1048576) + ' Mo';
    if (o >= 1048576) return (o / 1048576).toFixed(1).replace('.', ',') + ' Mo';
    return Math.max(1, Math.round(o / 1024)) + ' Ko';
  }
  async function relire() {
    try {
      const r = await fetch('liste', { cache: 'no-store' });
      if (!r.ok) throw new Error();
      const d = await r.json();
      document.getElementById('envoi').style.display = d.envois ? '' : 'none';
      const cle = JSON.stringify(d.fichiers);
      if (cle === dernier) return;
      dernier = cle;
      liste.replaceChildren();
      if (d.fichiers.length === 0) {
        const li = document.createElement('li'); li.className = 'vide';
        li.textContent = 'Rien pour l’instant. Les fichiers glissés dans Share Everything apparaîtront ici.';
        liste.append(li);
      }
      for (const f of d.fichiers) {
        const li = document.createElement('li');
        const a = document.createElement('a'); a.href = 'f/' + encodeURIComponent(f.id); a.download = f.nom;
        const n = document.createElement('span'); n.className = 'nom'; n.textContent = f.nom;
        const t = document.createElement('span'); t.className = 'taille'; t.textContent = taille(f.taille);
        const fl = document.createElement('span'); fl.className = 'fleche'; fl.textContent = '↓';
        a.append(n, t, fl); li.append(a); liste.append(li);
      }
      document.getElementById('tout').style.display = d.fichiers.length > 1 ? '' : 'none';
    } catch {
      dernier = '';
      liste.innerHTML = '<li class="vide">Le PC ne répond plus : le partage est peut-être arrêté.</li>';
    }
  }
  relire(); setInterval(relire, 3000);

  document.getElementById('choix').addEventListener('change', e => {
    const fichiers = [...e.target.files];
    if (fichiers.length === 0) return;
    const donnees = new FormData();
    for (const f of fichiers) donnees.append('fichiers', f, f.name);
    const etat = document.getElementById('etat'), barre = document.getElementById('barre');
    etat.className = ''; etat.textContent = 'Envoi de ' + fichiers.length + ' fichier' + (fichiers.length > 1 ? 's' : '') + '…';
    barre.style.display = 'block'; barre.firstElementChild.style.width = '0';
    const x = new XMLHttpRequest();
    x.open('POST', 'envoi');
    x.upload.onprogress = p => { if (p.lengthComputable) barre.firstElementChild.style.width = (100 * p.loaded / p.total) + '%'; };
    x.onload = () => {
      barre.style.display = 'none';
      if (x.status === 200) { etat.className = 'ok'; etat.textContent = '✓ Arrivé sur le PC : ' + JSON.parse(x.responseText).recus.join(', '); }
      else if (x.status === 403) { etat.className = 'erreur'; etat.textContent = 'Le PC n’accepte plus les envois.'; }
      else { etat.className = 'erreur'; etat.textContent = 'L’envoi a échoué.'; }
      e.target.value = '';
    };
    x.onerror = () => { barre.style.display = 'none'; etat.className = 'erreur'; etat.textContent = 'L’envoi a été coupé.'; e.target.value = ''; };
    x.send(donnees);
  });
</script>
</body>
</html>
""";
}
