# Rainbow 🌈

A lightweight Windows utility that colorizes any window's title bar with a single drag-and-drop.

## Features

- **Drag & Drop Coloring** — Drag the crosshair onto any window to apply a color to its title bar
- **DWM + Overlay** — Uses native DWM caption color when supported, falls back to a transparent overlay
- **Color Palette** — Hover over the color swatch to pick from a full palette
- **System Tray** — Lives in the system tray, minimal footprint
- **Persistent** — Colors survive window focus changes and are re-applied automatically

## Usage

1. Run `Rainbow.exe`
2. The tool appears as a small floating bar near the top-right of your screen
3. Pick a color by hovering over the colored square on the left
4. Drag the `⊞ Drag` area onto any window — the title bar turns your chosen color
5. Minimize or close the tool to send it to the system tray

## Requirements

- Windows 10/11 (x64)
- .NET 8.0 Runtime (or use the self-contained release)

## Building

```bash
dotnet build -c Release
dotnet publish -c Release -o bin/release
```
