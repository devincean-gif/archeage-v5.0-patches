# Patch 0001 — stop scanner-junk ERROR flood (disk-fill fix)

## Problem
Public login port 1237 is exposed to the internet. Port scanners/bots send garbage
packets -> `[ERROR] LoginProtocolHandler - Unknown packet 0x00 from <public IP>` and
`[ERROR] PacketStream - Attempted to read beyond the end of the stream` at thousands/sec.
Both Game AND Login NLog had no `archiveAboveSize` (Error.log grew unbounded within a day)
-> Game 61GB + Login 81GB + /var/log/syslog 24GB -> disk 100% full (broke logging).

## Fix A — NLog cap + suppression (DONE, live + in configs/)
Both Game & Login NLog.config: archiveNumbering=Rolling, archiveAboveSize=52428800,
maxArchiveFiles=3 (<=150MB), drop rules for *PacketStream*/*StreamProtocolHandler*,
console Debug->Warn. autoReload applies live.

## Fix B — downgrade scanner junk Error->Debug in SOURCE (STAGED in ~/aaemu-50-src, build to apply)
- AAEmu.Commons/Network/PacketStream.cs  : Logger.Error("Attempted to read beyond...") -> Logger.Debug (17)
- Unknown-packet logs -> Logger.Debug in: AAEmu.Login/Core/Network/{Login/LoginProtocolHandler,Internal/InternalProtocolHandler}.cs
  and AAEmu.Game/Core/Network/{Game/GameProtocolHandler,Stream/StreamProtocolHandler,Login/LoginProtocolHandler}.cs
Re-apply after any fresh full-source extract, then build-deploy.sh.

## Optional hardening
Firewall/rate-limit public login port (scanners unavoidable on an open port).
