# Pixeller

**A pixel-focused image editor for game textures and technical graphics.**

Pixeller is built for precise raster editing, where individual pixels and image properties matter more than photo retouching or complex color grading.

## Features

Pixeller is under active development. Current tools include:

- **Pencil** — draw individual pixels.
- **Eraser** — remove pixels.
- **Color Picker** — sample colors from the canvas.
- **Fill Tool** — fill enclosed areas.
- **Hand** — navigate the canvas.

## Installation

Pixeller ships as unsigned installers. Updates are manual: download and run the new package.

### Windows

1. Run `Pixeller-<version>-win-x64-Setup.exe` as administrator (accept the UAC prompt).
2. If SmartScreen warns about an unknown publisher, choose **More info** → **Run anyway**.
3. Pick the installation folder. Choose the **parent** folder, for example `D:\ProgramFiles\`, and the installer creates `D:\ProgramFiles\Pixeller\`.
4. The optional tasks — desktop shortcut, `.pxd` file association, and the **Edit in Pixeller** image context-menu verb — are pre-ticked and can be unticked individually. On Windows 11, **Edit in Pixeller** may appear under **Show more options**, and Pixeller is available under **Open with → Other options** for supported image formats.

To update, run the new Setup over the existing installation; the previous installation folder is reused and your settings are preserved (in-place upgrade). To uninstall, use **Apps & Features** in Windows Settings.

### Linux

- **Debian / Ubuntu:** install the `.deb` package:

  ```bash
  sudo apt install ./Pixeller-<version>-linux-x64.deb
  ```

- **AppImage:** make the file executable and run it:

  ```bash
  chmod +x Pixeller-<version>-linux-x64.AppImage
  ./Pixeller-<version>-linux-x64.AppImage
  ```

  The AppImage requires FUSE 2 (`libfuse2` on older distributions, `libfuse2t64` on Ubuntu 24.04+). If FUSE is unavailable, run it with `./Pixeller-<version>-linux-x64.AppImage --appimage-extract-and-run`. AppImageLauncher is optional and can integrate the AppImage into your application menu.

To update, install the new `.deb` with `sudo apt install ./Pixeller-<new-version>-linux-x64.deb` or replace the old AppImage file.

### macOS

1. Open the `.dmg`, drag `Pixeller.app` into **Applications**, then eject the disk image.
2. The app is unsigned, so Gatekeeper quarantines it on first launch. Right-click `Pixeller.app` → **Open** and confirm, or remove the quarantine attribute:

   ```bash
   xattr -dr com.apple.quarantine /Applications/Pixeller.app
   ```

3. The `osx-x64` build runs under Rosetta 2 on Apple Silicon Macs.

To update, open the new `.dmg`, drag the new `Pixeller.app` into **Applications**, and accept **Replace**.

### Settings

Settings are stored per user and are preserved across upgrades and uninstalls:

- **Windows:** `%APPDATA%\Pixeller\settings.json`
- **Linux:** `$XDG_CONFIG_HOME/Pixeller/settings.json` (defaults to `~/.config/Pixeller/settings.json`)
- **macOS:** `~/Library/Application Support/Pixeller/settings.json`

Deleting the per-user file restores the default settings on the next launch.

### `.pxd` files

`.pxd` is Pixeller's planned document format. It is currently only a placeholder association: the installers register `.pxd` files with Pixeller, but the app cannot save or open the format yet — opening a `.pxd` file launches Pixeller's normal empty start view.

## Supported Formats

PNG, JPEG, BMP, GIF, TIFF, SVG, DDS, WebP, AVIF, HEIF, TGA, PBM, QOI, DICOM, PDF, ICO

## Image Properties

Pixeller supports a range of image formats, pixel layouts, and encoding options.

- **Color modes:** RGB, RGBA, BGR, BGRA, ARGB, ABGR, RG, A, L, LA, Indexed, CMYK
- **Bit depths and pixel formats:** 1-bit, 2-bit, 4-bit, 8-bit, 16-bit, RGB565, ARGB1555, RGBA1010102
- **Alpha modes:** None, Straight, Premultiplied
- **TIFF compression:** None, LZW, Deflate, PackBits
- **Color families:** RGB, Grayscale, CMYK
- **Transfer functions:** sRGB, Linear, Gamma 2.2, Gamma 1.8

## Additional Features

Some are already implemented, while others are planned:

- Layers and merging
- Masks
- Filters and effects
- Image cropping

## Technology

- **Language:** C#
- **Framework:** .NET 11
- **UI:** Avalonia
- **Platforms:** Windows, macOS, Linux
- **App size:** Approximately 85 MB

## Screenshots

Screenshots will be added soon.
