# Étape 1 — Recherche et analyse technique

*Rédigé le 26/11/2026. Toutes les affirmations ci-dessous sont sourcées ; ce qui n'a pas pu être
vérifié est signalé comme tel.*

## 1. Le problème en une phrase

Le Magic Trackpad connaît son niveau de batterie et le donne à qui le lui demande, mais **Windows ne
le demande jamais tout seul** : avec les pilotes d'origine, aucune page des Paramètres ne l'affiche.
Le pourcentage n'apparaît dans les Paramètres Windows que si un pilote tiers le lit lui-même puis le
publie dans une propriété du périphérique (c'est le « selon les pilotes installés » du cahier des
charges).

## 2. Comment le trackpad expose sa batterie

| Élément | Valeur | Sources |
|---|---|---|
| Rapport HID | **rapport d'entrée `0x90`**, 3 octets utiles | patchs Linux 2026 (Alec Hall, Andrei Fed, José Villaseñor), pilote Vito Plantamura, PeripheralBatteryMonitor |
| Format | `[0x90][octet d'état][pourcentage 0–100]` | idem |
| Mode d'obtention | **il faut le demander** (HID `GET_REPORT`) : en Bluetooth, le trackpad n'envoie spontanément ce rapport qu'une fois à la connexion (et en continu seulement quand il est en charge) | patch Andrei Fed (juillet 2026), patch Alec Hall 2/3 |
| Fréquence d'interrogation utilisée par les autres | 60 s (pilote Vito, noyau Linux `APPLE_BATTERY_TIMEOUT_SEC`) | code source |
| Octet d'état | bit 1 (`0x02`) = alimentation externe branchée — **seul bit sur lequel les sources s'accordent**. Les bits 0 et 2 sont interprétés différemment selon les auteurs (« charge terminée », « présent », « pleinement chargé ») et une mesure réelle montre `0x04` sur un trackpad à 74 % non branché. | patchs Linux, issue #9 de PeripheralBatteryMonitor, rohnson1999 |
| Valeur `0` | Une lecture réussie à 0 % provient d'une interface fantôme ou d'un rapport pas encore rempli, jamais d'un trackpad connecté (un trackpad à 0 % est éteint). | mesures publiées par Magic Tray |

Le descripteur HID déclare aussi le niveau dans un second rapport (`0x9b`) et le marque avec l'usage
standard *AbsoluteStateOfCharge* (page Battery System `0x85`, usage `0x65`). Le noyau Linux lisait
le mauvais octet à cause de l'octet d'état placé avant le pourcentage — d'où l'importance de **lire
l'octet 2 et non l'octet 1**.

## 3. Comment Windows présente le trackpad

Mesures publiées par des utilisateurs de Windows 11 (pilote d'origine `HidBth`, sans pilote tiers) :

- Le trackpad apparaît sous `BTHENUM\{00001124-…}_VID&0001004C_PID&0324` (Magic Trackpad USB-C) ou
  `…_VID&000205AC_PID&0265` (Magic Trackpad 2, Lightning). C'est du **Bluetooth Classic** (profil
  HID), pas du Bluetooth Low Energy : l'API GATT « Battery Service » ne s'applique donc pas.
- Windows crée **deux collections HID** : `Col01` (souris, réservée par Windows) et `Col02`
  (collection « vendeur », page d'usage `0xFF00`).
- Sur `Col02`, ouverte **sans aucun droit d'accès** (`dwDesiredAccess = 0`), `HidD_GetInputReport`
  avec l'identifiant `0x90` renvoie par exemple `90 04 64` → **100 %**. Aucun droit administrateur,
  aucun pilote à installer.
- Sur `Col01`, la même requête échoue (`ERROR_INVALID_FUNCTION`).
- Un appareil endormi répond `ERROR_NOT_READY` (21) : il faut réessayer quelques secondes plus tard.
- Une requête peut aussi **rester bloquée** : les lectures doivent avoir un délai d'expiration.
- Le numéro de série HID des appareils Apple est leur **adresse Bluetooth**.

Confirmations indépendantes de lecture réussie sous Windows : Magic Trackpad USB-C `0324` (issue #9
de PeripheralBatteryMonitor), Magic Trackpad 2 `0265` en Bluetooth (projet rohnson1999, testé avec le
pilote imbushuo), Magic Mouse 2024 `0323`, Magic Keyboard `029C`.

### Quand un pilote tiers remplace le descripteur

Certains pilotes (Boot Camp `applewirelessmouse.sys`, pilote « Precision Touchpad » de Vito
Plantamura) s'insèrent dans la pile HID et présentent à Windows un **descripteur réduit**. La
collection `Col02` disparaît alors et le rapport `0x90` n'est plus accessible depuis une
application. Deux cas :

- **Pilote Vito Plantamura (MagicTrackpad2ForWindows, 964★, le plus utilisé pour avoir les gestes
  sur Windows)** : depuis la v2.3, le pilote lit lui-même `0x90` toutes les 60 s et **publie** le
  pourcentage dans deux propriétés PnP du périphérique :
  `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` (lue par la page Bluetooth des Paramètres) et
  `System.Devices.BatteryLife` `{49CD1F76-5626-4B17-A4E8-18B4AA1A2213} 10`. Une application peut lire
  ces propriétés sans droits administrateur. Limite : la valeur n'est pas horodatée et reste en place
  après une déconnexion.
- **Autres pilotes** : la batterie n'est pas lisible ; l'application doit le dire clairement
  (diagnostic) au lieu d'afficher « non supporté ».

## 4. Projets existants étudiés

| Projet | Techno | Ce qu'on en retient | Limites |
|---|---|---|---|
| [vitoplantamura/MagicTrackpad2ForWindows](https://github.com/vitoplantamura/MagicTrackpad2ForWindows) (GPL-2.0, 964★) | Pilote KMDF C + panneau WinUI 3 | Méthode de lecture `0x90` + publication PnP de la batterie | C'est un pilote (gestes), pas un moniteur ; pas d'icône ni d'alertes ; le canal IOCTL de batterie est réservé aux administrateurs |
| [o0Zz/PeripheralBatteryMonitor](https://github.com/o0Zz/PeripheralBatteryMonitor) (31★) | C# WinForms | Lecture `Col02` validée sur de vrais appareils, MAC = numéro de série | Généraliste (Logitech, Razer…), interface WinForms classique, pas de licence (code non réutilisable) |
| [LesleyMurfin/magic-tray](https://github.com/LesleyMurfin/magic-tray) (MIT) | C# | Catalogue VID/PID, rejet des lectures à 0 %, journal de diagnostic | Très orienté pilotes de souris ; trackpads « non confirmés » ; interface = simple menu contextuel ; alertes à 10/5/1 % fixes |
| [rohnson1999/magic-trackpad-battery-tray](https://github.com/rohnson1999/magic-trackpad-battery-tray) (MIT) | C# .NET Framework | Testé sur MT2 `0265` réel ; lectures bloquantes possibles ; démarrage auto via la clé Run qui n'a pas relancé l'appli après redémarrage | Un seul seuil (10 %), pas de fenêtre, pas d'USB-C `0324` |
| [hank1101444/WinMagicBattery](https://github.com/hank1101444/WinMagicBattery) | C# + HidLibrary | Lecture USB et Bluetooth | Centré Magic Keyboard |
| Magic Utilities (commercial) | Pilotes + utilitaire | Batterie dans la barre des tâches | Abonnement payant |
| Patchs Linux `hid-magicmouse` 2026 | C | Format exact de `0x90`, besoin d'interroger activement, piège de l'octet d'état | Linux uniquement |

**Conclusion** : le mécanisme de lecture est connu et confirmé ; ce qui manque, c'est une
application soignée, fiable dans la durée (déconnexions, veille, valeurs périmées), honnête sur ce
qu'elle sait, avec des alertes réglables. On ne réinvente pas la lecture : on la rend robuste.

## 5. API Windows retenues

| Besoin | API | Droits admin ? |
|---|---|---|
| Trouver les collections HID | SetupAPI (`SetupDiGetClassDevs`, `GUID_DEVINTERFACE_HID`) + `HidD_GetAttributes`, `HidP_GetCaps` | Non |
| Lire la batterie | `DeviceIoControl(IOCTL_HID_GET_INPUT_REPORT)` en E/S asynchrone avec délai d'expiration | Non |
| Batterie publiée par un pilote | `SetupDiGetDevicePropertyW` sur `{104EA319…} 2` | Non |
| État de connexion Bluetooth, nom | WinRT `DeviceWatcher` sur les *AssociationEndpoint* Bluetooth (`System.Devices.Aep.IsConnected`) — événements, pas d'interrogation | Non |
| Bluetooth activé/désactivé | WinRT `Windows.Devices.Radios.Radio` | Non |
| Arrivée/retrait de périphériques | `RegisterDeviceNotification` (`WM_DEVICECHANGE`) | Non |
| Notifications | Toasts WinRT (`ToastNotificationManager`) avec AUMID enregistré dans `HKCU` | Non |
| Démarrage auto | `HKCU\…\CurrentVersion\Run` (+ respect de `StartupApproved`, géré par le Gestionnaire des tâches) | Non |
| Installation | Installation par utilisateur dans `%LOCALAPPDATA%\Programs` + entrée de désinstallation `HKCU` | Non |

**Aucun pilote supplémentaire n'est nécessaire** avec la pile Bluetooth d'origine de Windows.

## 6. Comparaison des technologies

Contraintes réelles de cette session : développement sur un **Mac (Apple Silicon)**, aucun Windows
disponible pour tester, aucun outil de dev préinstallé, pas de droits administrateur.

| Option | Qualité UI | Conso. | Compilable depuis macOS | Vérifiable sans Windows | Verdict |
|---|---|---|---|---|---|
| WinUI 3 (Windows App SDK) | Excellente (Mica natif) | Moyenne | **Non** (compilateur XAML Windows uniquement) | Non | Écarté |
| WPF | Très bonne | ~40–60 Mo | Oui (`EnableWindowsTargeting`) | Non (rendu invisible) | Possible |
| C++/Rust Win32 natif | Bonne si gros effort | 3–8 Mo | Oui mais chaîne croisée lourde | Partiellement | Trop risqué sans tests |
| **C# .NET 10 + WinForms (icône, boucle) + WebView2 (fenêtre)** | Excellente, rendu identique à Edge/Chromium | ~20–30 Mo au repos ; WebView2 chargé **seulement fenêtre ouverte**, libéré ensuite | Oui | **Oui** : l'interface HTML/CSS se prévisualise dans un navigateur, le cœur se teste sur macOS | **Retenu** |

WebView2 est préinstallé sur Windows 11 et distribué par Windows Update sur Windows 10. L'icône, les
notifications et la surveillance ne dépendent pas de WebView2 : sans lui, l'appli continue de
fonctionner (seule la fenêtre de détails est indisponible, avec un message explicite).

## 7. Limites identifiées

1. **Aucun Magic Trackpad n'est disponible pendant le développement** (rien n'est appairé au Mac,
   pas de PC Windows). La lecture repose sur des mesures publiées par plusieurs tiers ; elle doit être
   validée sur le vrai matériel — l'appli intègre un diagnostic exportable pour ça.
2. Indicateur de charge : seul le bit `0x02` est fiable d'après les sources ; l'appli n'affiche
   « en charge » que sur ce bit.
3. En USB, Windows ne donne pas toujours accès au rapport `0x90` (un projet a dû passer par WinUSB) ;
   l'appli le signale proprement plutôt que d'afficher une valeur.
4. Avec un pilote tiers qui remplace le descripteur, seule la valeur publiée par le pilote (si elle
   existe) est disponible, sans horodatage.
5. Le premier Magic Trackpad (piles AA, `030E`) n'expose pas `0x90` ; le noyau Linux ignore même sa
   batterie. Non supporté.

## Sources principales

- Pilote Vito Plantamura : [`AmtPtpHidFilter/Battery.c`](https://github.com/vitoplantamura/MagicTrackpad2ForWindows/blob/master/AmtPtpHidFilter/Battery.c)
- [Issue #9 de PeripheralBatteryMonitor](https://github.com/o0Zz/PeripheralBatteryMonitor/issues/9) (mesures Windows 11 réelles)
- [Patch « fix battery reporting for Bluetooth Magic Trackpad USB-C »](https://ratatoskr.run/linux-input/2026/07/17220870/t)
- [Patch « read battery capacity from its actual report offset »](https://ratatoskr.run/linux-input/2026/07/17331748/t)
- [Série « Apple Magic Keyboard/Trackpad battery over Bluetooth »](https://ratatoskr.run/linux-input/2026/07/17256372/t)
- [Magic Tray](https://github.com/LesleyMurfin/magic-tray), [rohnson1999/magic-trackpad-battery-tray](https://github.com/rohnson1999/magic-trackpad-battery-tray)
- Documentation Microsoft : [`HidD_GetInputReport`](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getinputreport), [`System.Devices.BatteryLife`](https://learn.microsoft.com/windows/win32/properties/props-system-devices-batterylife)
