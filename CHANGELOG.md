# Changelog

## 1.0.0 macOS — 2026-11-27

- Application native pour la barre des menus (SwiftUI, macOS 13+, Apple Silicon et Intel).
- Niveau lu dans le registre IOKit tenu à jour par macOS : aucune activité Bluetooth, aucune autorisation.
- Connexions/déconnexions instantanées (notifications IOKit), dernière valeur connue conservée.
- Indicateur dessiné comme celui de la batterie du Mac ; pourcentage, icône ou les deux.
- Notifications 20 / 10 / 5 % (mêmes règles que sous Windows), ouverture à la connexion.
- Paquet `.app` universel signé ad hoc, `.zip` et `.dmg` construits avec les seuls outils en ligne de commande.

## 1.0.0 — 2026-11-27 (à valider sur matériel réel)

Première version.

- Lecture directe du niveau de batterie du Magic Trackpad (rapport HID `0x90`), sans pilote ni
  droits administrateur ; repli sur la valeur publiée par un pilote tiers.
- Détection des connexions/déconnexions par les événements Bluetooth de Windows ; reprise après
  veille ; Bluetooth désactivé signalé.
- Icône de zone de notification (batterie ou pourcentage), infobulle, menu contextuel.
- Notifications à 20 / 10 / 5 % réglables, sans répétition.
- Fenêtre de détails et réglages (thème clair/sombre/système, fréquence de mesure, démarrage).
- Installation et désinstallation par utilisateur ; démarrage automatique.
- Diagnostic exportable, journal avec adresses masquées.
- Windows 10 (1809+) et 11, x64 et ARM64.
