# Install on fifine Control Deck (Windows)

Use this if your deck's software is **fifine Control Deck** or another brand's version of the same app, such as Mirabox.
To check, press `Win + R`, paste `%APPDATA%\HotSpot\StreamDock` and press Enter. If a folder opens, this is the right download. (`StreamDock` is just what the fifine app calls its folder.)

## Install

1. Download **FullScreenMedia-fifine.zip**, right-click it and choose **Extract All**.
2. Quit your deck software completely: right-click its icon in the system tray (bottom right) and choose **Quit**.
3. In the extracted folder, double-click **Install.bat**. If Windows shows a "protected your PC" message, that is because the plugin isn't code-signed. Only continue if you trust where you got it.
4. Open your deck software again.

**By hand instead:** copy the folder that ends in `fullscreenmedia.sdPlugin` into `%APPDATA%\HotSpot\StreamDock\plugins`, then restart the software.

## Use

1. Find **Full Screen Media** under **Monkey's Plugins** in the action list and drag it onto a button.
2. Click **Choose file...** and pick a picture, GIF or video.
3. Press the button on your deck to fill it. Press any key to go back.
4. For a video, tick **Sound** to play its sound through your PC. A **Volume** slider then appears below it, and each button keeps its own volume.

## Uninstall

Quit the deck software, open `%APPDATA%\HotSpot\StreamDock\plugins` and delete the folder that ends in `fullscreenmedia.sdPlugin`.

## Tested on

fifine D6 Pro (5x3 keys) with fifine Control Deck 3.10. Other decks that use the same app should work, because the full screen page is built to fit the connected deck, but they haven't been tested.
