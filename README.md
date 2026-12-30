# Desktop City

A cozy living isometric city-builder for Windows. Build and improve a little neighborhood, observe cars and pedestrians, watch the day-night cycle, and export your own town as local live wallpaper.

![Editor](docs/screenshots/editor.png)

![Night wallpaper](docs/screenshots/city-night.png)

## Build and run (v0.1.2)

Requires the .NET 10 SDK with Windows desktop support. No third-party NuGet packages.

```powershell
dotnet build src/DesktopCity/DesktopCity.csproj -c Release -o releases/0.1.2
.\PLAY_DESKTOP_CITY_0.1.2.cmd
```

Left click selects/builds, right drag pans, wheel zooms; Space pauses, Ctrl+S saves. Local time or manual time, traffic and pedestrian activity follow the daily rhythm. Settings are local to the app.

Select **Экспорт обоев** to create a fresh local web wallpaper pack from the current city, including unsaved edits. Import its `index.html` manually in Wallpaper Engine. The built-in example `WallpaperEngine/index.html` is a standalone original R1 demo. No automatic changes to Windows wallpaper, Explorer or startup. The WPF original artwork and the offline Canvas animation are included.

The native export, bitmap render and browser preview were verified. Actual Wallpaper Engine installation is optional and user-controlled.
