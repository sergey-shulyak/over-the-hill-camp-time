#!/bin/sh
# Builds the mod and installs it into the game. Needs a .NET SDK, 6.0 or newer.
set -e
cd "$(dirname "$0")"
GAME="${GAME_DIR:-$HOME/.local/share/Steam/steamapps/common/over the hill}"
dotnet build -c Release -p:GameDir="$GAME"
mkdir -p "$GAME/BepInEx/plugins/CampTime"
# Swap the file rather than write into it: a running game has the old one mapped.
cp bin/Release/net6.0/CampTime.dll "$GAME/BepInEx/plugins/CampTime/CampTime.dll.new"
mv "$GAME/BepInEx/plugins/CampTime/CampTime.dll.new" "$GAME/BepInEx/plugins/CampTime/CampTime.dll"
