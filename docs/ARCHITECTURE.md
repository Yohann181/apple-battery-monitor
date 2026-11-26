# Architecture

## Vue d'ensemble

```
                         ┌──────────────────────────── AppleBatteryMonitor.exe (WinForms) ────────────────────────────┐
                         │                                                                                             │
 Windows                 │   Thread interface (boucle de messages)                    Thread « BatteryMonitor »        │
 ───────                 │   ─────────────────────────────────────                    ─────────────────────────        │
 DeviceWatcher (WinRT) ──┼─► BluetoothWatcher ──────── ApplyLink ───────────┐                                         │
 Radio (WinRT) ──────────┼─► RadioWatcher ──────────── SetRadio ────────────┤      file de commandes                 │
 WM_DEVICECHANGE,        │                                                  ├────► ┌──────────────────────────┐      │
 veille, thème ──────────┼─► SystemWindow ─────────── NotifyDevicesChanged ─┤      │ MonitorEngine            │      │
                         │                                                  │      │  découverte (PnP + HID)  │      │
                         │   TrayApp (orchestration)                        │      │  connexion, planification│◄─────┼── hid.dll / SetupAPI
                         │     │                                            │      │  fraîcheur, alertes      │      │   (WindowsHidPlatform,
                         │     ├─ TrayIcon ◄──── instantané ◄───────────────┼──────┤                          │      │    WindowsPnpPlatform)
                         │     ├─ PopupWindow (WebView2) ◄── état JSON      │      └──────────────────────────┘      │
                         │     │     ▲  commandes (actualiser, réglages…) ──┘             │ alertes                 │
                         │     ├─ Notifier (toasts) ◄─────────────────────────────────────┘                         │
                         │     ├─ StartupManager, Installer, SingleInstance                                         │
                         │     └─ JsonFileStore (settings.json, state.json)                                         │
                         └─────────────────────────────────────────────────────────────────────────────────────────────┘
```

## Projets

| Projet | Cible | Rôle |
|---|---|---|
| `AppleBatteryMonitor.Core` | `net10.0` (tout OS) | Tout ce qui peut être testé sans Windows : protocole Apple, catalogue d'appareils, lecteur HID, moteur de surveillance, politique d'alertes, réglages, journal, rendu des icônes. Contient aussi les déclarations Win32 (HID, SetupAPI, CfgMgr32), compilées partout mais appelées seulement sous Windows. |
| `AppleBatteryMonitor` | `net10.0-windows10.0.19041.0` | L'application : zone de notification, fenêtre WebView2, WinRT (Bluetooth, radio, notifications), registre, installation. |
| `AppleBatteryMonitor.Core.Tests` | `net10.0` | 155 tests xUnit v3 : protocole, alertes, lecteur, scénarios minute par minute, fil de surveillance réel, dispositions mémoire natives, rendu, stockage. |
| `tools/IconStudio` | `net10.0` | Génère `AppIcon.ico` et des planches de toutes les icônes pour les contrôler à l'œil. |

## Décisions et raisons

**C# .NET 10 + WinForms + WebView2.** WinUI 3 ne se compile pas hors de Windows ; WPF se compile
mais son rendu ne peut pas être vérifié sans Windows. Avec WebView2, l'interface est du HTML/CSS
prévisualisable dans n'importe quel navigateur, et le rendu sous Windows est celui de Chromium,
donc identique. WinForms fournit l'icône de notification, la boucle de messages et les dialogues
natifs, éprouvés depuis vingt ans. Comparaison complète dans [RESEARCH.md](RESEARCH.md#6-comparaison-des-technologies).

**Un moteur sans horloge ni thread (`MonitorEngine`).** Toute la logique reçoit « maintenant » en
paramètre et s'exécute sur un seul thread. Conséquence : les tests rejouent des heures de
fonctionnement (déconnexions, veille, valeurs périmées) en quelques millisecondes, sans verrou et
sans attente.

**Un thread dédié (`BatteryMonitor`).** Une requête HID peut prendre plusieurs secondes quand le
trackpad se réveille ; elle ne doit jamais bloquer l'interface. Toutes les entrées (événements
Bluetooth, réglages, actualisation) passent par une file et sont appliquées sur ce thread, qui
dort jusqu'à la prochaine échéance (5 min au plus).

**Lecture HID asynchrone avec délai.** `DeviceIoControl(IOCTL_HID_GET_INPUT_REPORT)` en mode
`OVERLAPPED`, attente de 3 s, puis `CancelIoEx`. Les tampons sont en mémoire native ; si le pilote
ignorait l'annulation, ils seraient volontairement abandonnés plutôt que libérés pendant que le
pilote peut encore y écrire.

**Ordre des collections candidates** (`AppleBatteryReader.OrderCandidates`) : collection qui a
réussi la dernière fois, puis celles qui déclarent le rapport `0x90`, puis les collections
« vendeur », jamais les collections souris/clavier réservées par Windows. Une réponse « pas
prêt » ou « déconnecté » arrête le tour (c'est l'appareil qui est concerné, pas la collection).

**Identité d'un appareil.** Adresse Bluetooth (lue dans l'identifiant du nœud `BTHENUM`, ou dans
le numéro de série HID où Apple la place), puis identifiant de conteneur Windows. Les collections
HID sont rattachées au nœud Bluetooth par conteneur ou par numéro de série.

**Fraîcheur** (`Freshness`) — la règle « jamais une valeur ancienne présentée comme actuelle » est
codée à un seul endroit :

| État | Condition | Présentation |
|---|---|---|
| `Live` | connecté **et** mesuré pendant cette session il y a moins de 2 × intervalle + 30 s | valeur affichée normalement |
| `Stale` | connecté mais pas de mesure récente | valeur grisée avec son âge, icône pâle |
| `LastKnown` | déconnecté, ou valeur d'une session précédente | « dernière valeur connue », aucun niveau sur l'icône |
| `None` | jamais mesuré | tiret |

**Planification des lectures** : 2 s après une connexion ; ensuite toutes les minutes ; en cas
d'échec 3, 6, 12, 24, 48 s puis l'intervalle ; 5 min si aucune collection n'est lisible ; aucune
lecture quand Windows indique l'appareil déconnecté ou le Bluetooth éteint.

**Alertes** (`AlertPolicy`) : fonction pure. Mémoire par appareil = niveau le plus grave déjà
notifié dans l'épisode de décharge ; réarmement 3 points au-dessus du seuil ou dès la charge ;
même niveau jamais deux fois en moins d'une heure.

**Icônes dessinées en code** (`Canvas`, `TrayIconRenderer`) : rasteriseur à fonctions de distance
signée, suréchantillonné 36 fois par pixel, géométrie alignée sur la grille de pixels. Le même
code produit les icônes sous Windows et les planches de contrôle sur n'importe quel système.
Conversion en `HICON` 32 bits avec canal alpha (`IconFactory`).

**Pont interface ↔ application** : messages JSON (générés à la compilation, sans réflexion).
Hôte → page : `state` (instantané complet), `shown`, `toast`, `openSettings`. Page → hôte :
`ready`, `size`, `refresh`, `setSettings`, `setAutostart`, `setPrimary`, `openBluetoothSettings`,
`testNotification`, `exportDiagnostics`, `openLogs`, `close`, `quit`. Les fichiers de
l'interface sont servis depuis les ressources de l'exécutable sous l'origine
`https://abm.invalid` (domaine réservé, ne peut jamais résoudre vers un vrai site) ; toute autre
navigation est bloquée et une politique CSP stricte interdit tout script externe.

**Mémoire** : ramasse-miettes « workstation » non concurrent (pas de thread GC en arrière-plan) ;
WebView2 (~100 Mo, processus séparés) seulement fenêtre ouverte, libéré 2 min après ; une seule
icône native vivante à la fois.

## Données sur disque

| Emplacement | Contenu |
|---|---|
| `%LOCALAPPDATA%\Programs\Apple Battery Monitor\AppleBatteryMonitor.exe` | programme installé |
| `%LOCALAPPDATA%\AppleBatteryMonitor\settings.json` | réglages (JSON lisible, réparé s'il est modifié à la main) |
| `%LOCALAPPDATA%\AppleBatteryMonitor\state.json` | dernière valeur connue et mémoire des alertes par appareil |
| `%LOCALAPPDATA%\AppleBatteryMonitor\logs\app.log` | journal (512 Ko, une rotation) |
| `%LOCALAPPDATA%\AppleBatteryMonitor\WebView2\` | cache de la fenêtre |
| `HKCU\…\CurrentVersion\Run` | démarrage automatique |
| `HKCU\…\CurrentVersion\Uninstall\AppleBatteryMonitor` | entrée de Paramètres › Applications |
| `HKCU\Software\Classes\AppUserModelId\YohannPage.AppleBatteryMonitor` | nom et icône des notifications |
| `HKCU\Software\Classes\apple-battery-monitor` | ouverture de la fenêtre depuis une notification |

Les écritures de fichiers sont atomiques (fichier temporaire puis renommage) ; un fichier
illisible est mis de côté sous un nom horodaté, jamais écrasé silencieusement.
