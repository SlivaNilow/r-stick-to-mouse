# RStickMouse — правый стик как мышь

**[English](#english)** · Русский

Маленькая бесплатная утилита для Windows 10/11. Превращает правый стик XInput-геймпада в мышь **глобально**: работает в любом приложении, на рабочем столе и в играх, в том числе запущенных через лаунчер или `.bat`.

Главное: **нет двойного ввода**. Игра не получает движение правого стика, остальной геймпад (кнопки, триггеры, левый стик, вибрация) работает как обычно. Это бесплатная замена одной функции reWASD.

## Как это работает

```
настоящий геймпад ──(спрятан от игр через HidHide)──► RStickMouse
                                                      ├─► виртуальный Xbox 360 (ViGEmBus): кнопки, триггеры, левый стик, правый стик = 0
                                                      └─► мышь (SendInput или FakerInput): движение правого стика
```

Обычная программа не может запретить игре читать геймпад, поэтому нужны два бесплатных подписанных драйвера (reWASD ставит такие же, только свои):

- [ViGEmBus](https://github.com/nefarius/ViGEmBus) создаёт виртуальный геймпад Xbox 360, который видят игры;
- [HidHide](https://github.com/nefarius/HidHide) прячет настоящий геймпад от игр, а саму программу пускает к нему через белый список;
- [FakerInput](https://github.com/Ryochan7/FakerInput) ставится по желанию: это виртуальная мышь-драйвер для игр, которые игнорируют SendInput (например, из-за античита).

Оба обязательных драйвера ставятся кнопками прямо из программы.

## Установка

1. Скачай `RStickMouse.exe` со страницы [Releases](https://github.com/SlivaNilow/r-stick-to-mouse/releases/latest) и положи в любую папку на локальном диске. Это один файл, установка не нужна. Либо собери сам: запусти `build.cmd`, получится `bin\RStickMouse.exe`. Нужен только .NET Framework 4.8, который уже есть в Windows 10/11; SDK и Visual Studio не нужны.
2. Запусти `RStickMouse.exe` и подтверди запрос прав администратора. Они нужны для HidHide и чтобы мышь работала в играх, запущенных от администратора.
3. Если драйверов нет, откроется окно установки драйверов (**Driver setup**). Нажми **Install** у ViGEmBus и HidHide: программа скачает официальные установщики с GitHub и запустит их. После HidHide может понадобиться перезагрузка.
4. Готово: профиль включается сам при запуске, и правый стик сразу двигает курсор.

## Использование

Значок в трее (возле часов):

| Цвет | Состояние |
|---|---|
| зелёный | правый стик = мышь |
| синий | правый стик = обычный стик |
| оранжевый | ждёт геймпад / включается |
| серый | профиль выключен |
| красный | ошибка (см. журнал) |

- **Двойной клик** по значку включает или выключает профиль.
- **View + R3** на геймпаде на ходу переключают стик между мышью и обычным стиком, например для меню. Одна вибрация — мышь, две — стик.
- **Правый клик** открывает меню: настройки, установка драйверов, журнал, аварийный возврат геймпада, выход.

## Настройки

Интерфейс программы на английском, в скобках указаны названия некоторых пунктов.

- **Геймпад** (Gamepad): какой перехватывать (по умолчанию все найденные).
- **Эмуляция мыши правым стиком** (Right stick mouse emulation) и **Отключить правый стик в игре** (Disable right stick in game): две независимые галочки.
- **Скорость** по горизонтали и вертикали (точек в секунду при полном отклонении; по умолчанию 3800 и 1200), **мёртвая зона**, **кривая отклика**, **инверсия Y**.
- **Частота опроса** 250 / 500 / 1000 Гц.
- **Сочетание** для переключения стик ↔ мышь: View + R3, L3 + R3, View + Menu или выключено.
- **Вывод мыши**: Авто / SendInput / FakerInput.
- **Включать профиль при запуске** и **Запускать вместе с Windows** (через Планировщик заданий, без запроса UAC).

Справа в окне настроек видно положение стика и мёртвую зону в реальном времени.

Файлы программы лежат в `%APPDATA%\RStickMouse\`: `settings.ini` (настройки) и `log.txt` (журнал).

## Если программа упала и геймпад пропал из игр

Перед каждым изменением HidHide программа записывает, что именно меняет. Поэтому:

- при следующем запуске она сама вернёт всё, что спрятала;
- кнопка **Restore gamepad to games** в окне настроек (или тот же пункт в меню трея) делает это вручную;
- без запуска интерфейса: `RStickMouse.exe --restore` (или `restore.cmd`, если собирал из исходников).

Программа убирает только свои записи. Твои собственные настройки HidHide (например, оставшиеся от DS4Windows) она не трогает.

## Диагностика

```
bin\RStickMouse.exe --diag
```

Отчёт пишется в `%APPDATA%\RStickMouse\diag.txt`: драйверы, найденные геймпады, слоты XInput, конфиг HidHide. Права администратора не нужны.

## Ограничения

- Функция Steam «Xbox Extended Feature Support» умеет обходить HidHide и возвращать двойной ввод, её лучше выключить.
- Если игра не реагирует на мышь через SendInput, установи FakerInput и выбери его в настройках.
- Программа рассчитана на один геймпад; с несколькими она читает первый настоящий слот XInput.
- Проверено на 8BitDo Ultimate 2 Wireless (донгл 2.4G, режим XInput), Windows 11.

## Лицензия

[MIT](LICENSE)

---

## English

**RStickMouse** is a tiny free Windows 10/11 tray app that turns the right stick of an XInput gamepad into a mouse, **system-wide**: desktop, any app, and games started from launchers or `.bat` files.

The key point is **no double input**: the game never sees the right stick, while everything else (buttons, triggers, left stick, rumble) works as usual. It is a free replacement for this one feature of reWASD.

### How it works

```
real gamepad ──(hidden from games by HidHide)──► RStickMouse
                                                 ├─► virtual Xbox 360 pad (ViGEmBus): buttons, triggers, left stick, right stick = 0
                                                 └─► mouse (SendInput or FakerInput): right stick movement
```

A normal program cannot stop a game from reading a gamepad, so two free signed drivers are needed (reWASD ships its own equivalents):

- [ViGEmBus](https://github.com/nefarius/ViGEmBus) creates the virtual Xbox 360 pad that games see;
- [HidHide](https://github.com/nefarius/HidHide) hides the real pad from games, while the app itself is allow-listed and can still read it;
- [FakerInput](https://github.com/Ryochan7/FakerInput) is optional: a driver-level virtual mouse for games that ignore SendInput (e.g. some anti-cheats).

### Install

1. Download `RStickMouse.exe` from [Releases](https://github.com/SlivaNilow/r-stick-to-mouse/releases/latest) and put it in any folder on a local drive. It is a single file; nothing to install. Or build it yourself with `build.cmd` (uses the .NET Framework 4.8 compiler that ships with Windows; no SDK needed).
2. Run it and accept the admin prompt. Admin rights are needed for HidHide and so the mouse works in games running as administrator.
3. If the drivers are missing, a **driver setup** window opens. Click "Install" for ViGEmBus and HidHide: the app downloads the official installers from GitHub and runs them. HidHide may ask for a reboot.
4. Done: the profile turns on at startup and the right stick moves the cursor right away.

### Usage

The tray icon color shows the state: **green** — right stick is a mouse, **blue** — normal stick, **orange** — waiting for the pad, **gray** — off, **red** — error (see the log).

- **Double-click** the tray icon to turn the profile on/off.
- **View + R3** on the pad switches the right stick between mouse and normal stick on the fly (e.g. for menus). One rumble pulse = mouse, two = stick.
- **Right-click** for the menu: settings, driver setup, log, restore gamepad, exit.

### Settings

- **Gamepad** to take over (default: all physical pads found).
- **Right stick mouse emulation** and **Disable right stick in game**: two independent checkboxes.
- **Speed** X / Y (counts per second at full deflection; default 3800 / 1200), **deadzone**, **response curve**, **invert Y**, **polling rate** 250 / 500 / 1000 Hz.
- **Toggle combo**: View + R3, L3 + R3, View + Menu, or off.
- **Mouse output**: Auto / SendInput / FakerInput.
- **Enable profile on startup** and **Start with Windows** (Task Scheduler, no UAC prompt).
- **Restore gamepad to games** button.

The settings window shows the live stick position and the deadzone. Files live in `%APPDATA%\RStickMouse\` (`settings.ini`, `log.txt`).

### If the app crashed and the pad disappeared from games

The app journals every HidHide change before making it, so:

- simply start the app again: it undoes whatever it hid;
- or press **Restore gamepad to games** in the settings window or tray menu;
- or run `RStickMouse.exe --restore`.

Only the app's own HidHide entries are removed; your own HidHide config (e.g. left over from DS4Windows) is not touched.

### Diagnostics

`RStickMouse.exe --diag` writes a report to `%APPDATA%\RStickMouse\diag.txt` (drivers, detected pads, XInput slots, HidHide config). No admin needed.

### Limitations

- Steam's "Xbox Extended Feature Support" can bypass HidHide and bring double input back; turn it off.
- If a game ignores SendInput mouse movement, install FakerInput and select it in settings.
- Designed for one gamepad; with several, the first physical XInput slot is used.
- Tested with 8BitDo Ultimate 2 Wireless (2.4G dongle, XInput mode) on Windows 11.

### License

[MIT](LICENSE)
