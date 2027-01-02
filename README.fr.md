<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>La batterie de votre souris, casque, manette et clavier sans fil, dans la zone de notification de Windows.</strong></p>

<p align="center"><a href="README.md">English</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.pt-BR.md">Português</a> · <strong>Français</strong> · <a href="README.es.md">Español</a> · <a href="README.ru.md">Русский</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><img src="docs/images/ohm-panel.png" alt="Panneau d’Ohm en thème sombre et clair, et la page Apparence (appareils d’exemple)" width="100%"></p>

Ohm est une petite application Windows qui reste dans la zone de notification et montre la batterie restante de vos appareils sans fil.
Elle est dérivée de [Joule](https://github.com/DillanCidral/Joule), de DillanCidral, sous la même licence [AGPL-3.0](LICENSE).

> **État : préversion (bêta).** Utilisée sur un seul PC Windows 11, avec un SteelSeries Arctis Nova 5 et une VXE R1 PRO MAX.
> La plupart des autres appareils n’ont pas encore été essayés avec Ohm.

Cette page est un résumé. La documentation complète est en [English](README.md).
L’application est entièrement traduite en français à partir de la version 0.3.1. Les textes les plus récents n’ont pas encore été relus par une personne de langue maternelle française.

## Ce que vous obtenez

- **Panneau** : chaque appareil est une pile qui se remplit selon sa charge, du plus faible au plus chargé.
- **Couleur d’accentuation**, thème clair ou sombre, panneau compact.
- **Temps restant** et **rappel pour débrancher** au niveau de votre choix.
- **Actualisation automatique** toutes les 5 minutes, jamais pendant un jeu ou en plein écran.
- **Widget de bord**, icône dans la zone de notification et indicateur facultatif dans la barre des tâches.
- **Alerte de batterie faible**, avis de connexion et historique de batterie, conservé uniquement sur votre PC.
- N’affiche jamais un chiffre qui n’a pas été lu.

## Téléchargement

Les versions publiées se trouvent sur la page [Releases](../../releases) de ce dépôt, marquées *Pre-release*.

- **Setup** (`Ohm-Setup-vX.Y.Z-win-x64.exe`) : installation pour votre utilisateur, sans droits d’administrateur.
- **Portable** (`Ohm-Portable-vX.Y.Z-win-x64.zip`) : extrayez puis lancez `Ohm.exe`.

Il faut Windows x64, build 19041 (Windows 10 2004) ou plus récent. Les paquets ne sont pas signés, SmartScreen peut donc afficher
un avertissement : *Informations complémentaires* → *Exécuter quand même*.

## Appareils

Liste complète (en anglais) : [docs/supported-devices.md](docs/supported-devices.md). Elle vient de Joule ; à part les deux appareils cités
plus haut, les essais sont ceux de Joule et n’ont pas été refaits avec Ohm. Pour en ajouter un : [docs/adding-a-device.md](docs/adding-a-device.md).

## Aide et contribution

Ouvrez une issue dans ce dépôt. Voir aussi [CONTRIBUTING.md](CONTRIBUTING.md) et [SECURITY.md](SECURITY.md).

## Licence et crédits

Ohm est basé sur [Joule](https://github.com/DillanCidral/Joule), de DillanCidral, sous [AGPL-3.0](LICENSE).
Merci aussi aux personnes qui ont apporté du code et des traductions à Joule : [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme), ainsi qu’à Daniel Palma et Yim pour leurs idées.
Licences tierces : [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Ohm n’est lié à aucune des marques citées. Les noms et marques appartiennent à leurs propriétaires.
