# Obrez

[Русский](README.ru.md)

A very light video editor for Windows. Open one video, fix it, save it.

![Cutting a part out of a video](docs/trim-en.png)

## What it does

- **Trim.** Drag along the strip and press Cut. Click the empty spot to bring the part back.
- **Crop.** Move the frame or pick 16:9, 9:16, 1:1 or 4:5.
- **Draw.** Draw right on the video and choose when each line appears and disappears.
- **Sound.** Turn the original sound off, change its volume, or add your own audio.
- **Filters.** Brightness, contrast, saturation, black and white.

Your original file never changes. The result is always a new MP4.

| Draw | Crop |
|---|---|
| ![Drawing on a video](docs/draw-en.png) | ![Cropping to a square](docs/crop-en.png) |

## Install

Download a file from Releases:

- `Obrez-…-setup.exe` installs the app for your user. No administrator rights needed.
- `Obrez-…-portable.zip` needs no installation. Unpack it and run `Obrez.exe`.

You need 64-bit Windows 10 or 11. Everything else is included. The files are not signed, so Windows may show a warning on first launch.

## How light it is

Measured on a 1080p, 60 fps video on a 12-thread PC: about 0% CPU when paused, about 2% while playing, and about 230 MB of memory. Saving uses an NVIDIA graphics card when there is one, and the processor otherwise.

## Keys

| Key | Action |
|---|---|
| Space | Play or pause |
| ← → | Step one frame, with Shift one second |
| I, O | Set the start and the end |
| X | Mark a part from here to here, or cut the selected part |
| 1–5 | Switch tools |
| Delete | Remove the selected line or part |
| Ctrl+Z, Ctrl+O, Ctrl+S | Undo, open, save |

## Build

You need the .NET SDK 10 and ffmpeg in `PATH`.

```powershell
dotnet run --project src
```

To make the installer and the portable version, install Inno Setup 6 and run:

```powershell
.\build.ps1
```

Tests:

```powershell
dotnet run --project tests -c Release -- export
dotnet run --project tests -c Release -- ui
```

## Translate

All text is in [src/Strings.cs](src/Strings.cs), Russian and English side by side. Set `OBREZ_LANG` to `ru` or `en` to check a language.

## Third-party software

Releases include FFmpeg and .NET. See [THIRD-PARTY.md](THIRD-PARTY.md).

## License

[MIT](LICENSE)
