<p align="center">
    <img src="https://i.imgur.com/CgpwyIQ.png" width="190" height="200" >
</p>

An open source implementation of the Ultima Online Classic Client.

Individuals/hobbyists: support continued maintenance and development via the monthly Patreon:
<br>&nbsp;&nbsp;[![Patreon](https://raw.githubusercontent.com/wiki/ocornut/imgui/web/patreon_02.png)](http://www.patreon.com/classicuo)

Individuals/hobbyists: support continued maintenance and development via PayPal:
<br>&nbsp;&nbsp;[![PayPal](https://www.paypalobjects.com/en_US/i/btn/btn_donate_LG.gif)](https://www.paypal.com/cgi-bin/webscr?cmd=_s-xclick&hosted_button_id=9ZWJBY6MS99D8)

<a href="https://discord.gg/VdyCpjQ">
<img src="https://img.shields.io/discord/458277173208547350.svg?logo=discord"
alt="chat on Discord"></a>

[![Build-Test](https://github.com/SWoskowiak/RixUO/actions/workflows/build-test.yml/badge.svg)](https://github.com/SWoskowiak/RixUO/actions/workflows/build-test.yml)
[![Release](https://github.com/SWoskowiak/RixUO/actions/workflows/release.yml/badge.svg)](https://github.com/SWoskowiak/RixUO/releases/latest)

# Introduction
ClassicUO is an open source implementation of the Ultima Online Classic Client. This client is intended to emulate all standard client versions and is primarily tested against Ultima Online free shards.

The client is currently under heavy development but is functional. The code is based on the [FNA-XNA](https://fna-xna.github.io/) framework. C# is chosen because there is a large community of developers working on Ultima Online server emulators in C#, because FNA-XNA exists and seems reasonably suitable for creating this type of game.

![screenshot_2020-07-06_12-29-02](https://user-images.githubusercontent.com/20810422/208747312-04f6782f-3dc8-4951-b0a0-73d2305bbfca.png)


ClassicUO is natively cross platform and supports:
* Browser [Chrome]
* Windows [DirectX 11, OpenGL, Vulkan]
* Linux   [OpenGL, Vulkan]
* macOS   [Metal, OpenGL, MoltenVK]

# RixUO
RixUO is a fork of ClassicUO. Its Windows, Linux and macOS builds are on the [release page](https://github.com/SWoskowiak/RixUO/releases/latest).
Extract them into a folder of their own: the ClassicUO launcher installs and updates the original client, not this one.

This is mostly aided in development in-tadem with AI tooling for coding. No AI was utilized for art or sound generation which I am against. I also am a developer of 15 years so this is not exactly vibe coded from nothing.

This client adds the following features:

* Dynamic 3D-style Lighting System - Lights mostly follow the shape of the world
    * Day-Night lighting and shadows

* Enhanced Weather effects
    * Rain
        * light/heavy rain - cozy rain ambience when indoors
    * Snow
        * light/heavy snow - snow lightly sticks to the ground 

* Enhanced nameplates
    * more game friendly health bars and names displayed
    * quick options for skinning and cutting hides (provided you have the required items on you)

The login screen says when there is a newer build. To turn that off, set `"check_for_updates": false` in `settings.json`.

The builds are not code-signed, so Windows may show a warning the first time.

If you wish to support this project in anyway please send it to the classicUO team as this is entirely based off their efforts. 

## Linux
1. Extract `RixUO-<version>-linux-x64.zip`.
2. Have the game files somewhere, for example where Wine installed them. **There is no need to rename anything**: RixUO finds the files whatever mix of upper and lower case they are in. Files that were already renamed for another client work too.
3. Start it once with your own values. They are saved in `settings.json` when you close the client, and after that `./ClassicUO` is enough:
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

# How to generate a release build
```
git clone --recursive https://github.com/ClassicUO/ClassicUO.git
cd ClassicUO/scripts
bash build-naot.sh
```
Binaries available in `bin/dist` folder
> [!WARNING] 
> To execute .sh scripts on Windows, use Git Bash which can be installed with Git itself: https://git-scm.com/download/win

# Contribute
Everyone is welcome to contribute! The GitHub issues and project tracker are kept up to date with tasks that need work.

# Legal
The code itself has been written using the following projects as a reference:

* [OrionUO](https://github.com/hotride/orionuo)
* [Razor](https://github.com/msturgill/razor)
* [UltimaXNA](https://github.com/ZaneDubya/UltimaXNA)
* [ServUO](https://github.com/servuo/servuo)

Backend:
* [FNA](https://github.com/FNA-XNA/FNA)

This work is released under the BSD 4 license. This project does not distribute any copyrighted game assets. In order to run this client you'll need to legally obtain a copy of the Ultima Online Classic Client.
Using a custom client to connect to official UO servers is strictly forbidden. We do not assume any responsibility of the usage of this client.

Ultima Online(R) © 2024 Electronic Arts Inc. All Rights Reserved.
