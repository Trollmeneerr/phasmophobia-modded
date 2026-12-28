# Phasmophobia Mods

Build your own maps, hunt new ghosts, and play with friends, **with custom server support**: host your own with
[Phasmophobia Custom Server](https://github.com/Trollmeneerr/Phasmophobia-Custom-Server). All mods come in one package with a launcher.

**[Download](../../releases)** · **[Install](#install)** · **[Play with friends](#play-with-friends)** · **[Make maps with AI](#make-maps-with-ai)** · **[Problems](#problems)** · **[Remove](#remove)**

For Phasmophobia **0.21.1.0** on Steam. This is a beta, so expect some bugs.

> **Warning: flashing lights.** The lights flash during hunts. To change that: Mod Manager > Settings > **Lights during a hunt** > Calm or Off.

## The mods

| Mod | What it does |
|---|---|
| **Map Maker** | Build your own house with rooms, doors and furniture from the game, and hunt ghosts in it |
| **Custom Ghosts** | Three new ghosts: Hundun, Jibakurei and Dybbuk, each with its own evidence and journal page |
| **Custom Cassettes** | Your own songs on tapes, on maps with a cassette player |
| **Ghost Hunting Song** | The ghost plays a song while it hunts, and the lights move with it |
| **Phasmophobia QOL** | Six small improvements: ghosts in release order in the journal, better ghost walking on event maps, hidden prestige buttons, realistic sound, faster cameras and smoother frames |
| **Smoother Multiplayer** | Less work for your PC when you play with others |
| **Mod Manager** | Switch mods on and off and change their settings, in your journal |
| **Private Server** | Connects you to your own server and blocks the official ones |
| **Offline Bypass** | Lets the game run with mods, and never on the official servers |

Two handmade maps are included: **OliveTown StreetHouse** and **Maxstreet House**. The other ready-made maps are made with AI and are kind of bad.

No songs are included. Put your own `.mp3` files in `UserData/CustomCassettes`.

## Install

1. Install [Microsoft's .NET 6 runtime](https://aka.ms/dotnet/6.0/dotnet-runtime-win-x64.exe), if you don't have it.
2. Close the game. **[Download](../../releases)** the newest `Phasmophobia-Modded` zip and unzip it.
3. In Steam, right-click Phasmophobia > **Manage** > **Browse local files**.
4. Drag everything from the zip into that folder.
5. Start **`Phasmophobia Modded.exe`** and click **Play**.

The first start takes several minutes and needs internet. Don't close it.

## Official games

With the mods on, the game can't reach the official servers, also when you start it from Steam. To play official games, click **Play without mods** in the launcher. **Play** brings the mods back.

The mods have their own save. It starts as a copy of yours, and after that the two stay separate.

## Play with friends

1. One of you hosts a server, with the separate download [Phasmophobia Custom Server](https://github.com/Trollmeneerr/Phasmophobia-Custom-Server/releases). Its page has a [list of versions that work together](https://github.com/Trollmeneerr/Phasmophobia-Custom-Server#compatibility).
2. Everyone installs the same version of the mods, on the same game version.
3. Everyone clicks **Change** next to **Server** in the launcher, pastes the invite from the host and clicks **Save**. The password is in it.
4. Click **Play**, then **Multiplayer** in the game. One player creates a lobby and the others join.

Everyone has to own the game on Steam.

## Updates

Download the newest zip and drag it into the game folder again. Choose **Replace** when Windows asks. Your own maps, songs, settings and save stay. Did you change one of the two included maps? Save it under another name first, because the zip replaces it.

Do you know someone who shares updates online? Put their address in the launcher under **Settings > Updates**, and you can update there.

## Problems

| Problem | Try this |
|---|---|
| The game doesn't open, or a .NET message appears | Install the [.NET 6 runtime](https://aka.ms/dotnet/6.0/dotnet-runtime-win-x64.exe) |
| "Your Phasmophobia version is different" | The game was updated and the mods weren't yet. Wait for a new version, and use **Play without mods** until then |
| The launcher doesn't find the game | All files must be next to `Phasmophobia.exe`, not in a folder inside it |
| Can't connect to the server | Paste the whole invite again, and ask the host if the server is on. **Status** in Mod Manager > Settings says what is wrong |
| "Another server" | Ask the host if the server was reinstalled. If not, somebody may be posing as it, so don't connect |

Something else? Look in `Manual.html`, which is in the zip.

## Remove

Close the game. In the game folder, delete:

- `version.dll` (or `version.dll.off`), `Phasmophobia Modded.exe`, `Manual.html`, `README - Phasmophobia Modded.txt` and `game-version.txt`
- the folders `MelonLoader`, `Mods`, `Plugins` and `UserLibs`

`UserData` has your maps and songs, and `ModdedSave` has your modded progress. Keep or delete those yourself.

## Make maps with AI

[MAPMAKER.md](MAPMAKER.md) is a guide for AI agents, such as Claude Code. With it, an agent can create example maps for Phasmophobia: it researches real houses online, designs the rooms, furnishes them, and checks the result.

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) and download this repository.
2. Open the folder in your AI agent and ask, for example: *"Read MAPMAKER.md and make a 1970s family house with three bedrooms."*
3. Close the game and put the finished `.json` file in `UserData/MapMaker/maps` in your game folder.
4. Start the game and open the map in Map Maker. Walk through it and change what you don't like.

## Build it yourself

Install the .NET SDK, and start a modded game once. Then run:

```bat
build.cmd
```

The mods and the launcher are then in the folder `dist`. Is your modded game in another folder? Add its MelonLoader folder: `build.cmd "D:\...\MelonLoader"`.

---

Unofficial fan mods, not supported by the developers of the game. Use them at your own risk. Runs on [MelonLoader](https://github.com/LavaGang/MelonLoader).
