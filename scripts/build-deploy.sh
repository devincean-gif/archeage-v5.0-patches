#!/bin/bash
# Build the from-source AAFree 5.0.7.0 tree and deploy over the running eval, preserving data/config.
# Source tree: ~/aaemu-50-src (full source archive, net10). Deploy: ~/aaemu-50.
set -e
SRC=~/aaemu-50-src; DEP=~/aaemu-50
cd $SRC
dotnet publish AAEmu.Game/AAEmu.Game.csproj  -c Release -o /tmp/pub50/Game
dotnet publish AAEmu.Login/AAEmu.Login.csproj -c Release -o /tmp/pub50/Login
sudo systemctl stop aaemu-game-50 aaemu-login-50
# overwrite code, PRESERVE our config + DBs data + 5.5GB game_pak:
rsync -a /tmp/pub50/Game/  $DEP/Game/  --exclude=Config.json --exclude=Configurations/ClientData.json --exclude=Data/ --exclude=ClientData/
rsync -a /tmp/pub50/Login/ $DEP/Login/ --exclude=Config.json
sudo systemctl start aaemu-login-50
sleep 6
sudo systemctl start aaemu-game-50
echo "started; tail ~/aaemu-50/Game/Logs/Server.log for 'Successfully registered on LoginServer'"
