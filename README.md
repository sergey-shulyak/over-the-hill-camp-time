# Camp Time

A mod for [over the hill](https://store.steampowered.com/app/2929250/) that lets you decide when an outdoor camp ends and how fast time passes in it. Riding and cabins are not affected.

- **Camp ends:** as usual, after a timer in real minutes, or when you leave
- **Time in camp passes:** stopped, slower, as usual or faster
- **Multiplayer:** the host needs the mod. Players who also have it see the same settings and can change them. Players without it can still join.

Unofficial, not affiliated with the game's developers.

## Install

You need [BepInEx 6 for IL2CPP](https://builds.bepinex.dev/projects/bepinex_be) (win-x64) in the game folder. On Linux and Steam Deck, also set the game's launch options to `WINEDLLOVERRIDES="winhttp=n,b" %command%`.

Then close the game and unzip the [latest release](../../releases/latest) into the game folder, so you end up with `BepInEx/plugins/CampTime/CampTime.dll`.

## Keys

| Key | |
|---|---|
| F7 | Open the panel. It closes after 5 seconds without use. |
| F8 | Switch when the camp ends |
| F10 | Status line on or off |

Keys and other settings are in `BepInEx/config/CampTime.cfg`, created on first start.

## Build

Needs a .NET SDK (8 or newer to run the tests), and the game with BepInEx, started once so that its interop assemblies exist.

```sh
./build.sh                                  # build and install into the game
./package.sh                                # the same, and make the zip in dist/
cd tests && dotnet run -- "$(mktemp -d)"    # run the mod against a simulated game
```

Set `GAME_DIR` if the game is not in the default Steam folder on Linux.

## License

[MIT](LICENSE)
