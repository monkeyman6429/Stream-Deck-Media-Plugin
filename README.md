# Full Screen Media for stream decks

Put a **picture, GIF or video** on a button. Press it and it fills your **whole deck**, covering every icon on the page. Press any key and your buttons come back.

![A deck with 15 buttons. Pressing one fills the whole deck with an animated sunset, and pressing any button brings the buttons back.](docs/deck-demo.gif)

- The button itself shows a small, moving preview.
- Fill, show all, or stretch to fit.
- Optional video sound through your PC, with a volume slider for each button.
- Windows 10 and 11. Nothing else to install.

## What happens when you press it

- **Any button takes you back.** While the picture, GIF or video is full screen, press any button on the deck to return to the page you were on. That press only closes the full screen, so it won't set off the button underneath.
- **Your buttons are safe.** Full screen covers every button on the page, but only while it's showing. It doesn't permanently change any button's icon or what it does.

## Supported files

| Type | Formats |
| --- | --- |
| **Pictures** | JPG / JPEG, PNG, BMP, WebP (still pictures) |
| **Animated** | GIF |
| **Videos** | MP4, M4V, MOV, MKV, WebM, AVI, WMV, MPG / MPEG, 3GP |

All of these were tested on Windows 11. Videos use the codecs built into Windows, so a video may not play if your PC is missing the one it needs (HEVC / H.265 is the most common). If that happens, convert it to a normal H.264 MP4. Copy-protected (DRM) videos won't play.

## Download

Pick your deck software. Each folder has the file and its own instructions.

| Your software | Download and instructions | Status |
| --- | --- | --- |
| **fifine Control Deck** | [downloads/fifine](downloads/fifine) | Tested on a fifine D6 Pro |
| **Mirabox** and other software based on the same app as fifine | [downloads/fifine](downloads/fifine) | Should work, not tested |
| **Elgato Stream Deck** (15 keys, Mini, XL) | [downloads/elgato](downloads/elgato) | Tested in a simulator only |
| OpenDeck | Not supported | OpenDeck doesn't let plugins switch profiles, which full screen needs |

You can also get both files from the [latest release](https://github.com/monkeyman6429/Stream-Deck-Media-Plugin/releases/latest).

To download a file on GitHub, click it and then click the **download** button (the arrow pointing down).

## Or let Claude install it

Send the downloaded file to Claude and tell it to install it into your software. Claude needs access to your computer for this, so use the Claude desktop app (Code tab) or Claude Code. You can paste this:

> Install this stream deck plugin into my deck software. https://github.com/monkeyman6429/Stream-Deck-Media-Plugin Look at what's in the file first, find out which deck software I have, follow the README for it, and ask me before closing my deck software.

## Good to know

- Buttons point to your original file. If you move or delete it, choose it again.
- The picture is split by the gaps between the keys. The part behind the gaps is left out so lines stay straight.
- Problems? Look at `plugin.log` in the plugin's folder.

## Build it yourself

Run this in the project folder. It uses the C# compiler that comes with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

`src/FullScreenMedia.cs` is the plugin, `src/VideoMedia.cs` plays video, and `src/inspector.html` is the settings panel.

This is a fan-made project. It isn't affiliated with fifine, Mirabox, Elgato or Anthropic.

## License

[MIT](LICENSE)
