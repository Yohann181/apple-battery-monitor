# Apple Battery Monitor pour macOS

La batterie de votre Magic Trackpad en permanence dans la barre des menus, avec des alertes
réglables — la version Mac de l'application Windows du même dépôt.

<p align="center"><img src="../docs/images/mac-fenetre.jpg" width="560" alt="Fenêtre de la barre des menus, thèmes clair et sombre"></p>
<p align="center"><img src="../docs/images/mac-barre-des-menus.png" width="380" alt="Indicateur de la barre des menus : normal, faible, critique, alimenté, déconnecté"></p>

## Ce qu'elle apporte sur Mac

macOS connaît déjà le niveau de batterie de vos périphériques Magic, mais ne l'affiche que dans
le menu Bluetooth ou le Centre de contrôle, et n'alerte qu'au tout dernier moment. Apple Battery
Monitor ajoute :

- le **pourcentage toujours visible** dans la barre des menus, dessiné comme l'indicateur de
  batterie du Mac (orange quand il est faible, rouge quand il est critique, éclair quand il est
  branché) ;
- des **notifications à 20, 10 et 5 %**, réglables, une seule fois par seuil (mêmes règles que sur Windows) ;
- la **dernière valeur connue** quand le trackpad est éteint ou utilisé sur un autre appareil ;
- une fenêtre de détails et des réglages au style natif de macOS, en clair comme en sombre.

## Comment ça marche

macOS mesure lui-même la batterie et la publie dans le registre IOKit
(`AppleDeviceManagementHIDEventService`, clé `BatteryPercent`). L'application relit cette valeur
toutes les minutes — quelques millisecondes, **aucune activité Bluetooth** — et IOKit la prévient
instantanément quand un appareil se connecte ou se déconnecte. Aucune autorisation système
n'est nécessaire (ni Bluetooth, ni accessibilité, ni enregistrement de l'écran).

Mesuré sur ce Mac (macOS 27, Apple Silicon) : **16 Mo de mémoire, 0 % de processeur** au repos.

## Installation

1. Ouvrez `AppleBatteryMonitor-1.0.0-macOS.dmg` et glissez l'application dans **Applications**.
2. Lancez-la : l'indicateur apparaît dans la barre des menus (pas d'icône dans le Dock).
3. Si macOS refuse de l'ouvrir (« développeur non identifié ») : Réglages Système › Confidentialité
   et sécurité › **Ouvrir quand même**. Cela n'arrive qu'avec une copie téléchargée : l'application
   est signée localement (« ad hoc ») mais pas notariée par Apple, ce qui demande un compte
   développeur payant.
4. Réglages (roue crantée) › **Ouvrir à la connexion** pour la lancer à chaque démarrage (ou, en
   ligne de commande : `AppleBatteryMonitor --enable-launch-at-login`). macOS peut
   demander de confirmer dans Réglages Système › Général › Ouverture.

La permission d'envoyer des notifications est demandée la première fois qu'une alerte doit
s'afficher (ou quand vous appuyez sur **Tester**), jamais au lancement.

Configuration requise : macOS 13 Ventura ou plus récent, Mac Apple Silicon ou Intel.

## Compiler

Seuls les outils en ligne de commande d'Apple sont nécessaires (`xcode-select --install`), pas Xcode.

```bash
./build-app.sh             # tests + app universelle + .zip + .dmg dans build/
./build-app.sh --previews  # + aperçus PNG de tous les écrans dans build/previews
./build-app.sh --run       # + lance l'app
```

Sans Xcode, Swift Package Manager ne trouve pas les greffons de macros quand le chemin du projet
contient des espaces ; le script compile donc depuis une copie dans un dossier temporaire. Pour la
même raison, le code n'utilise pas la macro `@State` de SwiftUI (absente des outils en ligne de
commande). Le chargement de ces greffons est aussi parfois intermittent : si les tests échouent
avec « plugin for module 'TestingMacros' not found », relancez simplement le script.

Structure :

```
Sources/BatteryKit            lecture du registre, suivi des appareils, alertes, réglages, icône (testé)
Sources/AppleBatteryMonitor   l'application SwiftUI : barre des menus, fenêtres, notifications, ouverture à la connexion
Tests/BatteryKitTests         30 tests (Swift Testing)
Resources/                    Info.plist, icône
```

## Vérifié / non vérifié

| | |
|---|---|
| ✅ | 30 tests (analyse du registre, appareil intégré ignoré, valeurs invalides rejetées, alertes, déconnexion, redémarrage, persistance, réglages, rendu des icônes) |
| ✅ | Lecture du vrai registre IOKit de ce Mac sans erreur (le clavier/trackpad intégré est bien ignoré) |
| ✅ | App universelle compilée, signée ad hoc, lancée sur ce Mac : démarrage, barre des menus, 16 Mo, 0 % de processeur, arrêt propre |
| ✅ | Tous les écrans rendus avec les vrais contrôles AppKit (`build/previews`) et vérifiés à l'œil |
| ❌ | Aucun Magic Trackpad n'était connecté à ce Mac : la lecture d'un vrai niveau reste à constater (c'est le chemin qu'utilisent les autres utilitaires du genre). |
| ❌ | La tranche Intel (x86_64) est compilée mais n'a pas été exécutée. |

## Limitations

- **Charge** : seul « branché au Mac par câble » est certain (le trackpad passe alors en USB) ;
  la clé `BatteryStatusFlags` n'est pas documentée par Apple, elle est seulement affichée dans le
  diagnostic.
- La valeur est celle que macOS publie : elle se met à jour au rythme de macOS (quelques minutes).
- Cliquer sur une notification n'ouvre pas la fenêtre de la barre des menus (pas d'API publique pour cela).
