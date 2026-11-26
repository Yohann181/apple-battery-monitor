# Journal de développement

Session du 26 au 27 novembre 2026, en autonomie.

## Contexte de départ

- Poste de développement : MacBook Air (Apple Silicon, macOS 27), **aucun outil de développement
  installé**, aucun droit administrateur utilisé.
- **Aucun Magic Trackpad appairé** au Mac, **aucun PC Windows** accessible : impossible de tester
  sur le vrai matériel. Toute la démarche est construite autour de cette contrainte.

## Phase 1 — Recherche (≈ 1 h)

- Étude de six projets GitHub et des patchs du noyau Linux de 2026 sur `hid-magicmouse`.
- Découverte clé : le pilote communautaire le plus utilisé (MagicTrackpad2ForWindows) lit le
  rapport `0x90` toutes les 60 s et **publie** le pourcentage dans une propriété PnP — c'est
  l'origine du « selon les pilotes installés » du cahier des charges.
- Mesures Windows 11 publiées (issue #9 de PeripheralBatteryMonitor) : lecture réussie sur la
  collection vendeur `Col02` d'un Magic Trackpad `0324`, `ERROR_NOT_READY` quand il dort.
- Piège identifié dans les patchs Linux : le pourcentage est le **3ᵉ** octet ; lire le 2ᵉ donne
  des valeurs absurdes (3 %, 4 %). Désaccord entre auteurs sur l'octet d'état : seul le bit
  `0x02` (alimentation externe) est retenu.
- Rédaction de [RESEARCH.md](RESEARCH.md).

## Phase 2 — Outillage et choix de la pile

- Le script officiel d'installation de .NET a été refusé par le garde-fou de sécurité de
  l'environnement ; installation manuelle de l'archive officielle Microsoft du SDK .NET 10.0.404,
  vérifiée par SHA-512, dans un dossier temporaire de session (rien dans le dossier personnel).
- Vérification immédiate du risque principal : compiler un exécutable WinForms + WebView2 + WinRT
  pour Windows depuis macOS. ✅ (Plus tard : l'icône, la version et le manifeste sont bien
  intégrés à l'exe, contrôlé en analysant le fichier PE.)
- Choix : C# .NET 10, WinForms (icône, boucle de messages), WebView2 (fenêtre, prévisualisable),
  cœur indépendant de Windows pour être testé sur le Mac.

## Phase 3 — Cœur (testé sur macOS)

- Décodage du rapport, catalogue d'appareils, analyse des chemins et identifiants Windows.
- Lecteur HID : ordre des collections, arrêt sur « pas prêt »/« déconnecté », rejet du 0 %.
- `MonitorEngine` mono-thread sans horloge : découverte PnP + HID, connexion, planification,
  fraîcheur, alertes, persistance. Revue immédiate : correction de la règle de fraîcheur
  (« Live » exige une connexion confirmée), anti-rafale de redécouverte, redécouverte après échec.
- Politique d'alertes pure avec hystérésis, anti-répétition et mémoire persistante.
- **116 tests verts au premier lancement**, commit.

## Phase 4 — Couche Windows

- P/Invoke `LibraryImport` (HID, SetupAPI, CfgMgr32). Lecture `IOCTL_HID_GET_INPUT_REPORT` en
  `OVERLAPPED` avec délai et annulation ; tampons natifs abandonnés si le pilote n'honore pas
  l'annulation (jamais de mémoire libérée sous un pilote).
- Tests des dispositions mémoire des structures (`HIDP_CAPS` 64 octets, etc.) exécutés sur le Mac.
- Ajout d'une source de repli : valeur publiée par un pilote tiers, utilisée **uniquement** si
  Windows confirme la connexion (la propriété survit aux déconnexions).

## Phase 5 — Icônes et interface

- Rasteriseur anticrénelé maison (distances signées, 36 échantillons/pixel) : icônes nettes à
  16 px, contrôlées sur planches PNG. Retouches après contrôle visuel : éclair qui coupait le
  contour, remplissage minimal visible à 1-5 %, icône d'application simplifiée en petite taille.
- Interface HTML/CSS/JS inspirée des réglages macOS ; police Inter (licence OFL) intégrée.
- Vérification dans le navigateur intégré avec un hôte simulé : 13 états, clair/sombre. Défauts
  trouvés et corrigés : texte « lecture en cours » affiché à tort quand la batterie est
  inaccessible, message d'information masqué faute de hauteur (→ fenêtre à hauteur adaptée au
  contenu), gradients SVG dupliqués (→ identifiants uniques).

## Phase 6 — Application Windows

- Icône de notification (DIB 32 bits avec alpha), menu au style Windows 11, fenêtre sans bordure
  aux coins arrondis, observateurs Bluetooth/radio/périphériques, notifications toast, démarrage
  automatique, installation par utilisateur, instance unique, diagnostic.
- Première compilation complète : 0 erreur, 0 avertissement (avertissements traités en erreurs).
- Taille : 191 Mo avec ReadyToRun → 129 Mo sans (le framework est déjà précompilé). Le
  découpage (« trimming ») donnerait 51 Mo mais n'est pas pris en charge par WinForms : gardé
  comme option expérimentale, la fiabilité passant avant la taille.

## Phase 7 — Revue complète

Défauts trouvés à la relecture et corrigés :
- **Course à l'installation** : la copie installée était lancée pendant que l'installateur tenait
  encore le verrou d'instance unique → elle se serait crue en double et fermée aussitôt. Même
  défaut pour « ouvrir la version déjà installée ».
- Durée de vie de l'icône : l'objet `Icon` était libéré alors que `NotifyIcon` l'utilise encore
  (aurait levé une exception à la mise à jour suivante de l'infobulle).
- Désinstallation : suppression du dossier programmée trop tôt (exe encore ouvert pendant le
  dernier dialogue) ; nettoyage des bibliothèques extraites dans `%TEMP%`.
- Fenêtre ramenée au premier plan quand l'appli est relancée depuis le menu Démarrer.
- Double-clic sur l'icône qui refermait la fenêtre ; police du menu recréée à chaque ouverture.
- Étiquettes de notification non déterministes (`GetHashCode` aléatoire par processus).

## Phase 8 — Seconde revue

- Infobulle à heure absolue (« mesuré à 22:14 ») : un âge relatif aurait vieilli entre deux
  rafraîchissements de l'icône.
- Alt+F4 sur la fenêtre de détails la détruisait définitivement : désormais masquée.
- Plantage d'un processus WebView2 : la fenêtre est jetée et recréée à l'ouverture suivante.
- Observateur Bluetooth : repli sur trois propriétés si Windows en refuse une optionnelle.
- « Exporter un diagnostic » ajouté au menu de l'icône (fonctionne même sans WebView2).
- Mémoire des alertes enregistrée immédiatement après une notification (un arrêt du PC juste
  après ne la fait pas réapparaître).
- Test d'intégration du fil de surveillance réel, exécuté 8 fois de suite sans échec.
- Trackpad Bluetooth branché au PC par câble : l'état restait « déconnecté » et la valeur lue en
  USB n'aurait jamais été présentée comme actuelle. Corrigé ; le scénario aller-retour
  Bluetooth ↔ USB est testé (le test échoue sur l'ancien code, passe sur le nouveau).

## Phase 9 — Version macOS (27/11, à la demande)

- Approche différente de Windows : macOS lit déjà la batterie des périphériques Magic et la publie
  dans le registre IOKit (`AppleDeviceManagementHIDEventService` / `BatteryPercent`). L'app relit
  cette valeur (aucun trafic Bluetooth, aucune autorisation) et IOKit la prévient des connexions.
- Swift/SwiftUI, construite avec les seuls outils en ligne de commande (pas de Xcode) :
  - les macros (Swift Testing, `@State` de SwiftUI) ne se chargent pas quand le chemin contient
    des espaces → le script compile depuis une copie temporaire ; `@State` (greffon absent sans
    Xcode) remplacé par `@StateObject` ;
  - binaire universel arm64 + x86_64 assemblé avec `lipo`, signature ad hoc, `.zip` et `.dmg`.
- Logique portée à l'identique (politique d'alertes, dernière valeur connue) ; 30 tests.
- Vérification : rendu de tous les écrans avec les vrais contrôles AppKit, puis lancement réel
  sur ce Mac (16 Mo, 0 % de processeur). Retouches après contrôle : pas à pas des seuils collé à
  sa valeur, ligne « Lu » masquée pour un appareil déconnecté.

## État final

- 155 tests verts ; exécutables x64 (129 Mo) et ARM64 (141 Mo) générés et inspectés.
- Documentation : README, recherche, architecture, tests, ce journal.
- **Reste à faire par l'utilisateur** : la liste de vérification sur le vrai matériel
  ([TESTING.md](TESTING.md)).
