#!/bin/sh
# Builds, installs, and makes the zip to share.
set -e
cd "$(dirname "$0")"
./build.sh
V=$(sed -n 's/.*const string Version = "\(.*\)";.*/\1/p' Plugin.cs)
rm -rf dist && mkdir -p dist/BepInEx/plugins/CampTime
cp bin/Release/net6.0/CampTime.dll dist/BepInEx/plugins/CampTime/
sed 's/$/\r/' INSTALL.txt > "dist/CampTime - HOW TO INSTALL.txt"
(cd dist && zip -qrX "CampTime-$V.zip" BepInEx *.txt)
