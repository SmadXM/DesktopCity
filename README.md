# Desktop City

A cozy living isometric city-builder for Windows. Build and improve a little neighborhood, observe cars and pedestrians, watch the day-night cycle, and export your own town as local live wallpaper.

![Editor](docs/screenshots/editor-r4.png)

![Night wallpaper](docs/screenshots/city-night.png)

## Download for Windows x64

[Download the latest release](https://github.com/SmadXM/DesktopCity/releases/latest): select the self-contained MSI installer or the portable ZIP. The installer uses the current user's local Programs folder and adds a Start menu shortcut; uninstall via Windows Settings → Apps. No administrator account or external .NET runtime should be necessary. Builds are unsigned; check SHA256SUMS.txt before installing. Existing city saves are kept separately. No automatic wallpaper or startup changes.

## Build and run (v0.1.8)

Requires the .NET 10 SDK with Windows desktop support. No third-party NuGet packages.

```powershell
dotnet build src/DesktopCity/DesktopCity.csproj -c Release -o releases/0.1.8
.\PLAY_DESKTOP_CITY_0.1.8.cmd
```

Left click selects/builds, right drag pans, wheel zooms; Space pauses, Ctrl+S saves. Local time or manual time, traffic and pedestrian activity follow the daily rhythm. Settings are local to the app.

Select **Экспорт обоев** to create a fresh local web wallpaper pack from the current city, including unsaved edits. Import its `index.html` manually in Wallpaper Engine. The built-in example `WallpaperEngine/index.html` is a standalone original R1 demo. No automatic changes to Windows wallpaper, Explorer or startup. The WPF original artwork and the offline Canvas animation are included.

The native export, bitmap render and browser preview were verified. Actual Wallpaper Engine installation is optional and user-controlled.

## Architecture & editing

Eight selectable architectural presets per home, shop and office, with distinct rooftops, stepped silhouettes, storefronts, balconies and foliage. A tile retains its building kind and level when you change its appearance. Undo / redo last edits in this session (Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z). These variants survive local save and explicit wallpaper export.

![Architecture presets](docs/screenshots/variants.png)

The v0.1.5 editor uses a paper-and-sage visual language, custom vector construction icons and a live native preview of the selected architecture.


## Your cities

Choose **Мои города** to create and open a named local city with its own map and save. Riverside is the original layout; the garden city has a green central park and the harbor has an independent waterfront and denser skyline. Existing `city.json` remains the original riverside city. New named cities use separate files with unique IDs. Dirty changes are saved before switching; if saving fails, the current window remains open. City artwork, variants and layout are included in manual wallpaper export.

![Three districts](docs/screenshots/districts.png)

![City chooser](docs/screenshots/city-chooser.png)

## Weather moods

Choose clear, rain or snow independently of time of day. Rain uses wet asphalt and restrained reflections; snow changes actual ground, roof, foliage and path artwork. Lightweight animated precipitation is rendered on top without covering the city's details. Weather is saved separately for each city and sent to the local wallpaper pack on explicit export. It is an artistic preset, not a live weather forecast. The original clear mode remains the default.

![Weather moods](docs/screenshots/weather-gallery.png)

![Winter wallpaper](docs/screenshots/wallpaper-snow.png)

## Desktop composition

Before export, choose left/center/right composition, 75–125% scale and 25–100% visible traffic density, with a static preview of the actual current city. The exported local web wallpaper keeps the weather and edited map; it is not automatically applied to the desktop. [Installer build instructions](installer/README.md).

![Export preview](docs/screenshots/export-r7.png)

![Right-aligned wallpaper](docs/screenshots/right-wallpaper-r7.png)

The 0.1.8 release has original Desktop City branding, a seven-size Windows icon, matching in-app badge, and icon resources for the executable, Start menu shortcut and installer.

![Desktop City icon](src/DesktopCity/Assets/DesktopCity-icon-preview.png)
