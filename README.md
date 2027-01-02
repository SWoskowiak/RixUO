[![Build-Test](https://github.com/SWoskowiak/RixUO/actions/workflows/build-test.yml/badge.svg)](https://github.com/SWoskowiak/RixUO/actions/workflows/build-test.yml)
[![Release](https://github.com/SWoskowiak/RixUO/actions/workflows/release.yml/badge.svg)](https://github.com/SWoskowiak/RixUO/releases/latest)

# RixUO
![Brit bank in RixUO with snow on the ground](docs/images/snowy.png)

RixUO is a fork of ClassicUO. Its Windows and Linux builds are on the [release page](https://github.com/SWoskowiak/RixUO/releases/latest).
Extract them into a folder of their own: the ClassicUO launcher installs and updates the original client, not this one.

This is mostly aided in development in-tadem with AI tooling for coding. No AI was utilized for art or sound generation, which I am against. I also am a developer of 15 years so this is not exactly vibe coded from nothing.

This client adds the following features:

**Dynamic Lighting**
- Torches, lamps, windows and spells light walls, roofs and terrain by their shape
- Moving sun and moon with shadows from buildings, trees and characters
- Separate brightness settings for day and night

**Weather**
- Light and heavy rain and snow, with rain sounds that soften indoors
- Wet surfaces in the rain!
- Snow builds up on the ground, roofs and treetops, and melts around forges and campfires etc.! 

**Biomes**
- 13 biomes across the map, from arctic to desert, each with its own weather
- Everyone sees the same weather in the same place, with no server changes needed

**Effects**
- New particle effects for spells, fires, forges, chimneys and moongates
    - NOTE: Most of these effects are a WIP! You can toggle them off by category if you find them annoying. 

**Statics cache**
- Houses, doors, wall torches and other fixed items stay visible on wide screens once you have seen them, beyond the range the server sends
- Kept between sessions for each shard, and corrected when you get close. Turn it off or clear it under Options > RixUO Graphics

**Nameplates**
- Cleaner names and health bars
- Quick button to shear sheep
- Right-click a corpse to skin it, double-click hides to cut them into leather

**Fixes**
- More accurate clicking on items, (spider's silk is much easier to select)
- Multiple tile layering issues in ClassicUO fixed 
- Better linux support with fixes around case-sensitive file name loading

Most the above are _optional_ with the ability to toggle parts of them on and off or disable completely, all under Options > RixUO Graphics.

The login screen says when there is a newer build. To turn that off, set `"check_for_updates": false` in `settings.json`.

On Windows with more than one graphics card, Options > Video has the one to use at the top. It changes at the next start; if RixUO does not start with the card chosen, it goes back to the usual one by itself.

If the game stutters, type `-fps` in the chat: a window at the top right shows the last frames as a graph, and how long each pass and shader takes on the processor and the graphics card. Type it again to close it.

The builds are not code-signed, so Windows may show a warning the first time.

If you wish to support this project in anyway please send it to the classicUO team as this is entirely based off their efforts. 

ClassicUO team patreon
<br>&nbsp;&nbsp;[![Patreon](https://raw.githubusercontent.com/wiki/ocornut/imgui/web/patreon_02.png)](http://www.patreon.com/classicuo)

ClassicUO team paypal
<br>&nbsp;&nbsp;[![PayPal](https://www.paypalobjects.com/en_US/i/btn/btn_donate_LG.gif)](https://www.paypal.com/cgi-bin/webscr?cmd=_s-xclick&hosted_button_id=9ZWJBY6MS99D8)



## First start
Extract the zip into a folder of its own and start `ClassicUO.exe` (`./ClassicUO` on Linux). A setup window opens:
1. **Ultima Online folder:** it looks for the game by itself. If it does not find it, choose the folder with *Browse*.
2. **Server address and port:** your shard's website has them. An address such as `play.yourshard.com:2593` can be pasted in one piece.
3. **Options and macros:** if there is a ClassicUO or an older RixUO on the computer, it offers to copy them. Your account name and password are not copied, and the old client stays as it is.

To change any of it later, press *Setup* on the login screen, or start RixUO with `-setup`.

## Linux
1. Extract `RixUO-<version>-linux-x64.zip`.
2. Have the game files somewhere, for example where Wine installed them. **There is no need to rename anything**: RixUO finds the files whatever mix of upper and lower case they are in. Files that were already renamed for another client work too.
3. Start `./ClassicUO` and fill in the setup window. Or give it your values once, they are saved in `settings.json` when you close the client:
   ```
   ./ClassicUO -uopath "$HOME/.wine/drive_c/Program Files/Ultima Online 2D" -ip your.shard.address -port 2593
   ```
   If it says that the client version is invalid, add it, for example `-clientversion 5.0.6.5`.

**Razor (optional):** install your distribution's `mono-complete` package (`mono` and `libgdiplus` on Arch), extract Razor into `Data/Plugins`, and list it in `settings.json` with its path from there:
```
"plugins": ["Razor-x86-1.9.77.0/Razor.exe"]
```

**If it does not start:** run `./ClassicUO -startupcheck`, which names the library or file that is missing. To try the other graphics driver, add `-force_driver 1` (OpenGL) or `-force_driver 2` (Vulkan).

# Download & Play the original ClassicUO!
| Platform | Link |
| --- | --- |
| Browser | [Play!](https://play.classicuo.org) |
| Windows x64 | [Download](https://www.classicuo.eu/launcher/win-x64/ClassicUOLauncher-win-x64-release.zip) |
| Linux x64 | [Download](https://www.classicuo.eu/launcher/linux-x64/ClassicUOLauncher-linux-x64-release.zip) |
| macOS x64 | [Download](https://www.classicuo.eu/launcher/osx/ClassicUOLauncher-osx-x64-release.zip) |

Or visit the [ClassicUO Website](https://www.classicuo.eu/)

# Legal
The code itself has been written using the following projects as a reference:

* [OrionUO](https://github.com/hotride/orionuo)
* [Razor](https://github.com/msturgill/razor)
* [UltimaXNA](https://github.com/ZaneDubya/UltimaXNA)
* [ServUO](https://github.com/servuo/servuo)

Backend:
* [FNA](https://github.com/FNA-XNA/FNA)

This work is released under the BSD 4 license. In order to run this client you'll need to legally obtain a copy of the Ultima Online Classic Client.
Using a custom client to connect to official UO servers is strictly forbidden. I do not assume any responsibility of the usage of this client.

Ultima Online(R) © 2024 Electronic Arts Inc. All Rights Reserved.
