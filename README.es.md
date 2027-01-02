<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>La batería de tu ratón, auriculares, mando y teclado inalámbricos, en la bandeja de Windows.</strong></p>

<p align="center"><a href="README.md">English</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.pt-BR.md">Português</a> · <a href="README.fr.md">Français</a> · <strong>Español</strong> · <a href="README.ru.md">Русский</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><img src="docs/images/ohm-panel.png" alt="Panel de Ohm en tema oscuro y claro, y la página Apariencia (dispositivos de ejemplo)" width="100%"></p>

Ohm es una pequeña aplicación para Windows que se queda en la bandeja del sistema y muestra la batería que les queda a tus dispositivos inalámbricos.
Deriva de [Joule](https://github.com/DillanCidral/Joule), de DillanCidral, con la misma licencia [AGPL-3.0](LICENSE).

> **Estado: versión preliminar (beta).** Se ha usado en un solo PC con Windows 11, con unos SteelSeries Arctis Nova 5 y un VXE R1 PRO MAX.
> La mayoría de los demás dispositivos aún no se han probado con Ohm.

Esta página es un resumen. La documentación completa está en [English](README.md).
La aplicación está traducida al español a partir de la versión 0.3.1.

## Qué ofrece

- **Panel**: cada dispositivo es una batería que se llena según su carga, de la más baja a la más alta.
- **Color de énfasis**, tema claro u oscuro y panel compacto.
- **Tiempo restante** y **recordatorio para desenchufar** al nivel que elijas.
- **Actualización automática** cada 5 minutos, nunca durante un juego ni en pantalla completa.
- **Widget lateral**, icono en la bandeja e indicador opcional en la barra de tareas.
- **Aviso de batería baja**, avisos de conexión e historial de batería, guardado solo en tu PC.
- Nunca muestra un número que no se haya leído.

## Descarga

Las versiones publicadas están en la página [Releases](../../releases) de este repositorio, marcadas como *Pre-release*.

- **Setup** (`Ohm-Setup-vX.Y.Z-win-x64.exe`): se instala para tu usuario, sin permisos de administrador.
- **Portable** (`Ohm-Portable-vX.Y.Z-win-x64.zip`): extrae el archivo y ejecuta `Ohm.exe`.

Hace falta Windows x64, compilación 19041 (Windows 10 2004) o posterior. Los paquetes no están firmados, así que SmartScreen puede mostrar
un aviso: *Más información* → *Ejecutar de todas formas*.

## Dispositivos

Lista completa (en inglés): [docs/supported-devices.md](docs/supported-devices.md). Procede de Joule; salvo los dos dispositivos citados
arriba, las pruebas son las de Joule y no se han repetido con Ohm. Para añadir uno: [docs/adding-a-device.md](docs/adding-a-device.md).

## Ayuda y contribuciones

Abre una issue en este repositorio. Consulta también [CONTRIBUTING.md](CONTRIBUTING.md) y [SECURITY.md](SECURITY.md).

## Licencia y créditos

Ohm se basa en [Joule](https://github.com/DillanCidral/Joule), de DillanCidral, con licencia [AGPL-3.0](LICENSE).
Gracias también a quienes aportaron código y traducciones a Joule: [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme), y a Daniel Palma y Yim por sus ideas.
Licencias de terceros: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Ohm no está vinculado a ninguna de las marcas citadas. Los nombres y las marcas pertenecen a sus propietarios.
