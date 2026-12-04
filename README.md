# Dota Font Tool

Свой шрифт в Dota 2 за пару кликов. / Your own font in Dota 2 in a couple of clicks.

**[⬇ Скачать / Download](../../releases/latest)** — `DotaFontTool.exe`, Windows 10/11, ничего устанавливать не нужно / no install needed.

Автор / Author: **tokyoswift** —
[YouTube](https://www.youtube.com/@tokyoswift24) ·
[Twitch](https://www.twitch.tv/tokyoswift24) ·
[Telegram](https://t.me/tokyoswift24) ·
[Донат / Donate](https://www.donationalerts.com/r/tokyoswift)

---

## RU

Dota 2 берёт шрифт интерфейса из двух файлов — `Radiance-Light` и `Reaver-Regular`. Программа берёт любой твой `.ttf` или `.otf`, переименовывает его как нужно игре и кладёт в `dota 2 beta\game\dota\panorama\fonts`.

- **Библиотека шрифтов** — добавленные шрифты и их настройки сохраняются, поставить снова можно в один клик.
- **Размер, сдвиг вверх/вниз, расстояние между буквами** — с живым предпросмотром.
- **Высота строки** — «Авто» сама выравнивает текст по центру строки, чтобы ничего не обрезалось. Можно оставить как в шрифте или задать метрики вручную.
- **Чистая папка** — в папке шрифтов остаются только два нужных файла, всё лишнее уходит в резервную копию.
- **Вернуть стандартный шрифт** — одной кнопкой.
- Русский и английский интерфейс.

### Как пользоваться
1. Скачай `DotaFontTool.exe` из [релизов](../../releases/latest) и запусти.
2. Перетащи в окно файл шрифта (`.ttf` или `.otf`).
3. Подстрой размер, если нужно, и нажми **«Установить»**.
4. Перезапусти Доту.

> Windows может показать окно «Windows защитила ваш компьютер» — у программы нет платной цифровой подписи. Нажми «Подробнее» → «Выполнить в любом случае». Исходный код открыт — его можно проверить.

Шрифты, которые ты добавляешь, принадлежат их авторам — проверяй лицензию шрифта, прежде чем делиться им.

## EN

Dota 2 loads its UI font from two files, `Radiance-Light` and `Reaver-Regular`. The app takes any `.ttf` or `.otf`, renames it the way the game expects and puts it into `dota 2 beta\game\dota\panorama\fonts`.

- Font library that remembers your fonts and settings
- Letter size, vertical shift and letter spacing with a live preview
- Automatic line-height fix so text is centered and never cut off
- Keeps only the two needed files in the font folder (extras are backed up)
- One-click restore of the default font
- Russian and English UI

**Usage:** download `DotaFontTool.exe` from [Releases](../../releases/latest), drop a font file into the window, adjust if needed, click **Install**, restart Dota.

> Windows SmartScreen may warn about an unsigned app: click "More info" → "Run anyway". The source code is open for review.

---

## Сборка / Building

Программа — WPF на .NET Framework 4.x, собирается встроенным в Windows `csc.exe`. Шрифты обрабатывает [fontTools](https://github.com/fonttools/fonttools), который работает во встроенном Python.

The app is WPF on .NET Framework 4.x, built with the `csc.exe` that ships with Windows. Fonts are processed by [fontTools](https://github.com/fonttools/fonttools) running in an embedded Python.

1. Make `runtime.zip`: unpack [python-3.12.10-embed-amd64.zip](https://www.python.org/ftp/python/3.12.10/python-3.12.10-embed-amd64.zip), add `fontTools` from the [fonttools 4.58.5 wheel](https://pypi.org/project/fonttools/4.58.5/) into it, put the Python and fontTools license texts into `licenses\`, and zip the folder contents as `runtime.zip` next to this README.
2. Build:

```powershell
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$fonts = 'Regular','Medium','SemiBold','Bold' | % { "/resource:src\fonts\InterTight-$_.ttf,InterTight-$_.ttf" }
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /out:DotaFontTool.exe /win32icon:src\icon.ico `
  /resource:src\MainWindow.xaml,MainWindow.xaml /resource:dota_fonts.py,dota_fonts.py /resource:runtime.zip,runtime.zip `
  $fonts /resource:src\fonts\InterTight-OFL.txt,InterTight-OFL.txt `
  "/r:$fw\WPF\PresentationFramework.dll" "/r:$fw\WPF\PresentationCore.dll" "/r:$fw\WPF\WindowsBase.dll" `
  "/r:$fw\System.Xaml.dll" "/r:$fw\System.Web.Extensions.dll" "/r:$fw\System.Drawing.dll" `
  "/r:$fw\System.IO.Compression.dll" "/r:$fw\System.IO.Compression.FileSystem.dll" `
  "/r:$fw\WPF\UIAutomationProvider.dll" "/r:$fw\WPF\UIAutomationTypes.dll" src\App.cs
```

## Сторонние компоненты / Third-party

- [Python](https://www.python.org/) — PSF License
- [fontTools](https://github.com/fonttools/fonttools) — MIT License
- [Inter Tight](https://github.com/rsms/inter) — SIL Open Font License 1.1 (`src/fonts/InterTight-OFL.txt`)

Не связано с Valve Corporation. Dota 2 — товарный знак Valve. / Not affiliated with Valve Corporation. Dota 2 is a trademark of Valve.

© 2026 tokyoswift
