<p align="center"><img src="docs/images/ohm-logo.png" alt="Ohm" width="96"></p>

<h1 align="center">Ohm</h1>

<p align="center"><strong>在 Windows 系統匣查看無線滑鼠、耳機、控制器與鍵盤的電量。</strong></p>

<p align="center"><a href="README.md">English</a> · <a href="README.tr.md">Türkçe</a> · <a href="README.pt-BR.md">Português</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.ru.md">Русский</a> · <strong>繁體中文</strong></p>

<p align="center"><img src="docs/images/ohm-panel.png" alt="Ohm 面板的深色與淺色主題，以及外觀設定頁（範例裝置）" width="100%"></p>

Ohm 是一款常駐在系統匣的 Windows 小程式，顯示無線裝置還剩多少電量。
它衍生自 DillanCidral 的 [Joule](https://github.com/DillanCidral/Joule)，並採用相同的 [AGPL-3.0](LICENSE) 授權。

> **狀態：預先發行版（beta）。** 目前只在一台 Windows 11 電腦上，搭配 SteelSeries Arctis Nova 5 與 VXE R1 PRO MAX 使用過。
> 其他大多數裝置尚未在 Ohm 上測試。

本頁為摘要，完整文件請見 [English](README.md)。
自 0.3.1 版起，應用程式已完整翻譯為繁體中文。較新的文字尚未經母語人士校閱。

## 主要功能

- **面板**：每個裝置都是一顆依電量填滿的電池，電量最低的排在最上面。
- **強調色**、淺色或深色主題、精簡面板。
- **剩餘時間**，以及在您選擇的電量**提醒拔除充電線**。
- 每 5 分鐘**自動更新**，遊戲或全螢幕時不會讀取。
- **螢幕邊緣小工具**、系統匣圖示，以及可選用的工作列指示器。
- **低電量警示**、連線通知與電量紀錄，紀錄只保存在您的電腦。
- 絕不顯示沒有實際讀到的數字。

## 下載

已發布的版本在本儲存庫的 [Releases](../../releases) 頁面，標示為 *Pre-release*。

- **Setup**（`Ohm-Setup-vX.Y.Z-win-x64.exe`）：只為目前使用者安裝，不需要系統管理員權限。
- **Portable**（`Ohm-Portable-vX.Y.Z-win-x64.zip`）：解壓縮後執行 `Ohm.exe`。

需要 Windows x64，組建 19041（Windows 10 2004）或更新版本。套件沒有數位簽章，SmartScreen 可能會警告：*其他資訊* → *仍要執行*。

## 裝置

完整清單（英文）：[docs/supported-devices.md](docs/supported-devices.md)。清單沿用自 Joule；除了上述兩個裝置，測試結果都來自 Joule，
尚未在 Ohm 上重新確認。新增裝置：[docs/adding-a-device.md](docs/adding-a-device.md)。

## 協助與貢獻

請在本儲存庫開啟 issue。另請參閱 [CONTRIBUTING.md](CONTRIBUTING.md) 與 [SECURITY.md](SECURITY.md)。

## 授權與致謝

Ohm 以 DillanCidral 的 [Joule](https://github.com/DillanCidral/Joule) 為基礎，採用 [AGPL-3.0](LICENSE) 授權。
同時感謝為 Joule 貢獻程式碼與翻譯的 [@Ali-Fani](https://github.com/Ali-Fani), [@BatuhanUyurca](https://github.com/BatuhanUyurca), [@DiogoLss](https://github.com/DiogoLss), [@mochi0820](https://github.com/mochi0820), [@TukaLeHibou](https://github.com/TukaLeHibou), [@wrldwideme](https://github.com/wrldwideme)，以及提供點子的 Daniel Palma 與 Yim。
第三方授權：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

Ohm 與文中提及的任何品牌皆無關聯。名稱與商標屬於各自的擁有者。
