# Tests

## Ce qui a été vérifié pendant le développement

Environnement : Mac Apple Silicon, **sans PC Windows ni Magic Trackpad**. Tout ce qui suit a été
réellement exécuté ; rien n'a été testé sur le vrai matériel.

| Domaine | Comment | Résultat |
|---|---|---|
| Décodage du rapport `0x90` | tests unitaires avec les octets mesurés sous Windows 11 par des tiers (`90 04 64`…) | ✅ |
| Choix de la collection HID, veille, déconnexion, pilote tiers, USB | tests du lecteur avec une plateforme HID simulée | ✅ |
| Scénarios dans le temps (connexion, reconnexion, valeur périmée, veille qui se prolonge, Bluetooth éteint, redémarrage de l’appli, passage Bluetooth ↔ USB, USB débranché, appareils fantômes) | 30 scénarios sur horloge simulée | ✅ |
| Alertes 20/10/5 %, oscillations, câble mal branché, chute brutale, mémoire après redémarrage | 15 tests de la politique | ✅ |
| Dispositions mémoire des structures Win32 (`HIDP_CAPS` = 64 octets, `HIDP_VALUE_CAPS` = 72…) et code `IOCTL_HID_GET_INPUT_REPORT` | tests sur 64 bits | ✅ |
| Classement des codes d'erreur Windows | tests | ✅ |
| Fil de surveillance réel (démarrage, lecture, alerte, sauvegarde immédiate, requête, arrêt) | test d'intégration multithread, lancé 8 fois de suite sans échec | ✅ |
| Réglages, état, journal (écriture atomique, fichier corrompu, rotation, masquage des adresses) | tests sur disque | ✅ |
| Icône et infobulle (y compris la règle « jamais de valeur ancienne comme actuelle », limite de 127 caractères) | tests | ✅ |
| Rendu des icônes à 16/20/24/32 px, clair/sombre, tous les états | planches PNG contrôlées à l'œil | ✅ |
| Interface (13 états, clair/sombre, réglages) | aperçu navigateur avec hôte simulé, captures | ✅ |
| Compilation Windows x64 et ARM64 | `dotnet publish` depuis macOS, 0 avertissement | ✅ |
| Exécutable : ressources icône/version/manifeste, interface intégrée, sous-système graphique | inspection du fichier PE | ✅ |

Lancer les tests : `dotnet test --project tests/AppleBatteryMonitor.Core.Tests` (109 méthodes de test, 155 cas avec les variantes de données).

## Ce qui n'a pas pu être testé

- **Lecture réelle sur un Magic Trackpad** (`0265` et `0324`), en Bluetooth et en USB.
- **Tout ce qui exige Windows** : icône de notification, fenêtre WebView2, notifications,
  observateur Bluetooth, démarrage automatique, installation/désinstallation, consommation
  mémoire/processeur, stabilité sur plusieurs heures.

Le fichier [.github/workflows/build.yml](../.github/workflows/build.yml) exécute les tests et un
test de démarrage sur une vraie machine Windows dès que le dépôt est poussé sur GitHub (même privé).

## Liste de vérification sur le vrai matériel

À faire une fois, dans l'ordre. En cas d'écart : Réglages › Assistance › **Exporter un
diagnostic**, et garder le fichier.

### 1. Installation
- [ ] Lancer l'exe téléchargé → la fenêtre « Bienvenue » propose Installer / Essayer sans installer.
- [ ] Installer (démarrage automatique coché) → la fenêtre de détails s'ouvre au-dessus de la barre des tâches.
- [ ] L'application figure dans le menu Démarrer et dans Paramètres › Applications.

### 2. Lecture de la batterie (le plus important)
- [ ] Trackpad connecté en Bluetooth : le pourcentage apparaît en quelques secondes.
- [ ] Il correspond à celui affiché par un Mac / iPad (ou à la logique : 100 % après une charge complète).
- [ ] « Source : Mesure directe ». Si « Valeur du pilote » ou « Batterie non accessible » : noter le pilote installé.
- [ ] L'infobulle de l'icône indique le même pourcentage et « mesuré il y a … ».

### 3. Déconnexion / reconnexion
- [ ] Éteindre le trackpad → en moins de quelques secondes « Déconnecté », icône sans niveau, infobulle « dernière valeur … ».
- [ ] Le rallumer → reconnexion détectée, nouvelle mesure en quelques secondes.
- [ ] Couper le Bluetooth de Windows → « Bluetooth désactivé » ; le rallumer → reprise automatique.
- [ ] Mettre le PC en veille puis le réveiller → reprise sans intervention.

### 4. Charge
- [ ] Brancher le câble sur un chargeur (pas le PC) → « En charge » et éclair sur l'icône (si le trackpad le signale).
- [ ] Brancher sur le PC en USB → « Branché en USB » ou une mesure, jamais une valeur fausse.

### 5. Notifications
- [ ] Réglages › Tester → une notification Windows apparaît, au nom de l'application.
- [ ] (Optionnel) Remonter temporairement le seuil « Avertissement » au-dessus du niveau actuel → une seule notification ; pas de répétition à la mesure suivante.

### 6. Interface
- [ ] Clic sur l'icône : ouverture/fermeture ; clic à l'extérieur : fermeture ; Échap : fermeture.
- [ ] Thème clair, sombre, système ; style d'icône « Pourcentage ».
- [ ] Mise à l'échelle 125 %/150 % : icône nette, fenêtre à la bonne taille.

### 7. Démarrage et durée
- [ ] Redémarrer Windows → l'icône réapparaît sans fenêtre.
- [ ] Après quelques heures : Gestionnaire des tâches › Détails, `AppleBatteryMonitor.exe` fenêtre fermée → mémoire et processeur (attendu : quelques dizaines de Mo, 0 % de processeur hors mesure).

### 8. Désinstallation
- [ ] Paramètres › Applications › Désinstaller → plus d'icône, plus de raccourci, dossier supprimé.
