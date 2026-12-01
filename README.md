# MusicFlyout

Лёгкий Windows 10/11 медиа-флайаут в стиле Fluent Design с приоритетной поддержкой **Yandex Music (и YandexMusicMod)**, браузеров и системной громкости.

## Возможности

- **Умный выбор источника (WinRT SMTC):** автоматически переключается на играющую Яндекс Музыку (`ru.yandex.desktop.music.mod`), браузеры (Chrome, Edge, Яндекс Браузер, Firefox) или любой другой плеер.
- **Перехват медиа-клавиш (`Fn + F6..F8`, `VK_MEDIA_*`, `WM_APPCOMMAND`):** принудительно направляет команды переключения трека в выбранную сессию + настраиваемые запасные хоткеи и живой лог клавиш.
- **Таймлайн и перемотка:** отображение текущего времени и перемотка трека прямо из флайаута или главного окна.
- **Акцентный цвет из обложки:** адаптивная обводка карточки и полосы громкости.
- **Закрепление (Pin) и перетаскивание:** режим мини-плеера поверх окон с сохранением позиции на экране.
- **Подавление стандартного OSD громкости Windows 11:** перехват `VK_VOLUME_*` с управлением через Core Audio (`NAudio`).
- **Мини-попап для Lock-клавиш:** компактное уведомление по центру внизу экрана при нажатии `Caps Lock`, `Num Lock` и `Scroll Lock`.
- **Системный трей и автозапуск:** сворачивание в трей, Single Instance с активацией окна при повторном запуске, автозапуск через `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

## Стек

- .NET 8 (`net8.0-windows10.0.19041.0`)
- WPF + [WPF-UI](https://github.com/lepoco/wpfui) `3.0.5`
- [NAudio](https://github.com/naudio/NAudio) `2.2.1`
- Нативный WinRT `GlobalSystemMediaTransportControlsSessionManager`

## Сборка

```powershell
# Обычная сборка (требует .NET 8 Desktop Runtime)
dotnet build -c Release

# Автономный single-file .exe (не требует .NET на целевом ПК)
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```
