# packetstream-roundup-overflow — fix infinite-loop DoS in network packet parsing

## Symptom
Players could not load into the world — click the server, client connects, sends the HUD
handshake (`CSHgResponsePacket`), then **hangs** on the loading screen and eventually
disconnects. Login auth itself worked (`LoginController - <name> connected.`). Combat/play
had worked earlier the same session, then every login hung.

## Root cause
A worker thread was pegged at ~90-100% CPU **with zero players online**. `dotnet-stack`
showed it spinning in:

```
AAEmu.Commons.Network.PacketStream.Roundup(int32)
  AAEmu.Game.Core.Network.Stream.StreamProtocolHandler.OnReceive(StreamConnection, byte[], int, int)
  NetCoreServer.TcpSession.ProcessReceive(...)
```

`Roundup` rounds a length up to the next power of two:

```csharp
var i = 16;
while (length > i)
    i <<= 1;
return new byte[i];
```

For a `length` above 2^30, `i` doubles past Int32 range: 2^30 -> 2^31 (= negative) ->
`<<1` = 0, and then `0 << 1 == 0` forever while `length > 0`. **Infinite spin, no
allocation, never returns.** A malformed/hostile packet on an exposed network port
(stream 1250 / login 1237 / game 1239 — all internet-forwarded, constantly hit by
scanners e.g. `185.165.44.168` spamming `Unknown packet 0x00`) supplies the bad length.

Because the stuck `OnReceive` never returns, the StreamNetwork subsystem jams; world
entry needs the stream connection to load map data, so all subsequent logins hang.
This is both a crash/DoS vector and the cause of the "can't load in" hang.

## Fix
`AAEmu.Commons/Network/PacketStream.cs` — make `Roundup` overflow-safe: the loop can only
grow `i`; on Int32 overflow it falls back to the exact length (a giant alloc then throws
OutOfMemory, which `OnReceive`'s try/catch already handles by shutting the connection).
Negative lengths throw. Shared by Game + Login, so both protocol handlers are protected.

Immediate recovery (no rebuild): `sudo systemctl restart aaemu-game-50` clears the stuck
thread, but the bug recurs until this patch is deployed.

## Hardening follow-up (not in this patch)
- Validate framed packet length in `StreamProtocolHandler.OnReceive` and reject absurd sizes early.
- Rate-limit / firewall the forwarded ports (router ACL or fail2ban) to cut scanner traffic.
