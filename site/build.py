"""Crée les pages française et anglaise du site à partir de page.html.
Dans page.html, le texte est en français et l'anglais est à côté : data-en="..." pour le texte, data-en-alt="..." pour un attribut.
Lancer : python site/build.py"""
import json
import re
from pathlib import Path

SITE = "https://k-l-n-e.github.io/"  # adresse du site, à changer ici seulement
EXE = "https://github.com/K-L-N-E/RegistaFM-a-Free-Football-Manager-2027-Editor/releases/download/v1.0-beta/RegistaFM.exe"  # à changer à chaque nouvelle version
HERE = Path(__file__).parent
OUT = HERE / "public"

PAGES = {
    "fr": dict(file="index.html", path="", base="", other="en/index.html", locale="fr_FR",
               title="RegistaFM, éditeur gratuit pour Football Manager 27 (FM27)",
               desc="Modifie tes joueurs, tes contrats et tes clubs pendant que Football Manager 27 tourne. Éditeur FM27 gratuit et open source, pour Windows.",
               sharealt="RegistaFM : modifie ta partie de FM27 pendant qu’elle tourne"),
    "en": dict(file="en/index.html", path="en/", base="../", other="../index.html", locale="en_GB",
               title="RegistaFM, free editor for Football Manager 27 (FM27)",
               desc="Edit your players, contracts and clubs while Football Manager 27 is running. Free, open-source FM27 editor for Windows.",
               sharealt="RegistaFM: edit your FM27 save while it’s running"),
}


def translate(html, lang):
    def attrs(m):
        tag = m[0]
        for name, value in re.findall(r' data-en-([\w-]+)="([^"]*)"', tag):
            tag = tag.replace(f' data-en-{name}="{value}"', "")
            if lang == "en":
                tag = re.sub(rf'(?<= ){name}="[^"]*"', lambda _: f'{name}="{value}"', tag, count=1)
        return tag

    html = re.sub(r"<[^<>]* data-en-[^<>]*(?:\"[^\"]*\"[^<>]*)*>", attrs, html)
    return re.sub(r'<(\w+)([^<>]*?) data-en="([^"]*)"([^<>]*)>(.*?)</\1>',
                  lambda m: f"<{m[1]}{m[2]}{m[4]}>{m[3] if lang == 'en' else m[5]}</{m[1]}>", html, flags=re.S)


for lang, page in PAGES.items():
    values = dict(page, lang=lang, site=SITE, exe=EXE, url=SITE + page["path"])
    values["jsonld"] = json.dumps({
        "@context": "https://schema.org", "@type": "SoftwareApplication", "name": "RegistaFM",
        "description": page["desc"], "url": values["url"], "inLanguage": lang,
        "applicationCategory": "UtilitiesApplication", "operatingSystem": "Windows", "softwareVersion": "1.0 beta",
        "offers": {"@type": "Offer", "price": "0", "priceCurrency": "EUR"},
        "author": {"@type": "Person", "name": "K-L-N", "url": "https://x.com/03Thekilleur"},
    }, ensure_ascii=False)
    html = translate((HERE / "page.html").read_text(encoding="utf-8"), lang)
    html = re.sub(r"\{\{(\w+)\}\}", lambda m: values[m[1]], html)
    assert "data-en" not in html and "{{" not in html, f"traduction incomplète : {lang}"
    for link in re.findall(r'(?:src|href)="((?!https?:|#)[^"]+)"', html):
        assert ((OUT / page["file"]).parent / link).exists() or link == page["other"], f"fichier manquant : {link}"
    (OUT / page["file"]).write_text(html, encoding="utf-8", newline="\n")

urls = "".join(f"  <url><loc>{SITE}{p['path']}</loc></url>\n" for p in PAGES.values())
(OUT / "sitemap.xml").write_text(f'<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n{urls}</urlset>\n', encoding="utf-8", newline="\n")
(OUT / "robots.txt").write_text(f"User-agent: *\nAllow: /\n\nSitemap: {SITE}sitemap.xml\n", encoding="utf-8", newline="\n")
print("Pages créées dans", OUT)
