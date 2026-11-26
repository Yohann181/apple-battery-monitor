# Changelog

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
