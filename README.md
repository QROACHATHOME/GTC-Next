# GTC-Next

**Game Theme Creator Next** turns HyperSpin 1 themes into videos any front end can play, and lets you build new game themes on a timeline. For Windows 10 and 11 (64-bit).

![The GTC-Next window with the example theme open](docs/images/main.png)

## Download
Get the latest version from **[Releases](https://github.com/QROACHATHOME/GTC-Next/releases/latest)**:

- **Setup** installs it for your Windows account, with a Start menu entry and an uninstaller. No administrator rights needed.
- **Portable** is a zip. Unpack it anywhere and run `GTC-Next.exe`; settings stay in that folder.

The files are not code-signed, so Windows may show "Windows protected your PC" the first time. Choose **More info ▸ Run anyway** if you trust the download.

GTC-Next needs [ffmpeg](https://ffmpeg.org), a free video tool. If it is missing, the app offers to install it for you.

## What it does
- **Convert** one theme or hundreds of HyperSpin 1 themes to MP4, with a queue you can pause or stop part-way.
- **Build and edit** themes with pictures, videos, text, sounds and particles, on a timeline with a live preview.
- **Categories** sort your themes by LaunchBox platform. Pick one above the theme list, or right-click themes to put them in your own category.
- **Reuse** themes: clone or rename one, and replace its pictures with a right-click. Originals are kept as a backup.
- **Animate** with animated GIFs, entrances, movement while on screen, exits, fades and keyframes.
- **Send** finished videos to LaunchBox / BigBox or HyperSpin 2. Videos that are replaced are kept as a backup.
- **Automate** everything from scripts, or ask Claude to build a theme for you.

## Help
The **[wiki](https://github.com/QROACHATHOME/GTC-Next/wiki)** has step-by-step instructions. Found a problem? [Open an issue](https://github.com/QROACHATHOME/GTC-Next/issues).

## Build from source
You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet publish src/ThemeStudio -c Release -o dist/app --self-contained true
```

For the installer, install [Inno Setup](https://jrsoftware.org/isinfo.php) and run `ISCC installer\GTC-Next.iss`.

## License
[MIT](LICENSE). Included components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

GTC-Next is an independent project. It is not made or endorsed by HyperSpin, LaunchBox or any game company. Game logos, artwork and videos belong to their owners, and none are included. The example theme, "Neon Drift", is made up for this project.
