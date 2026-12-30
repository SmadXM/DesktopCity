# Desktop City

A cozy living isometric city-builder for Windows. Build and improve a little neighborhood, observe cars and pedestrians, watch the day-night cycle, and export your own town as local live wallpaper.

![Editor](docs/screenshots/editor-r4.png)

![Night wallpaper](docs/screenshots/city-night.png)

## Build and run (v0.1.4)

Requires the .NET 10 SDK with Windows desktop support. No third-party NuGet packages.

```powershell
dotnet build src/DesktopCity/DesktopCity.csproj -c Release -o releases/0.1.4
.\PLAY_DESKTOP_CITY_0.1.4.cmd
```

Left click selects/builds, right drag pans, wheel zooms; Space pauses, Ctrl+S saves. Local time or manual time, traffic and pedestrian activity follow the daily rhythm. Settings are local to the app.

Select **Экспорт обоев** to create a fresh local web wallpaper pack from the current city, including unsaved edits. Import its `index.html` manually in Wallpaper Engine. The built-in example `WallpaperEngine/index.html` is a standalone original R1 demo. No automatic changes to Windows wallpaper, Explorer or startup. The WPF original artwork and the offline Canvas animation are included.

The native export, bitmap render and browser preview were verified. Actual Wallpaper Engine installation is optional and user-controlled.

## Architecture & editing

Eight selectable architectural presets per home, shop and office, with distinct rooftops, stepped silhouettes, storefronts, balconies and foliage. A tile retains its building kind and level when you change its appearance. Undo / redo last edits in this session (Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z). These variants survive local save and explicit wallpaper export.

![Architecture presets](docs/screenshots/variants.png)

The v0.1.4 editor uses a paper-and-sage visual language, custom vector construction icons and a live native preview of the selected architecture.

