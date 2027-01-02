<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>Заряд беспроводной мыши, гарнитуры, геймпада и клавиатуры в области уведомлений Windows.</strong></p>

<p align="center"><a href="README.md">English</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.pt-BR.md">Português</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <strong>Русский</strong> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><img src="docs/images/ohm-panel.png" alt="Панель Ohm в тёмной и светлой теме и страница настроек внешнего вида (примеры устройств)" width="100%"></p>

Ohm — небольшое приложение для Windows, которое находится в области уведомлений и показывает, сколько заряда осталось у беспроводных устройств.
Оно основано на [Joule](https://github.com/DillanCidral/Joule) от DillanCidral и распространяется под той же лицензией [AGPL-3.0](LICENSE).

> **Статус: предварительная версия (бета).** Проверено на одном ПК с Windows 11, с SteelSeries Arctis Nova 5 и VXE R1 PRO MAX.
> Большинство других устройств с Ohm ещё не проверялось.

Эта страница — краткое описание. Полная документация: [English](README.md).
Начиная с версии 0.3.1 приложение полностью переведено на русский. Новые тексты ещё не проверял носитель языка.

## Что умеет

- **Панель**: каждое устройство — батарея, заполненная по уровню заряда; самые разряженные сверху.
- **Цвет акцента**, светлая или тёмная тема, компактная панель.
- **Оставшееся время** и **напоминание отключить зарядку** на выбранном уровне.
- **Автоматическое обновление** каждые 5 минут, но не во время игр и полноэкранного режима.
- **Виджет у края экрана**, значок в области уведомлений и дополнительный индикатор на панели задач.
- **Предупреждение о низком заряде**, уведомление о подключении и история заряда, которая хранится только на вашем ПК.
- Никогда не показывает число, которое не было прочитано.

## Скачать

Опубликованные версии находятся на странице [Releases](../../releases) этого репозитория с пометкой *Pre-release*.

- **Setup** (`Ohm-Setup-vX.Y.Z-win-x64.exe`): установка для текущего пользователя, права администратора не нужны.
- **Portable** (`Ohm-Portable-vX.Y.Z-win-x64.zip`): распакуйте и запустите `Ohm.exe`.

Нужна Windows x64, сборка 19041 (Windows 10 2004) или новее. У пакетов нет цифровой подписи, поэтому SmartScreen может показать
предупреждение: *Подробнее* → *Выполнить в любом случае*.

## Устройства

Полный список (на английском): [docs/supported-devices.md](docs/supported-devices.md). Он взят из Joule; кроме двух устройств, названных выше,
проверки относятся к Joule и с Ohm не повторялись. Как добавить устройство: [docs/adding-a-device.md](docs/adding-a-device.md).

## Помощь и участие

Создайте issue в этом репозитории. См. также [CONTRIBUTING.md](CONTRIBUTING.md) и [SECURITY.md](SECURITY.md).

## Лицензия и благодарности

Ohm основан на [Joule](https://github.com/DillanCidral/Joule) от DillanCidral, лицензия [AGPL-3.0](LICENSE).
Спасибо также авторам кода и переводов для Joule: [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme), а также Daniel Palma и Yim за идеи.
Лицензии сторонних компонентов: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Ohm не связан ни с одной из упомянутых марок. Названия и товарные знаки принадлежат их владельцам.
