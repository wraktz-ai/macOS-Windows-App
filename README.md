# LiquidShell

A Mac style shell for Windows 11: Dynamic Island, glass dock, menu bar, Control Center, widgets and Spotlight.

Everything is drawn with springs, live glass and real motion blur, and your other programs' windows get motion blur too.
Written in C# and WPF with no third-party packages.

## Build and run

You need Windows 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In PowerShell:

```powershell
git clone https://github.com/wraktz-ai/macOS-Windows-App.git
cd macOS-Windows-App
powershell -ExecutionPolicy Bypass -File .\build.ps1
.\app\LiquidShell.exe
```

| Command | What it does |
| --- | --- |
| `build.ps1` | Builds into `app` |
| `build.ps1 -Install` | Also copies it to `LiquidShell` in your user folder and keeps the settings already there |
| `build.ps1 -SelfContained` | Makes a copy that runs without .NET installed |

Quit LiquidShell before you rebuild. Settings are stored in a `data` folder next to the app.

**It hides the Windows taskbar while it runs** and puts it back when it quits. If the taskbar is ever missing, run `LiquidShell.exe --restore`.

## Using it

| Action | How |
| --- | --- |
| Open the island | Click it, or Ctrl+Alt+I |
| Move the island | Drag it to any screen edge, or right-click it |
| Change volume | Scroll on the closed island |
| Change page | Swipe or scroll on the open island, or click the icons |
| Control Center | Switches icon in the menu bar, or Ctrl+Alt+C |
| Expand a control | Press and hold it, or right-click it |
| Edit controls | Plus button, or press and hold an empty spot. Drag to move, corner to resize |
| Widgets | Click the clock |
| Spotlight | Alt+Space, or the search icon. Finds apps, windows and settings, and does sums |
| Apps | First dock icon, or Ctrl+Alt+A |
| Reorder or remove dock icons | Drag along the dock, or away from it |
| Change a dock icon's picture | Right-click it, then Change Icon |
| Show the Windows taskbar | Ctrl+Alt+T |
| Settings and looks | Logo menu, then LiquidShell Settings |
| Quit | Logo menu, then Quit LiquidShell |

Commands for shortcuts or a Stream Deck, sent to the running app: `--control [module]`, `--today`, `--edit [widgets]`, `--spotlight [text]`, `--apps`,
`--island [media|call|timer|shelf|stats]`, `--side [top|bottom|left|right]`, `--dock [left|bottom|right]`, `--look [liquidglass|iphone|macbook|clear|midnight|tinted]`,
`--taskbar`, `--settings`, `--timer <minutes>`, `--mute`, `--deafen`, `--leave`, `--playpause`, `--next`, `--previous`, `--shuffle`, `--repeat`, `--seek <percent>`, `--unlock`, `--quit`. `--autostart on|off` works without the app running.

## Widgets

Date, clock, calendar, activity rings, media, battery, world clock, countdown, to-do list, weather and Steam, among others. Add them with the plus button in the Today panel.

Some read their content from `data\settings.json`. Quit the app before you edit it:

- `WorldClocks`: a list of `"Label|Windows time zone id"`
- `CountdownName` and `CountdownDate`
- `Todo`: a list of lines
- `Latitude` and `Longitude` for the weather, which stays off until you fill them in

## Motion blur

Settings, Motion has the strength and a separate switch for other programs' windows. Those blur while they are dragged, resized, snapped, maximized or opened.
Windows draws the blur itself on the graphics card. Nothing is injected into other programs. Minimizing, closing and full screen games are left alone.

## What it sends over the internet

- Weather, only if you set a location: your coordinates go to [Open-Meteo](https://open-meteo.com).
- Discord, only if you link your account: sign-in and profile pictures. The keys are encrypted with your Windows account and stay in `data`.

Nothing else, and there is no tracking. Searching the web from Spotlight opens your browser.

## Discord calls

Calls appear on their own, with the channel name and the time. Mute, deafen and leave press Discord's own buttons, so Discord and the island always agree. If Discord has been in the tray since it started, the first press opens its window.
**Turn on mic** appears when the microphone Discord is using is off in Windows, which Discord's own mute button cannot fix.
Linking your account in Settings is optional. It adds who is in the call, who is talking, and message notifications, which have their own switch there.

## If something looks wrong

`--bench` plays every animation and logs how evenly its frames arrive. `--trace 30` logs every change of song and call for 30 seconds, and `--measure 5` logs frame rates, timings and memory. They all write to `data\log.txt` next to the app.

## Contributing

Issues and pull requests are welcome. The code is in four folders: `Core` (glass, motion, settings), `Services` (media, Discord, audio, system), `Shaders` and `Windows` (the panels).
Compiled shaders are included, so you only need the Windows SDK if you change the `.hlsl` files.

## License

[MIT](LICENSE). Third-party work is listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

This is an independent project. It is not made or endorsed by Apple, Microsoft, Discord, Spotify or Valve, and their names belong to them.
