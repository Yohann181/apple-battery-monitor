<p align="center"><img src="docs/images/icone-app.png" width="96" alt=""></p>

<h1 align="center">Apple Battery Monitor</h1>

<p align="center">La batterie de votre Magic Trackpad, toujours visible dans la barre des tâches Windows — et dans la barre des menus du Mac.</p>

<p align="center"><img src="docs/images/fenetre-clair-sombre.jpg" width="640" alt="Fenêtre de détails en thème clair et en thème sombre"></p>

---

Sous Windows, le niveau de batterie du Magic Trackpad n'apparaît nulle part avec les pilotes
d'origine. Apple Battery Monitor le demande directement au trackpad, l'affiche en permanence dans
la zone de notification et vous prévient avant qu'il ne s'éteigne — comme le fait macOS.

> **État du projet — version 1.0.0, à valider sur matériel réel.** Le développement s'est fait
> sans Magic Trackpad ni PC Windows à disposition. La méthode de lecture est confirmée par
> plusieurs mesures publiées sous Windows 11 (voir [docs/RESEARCH.md](docs/RESEARCH.md)), et toute
> la logique est couverte par 155 tests automatisés, mais l'application elle-même n'a encore
> jamais tourné sur un vrai PC. La liste de vérification est dans [docs/TESTING.md](docs/TESTING.md).

> **Version Mac** : une application native pour la barre des menus (SwiftUI, 16 Mo de mémoire),
> dans le dossier [`macos/`](macos/README.md).

## Sommaire

- [Fonctionnalités](#fonctionnalités)
- [Compatibilité](#compatibilité)
- [Installation](#installation)
- [Utilisation](#utilisation)
- [Comment ça marche](#comment-ça-marche)
- [Dépannage](#dépannage)
- [Désinstallation](#désinstallation)
- [Compiler depuis les sources](#compiler-depuis-les-sources)
- [Limitations connues](#limitations-connues)
- [Documentation](#documentation)
- [Licence](#licence)

## Fonctionnalités

**Niveau de batterie fiable**
- Lecture directe auprès du trackpad (rapport HID `0x90`), sans pilote supplémentaire ni droits administrateur.
- Mesure toutes les minutes (30 s à 5 min au choix), immédiatement à la connexion et à l'ouverture de la fenêtre.
- **Jamais de valeur inventée ni périmée présentée comme actuelle** : une mesure ancienne est grisée et datée ; un trackpad déconnecté affiche « dernière valeur connue, il y a 2 h ».
- Indique la charge (câble branché) quand le trackpad le signale.
- Déconnexions, reconnexions, mise en veille du PC et Bluetooth désactivé sont détectés par les événements de Windows, sans interrogation inutile.

**Icône dans la zone de notification**
- Batterie dessinée au pixel près à toutes les échelles d'affichage (100 % à 200 %+), adaptée au thème clair ou sombre de la barre des tâches.
- Quatre états visuels : niveau normal, faible (orange), critique (rouge), en charge (éclair), plus un état « inconnu » sans niveau.
- Au survol : nom, pourcentage et âge de la mesure. Clic : fenêtre de détails. Clic droit : menu.
- Style « Pourcentage » au choix (le nombre à la place de la batterie).

<p align="center"><img src="docs/images/icones-barre-sombre.png" width="640" alt="Icônes à 16, 20, 24 et 32 px"></p>

**Notifications intelligentes**
- Notifications Windows natives à **20 %** (faible), **10 %** (très faible) et **5 %** (critique, reste à l'écran) — seuils réglables et désactivables.
- Une seule notification par seuil : rien ne se répète tant que la batterie n'a pas été rechargée (marge de 3 points contre les oscillations, mémoire conservée après un redémarrage).
- Si plusieurs seuils sont franchis d'un coup, seule l'alerte la plus grave s'affiche.
- Aucune alerte pendant la charge, ni à partir d'une mesure ancienne ou incertaine.

**Fenêtre de détails** soignée, inspirée de macOS : illustration du trackpad, état de connexion
Bluetooth, jauge animée, âge de la mesure, page de réglages (notifications, démarrage, thème,
fréquence de mesure, icône). Thème clair, sombre ou celui du système.

<p align="center"><img src="docs/images/reglages.jpg" width="640" alt="Page de réglages"></p>

**Discrète** : démarrage automatique avec Windows, aucune fenêtre au démarrage, un seul thread de
travail endormi entre deux mesures. La fenêtre de détails (WebView2) n'est chargée que lorsqu'elle
est ouverte et libérée deux minutes après sa fermeture.

## Compatibilité

| Appareil | Identifiant | État |
|---|---|---|
| Magic Trackpad (USB‑C, 2024) | `0324` | **Visé.** Lecture confirmée sous Windows 11 par une mesure publiée. |
| Magic Trackpad 2 (Lightning) | `0265` | **Visé.** Lecture confirmée sous Windows 11 par un projet tiers testé sur ce modèle. |
| Magic Mouse, Magic Keyboard | divers | **Expérimental**, masqué par défaut (Réglages › Appareils). Même protocole d'après le noyau Linux ; non vérifié. |
| Magic Trackpad 1 (piles AA) | `030E` | Non pris en charge : il n'expose pas ce rapport. |

- **Windows 10** (version 1809 ou ultérieure) et **Windows 11**, x64 et ARM64.
- Connexion **Bluetooth** avec le pilote d'origine de Windows : fonctionnement normal.
- Avec un **pilote tiers** (gestes « Precision Touchpad », Boot Camp…) : si le pilote publie le niveau
  à Windows (c'est le cas de MagicTrackpad2ForWindows v2.3+), il est affiché avec la mention « Valeur
  du pilote » ; sinon l'application l'explique. Voir [Dépannage](#dépannage).
- En **USB** (câble branché au PC), Windows ne donne pas toujours accès à la batterie : l'application
  l'indique plutôt que d'afficher une valeur.

## Installation

1. Téléchargez `AppleBatteryMonitor-1.0.0-win-x64.exe` (ou `-win-arm64.exe` pour un PC ARM).
2. Lancez-le. Windows SmartScreen peut avertir que l'éditeur est inconnu (l'exécutable n'est pas
   signé) : **Informations complémentaires › Exécuter quand même**.
3. Choisissez **Installer** (recommandé). L'installation se fait pour votre compte uniquement, sans
   droits administrateur, dans `%LOCALAPPDATA%\Programs\Apple Battery Monitor`. Cochez ou non
   « Lancer au démarrage de Windows ».

L'application apparaît dans le menu Démarrer et dans Paramètres › Applications. Vous pouvez aussi
choisir **Essayer sans installer** : elle tourne alors depuis l'endroit où se trouve le fichier.

> Aucun prérequis : le fichier contient tout ce qu'il faut (.NET inclus). Seul le composant
> Microsoft Edge WebView2, présent d'origine sur Windows 11 et installé par Windows Update sur
> Windows 10, sert à afficher la fenêtre de détails.

## Utilisation

- **Appairez** le Magic Trackpad dans Paramètres › Bluetooth et appareils (s'il ne l'est pas déjà).
- L'icône apparaît dans la zone de notification ; si Windows la range dans le menu « ^ », faites-la
  glisser dans la barre des tâches pour la garder visible.
- **Survol** : niveau et âge de la mesure. **Clic** : fenêtre de détails. **Clic droit** : menu
  (actualiser, réglages, paramètres Bluetooth, quitter).
- **Réglages** : roue crantée en haut de la fenêtre.

## Comment ça marche

1. Le trackpad expose à Windows deux collections HID : une souris (réservée par Windows) et une
   collection « vendeur » (page `0xFF00`).
2. Sur cette dernière, l'application envoie une requête **GET_REPORT** pour le rapport d'entrée
   `0x90`, ouverte **sans aucun droit d'accès** (seul mode autorisé à une application sur un
   périphérique de pointage). Réponse : `[0x90] [état] [pourcentage]` — par exemple `90 04 64` = 100 %.
3. Le bit `0x02` de l'octet d'état signale l'alimentation externe ; c'est le seul bit dont la
   signification fait consensus, les autres sont ignorés.
4. Une lecture à 0 % est rejetée (rapport pas encore rempli), une absence de réponse est retentée
   3 s, 6 s, 12 s… plus tard, et chaque requête est annulée au bout de 3 secondes pour ne jamais
   rester bloquée sur un trackpad endormi.
5. L'état de connexion vient de l'observateur d'appareils Bluetooth de Windows : aucune lecture
   n'est tentée sur un trackpad éteint.

Les détails, les sources et la comparaison des projets existants sont dans
[docs/RESEARCH.md](docs/RESEARCH.md) ; l'organisation du code dans
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

**Confidentialité** : aucune connexion réseau. Les réglages et le journal restent dans
`%LOCALAPPDATA%\AppleBatteryMonitor`. Les adresses Bluetooth sont masquées dans le journal et dans
le diagnostic exporté.

## Dépannage

| Symptôme | Explication et solution |
|---|---|
| « Aucun Magic Trackpad détecté » | Vérifiez qu'il est appairé dans les paramètres Bluetooth de Windows. Il apparaît automatiquement dans les secondes qui suivent. |
| « Déconnecté » alors qu'il fonctionne | Ouvrez la fenêtre puis cliquez sur Actualiser. Si cela persiste, exportez un diagnostic. |
| « L'appareil ne répond pas » | Le trackpad est probablement en veille : touchez-le. L'application réessaie seule. |
| « Batterie non accessible » | Un pilote tiers masque l'information (gestes, Boot Camp). Avec MagicTrackpad2ForWindows v2.3 ou plus récent, le niveau publié par le pilote est utilisé automatiquement. |
| « Branché en USB » | Windows ne donne pas accès au niveau par câble ; il réapparaît en Bluetooth. |
| Pas de notification | Vérifiez Paramètres › Système › Notifications (et le mode Ne pas déranger). Le bouton **Tester** des réglages envoie une notification d'essai. |
| La fenêtre ne s'ouvre pas | Le composant WebView2 manque : l'application propose le lien de téléchargement Microsoft. L'icône et les alertes fonctionnent sans lui. |

**Exporter un diagnostic** (Réglages › Assistance) crée sur le Bureau un fichier texte décrivant
les collections HID, les pilotes, les dernières réponses brutes du trackpad et la fin du journal,
adresses masquées. C'est l'élément le plus utile pour comprendre un problème.

Journal : `%LOCALAPPDATA%\AppleBatteryMonitor\logs\app.log`.

## Désinstallation

Paramètres › Applications › Apple Battery Monitor › **Désinstaller**. Sont supprimés :
l'exécutable, le raccourci, le lancement au démarrage, les enregistrements Windows (notifications,
lien `apple-battery-monitor://`) et, sauf si vous cochez « Conserver mes réglages », les réglages
et le journal. Aucune trace dans le registre système (tout est sous `HKEY_CURRENT_USER`).

## Compiler depuis les sources

Prérequis : [SDK .NET 10](https://dotnet.microsoft.com/download). La compilation fonctionne sous
Windows, macOS et Linux (l'exécutable produit est toujours pour Windows).

```bash
./build.sh            # macOS / Linux : tests + exécutables x64 et ARM64 dans artifacts/release
```

```powershell
.\build.ps1           # Windows
```

Commandes utiles :

```bash
dotnet test --project tests/AppleBatteryMonitor.Core.Tests     # 155 tests
dotnet publish src/AppleBatteryMonitor -c Release -r win-x64    # un seul .exe autonome
dotnet run --project tools/IconStudio -- artifacts/icons        # planches de contrôle des icônes
```

**Aperçu de l'interface sans Windows** : servez `src/AppleBatteryMonitor/wwwroot` avec n'importe
quel serveur statique et ouvrez `dev/frames.html` ; un hôte simulé (`dev/mock.js`, non inclus dans
l'application) reproduit chaque état (`?s=live:Light,stale:Dark,…`).

Structure :

```
macos/                           version Mac (Swift/SwiftUI), voir macos/README.md
src/AppleBatteryMonitor.Core     logique pure (.NET) : protocole, surveillance, alertes, rendu des icônes,
                                 accès HID/SetupAPI — testée sur n'importe quel système
src/AppleBatteryMonitor          application Windows : zone de notification, fenêtre WebView2,
                                 notifications, démarrage, installation
  wwwroot/                       interface HTML/CSS/JS (intégrée à l'exécutable)
tests/                           tests unitaires et scénarios avec périphériques simulés
tools/IconStudio                 génération et contrôle des icônes
docs/                            recherche, architecture, tests, journal de développement
```

## Limitations connues

- **Pas encore testé sur un vrai Magic Trackpad ni sur Windows** (voir l'avertissement en tête).
- **Taille de l'exécutable (~130 Mo)** : il embarque .NET et Windows Forms pour fonctionner sans
  rien installer. Une variante expérimentale de ~51 Mo existe (`COMPACT=1 ./build.sh`) mais le
  découpage du code (« trimming ») n'est pas officiellement pris en charge par Windows Forms. La
  taille n'a pas d'effet sur la mémoire utilisée.
- **État de charge** : seul le bit « alimentation externe » est interprété ; « Chargé » signifie
  « branché et à 100 % ». Avec un pilote tiers, l'état de charge n'est pas connu.
- **Exécutable non signé** : SmartScreen avertit au premier lancement. Une signature de code
  (certificat payant) supprimerait l'avertissement.
- **Nom** : « Apple » et « Magic Trackpad » sont des marques d'Apple Inc. ; une publication sur un
  magasin d'applications demanderait probablement un autre nom.

## Documentation

- [docs/RESEARCH.md](docs/RESEARCH.md) — étape 1 : recherche, projets existants, protocole, sources
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — conception, fils d'exécution, choix techniques
- [docs/TESTING.md](docs/TESTING.md) — ce qui est testé, comment, et la liste de vérification sur matériel réel
- [docs/DEVLOG.md](docs/DEVLOG.md) — journal de développement
- [CHANGELOG.md](CHANGELOG.md)

## Licence

© 2026 Yohann Page — **tous droits réservés** ([LICENSE](LICENSE)). Le code est visible pour
transparence, mais sa copie, sa modification et sa réutilisation sont interdites sans autorisation
écrite. Les exécutables publiés peuvent être utilisés gratuitement à titre personnel.
Logiciel indépendant, non affilié à Apple Inc. Composants tiers :
voir [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
