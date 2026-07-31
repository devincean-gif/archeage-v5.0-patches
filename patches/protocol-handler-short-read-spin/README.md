# Protocol handler short-read spin — 1 byte remotely wedges the server (2026-07-28)

**Severity: unauthenticated remote DoS.** A single byte sent to any AAEmu listening port pins a CPU
core forever, writes ~8 MB/s to disk, and strands the socket in `CLOSE-WAIT` permanently. Port 1237 is
port-forwarded to the internet, so this was reachable by anyone. Same class as
`packetstream-roundup-overflow` (also an infinite spin in the packet path), different trigger.

## Symptom
Server looks **completely healthy** and is not: `systemctl is-active` reports `active` for every
service and all ports are `LISTEN`, but players reach login + server-select and then **hang forever
entering the world**.

The tell is on the listening sockets, not the service state:

```
$ ss -ltn | grep 1239
LISTEN 1025  1024  0.0.0.0:1239      <-- accept queue FULL, app never calls accept()

$ ss -tn state close-wait '( sport = :1239 )' | wc -l
990                                   <-- orphaned; the game process owned only 259 fds
```

Secondary signs: `AAEmu.Login` pegged at **100% CPU for 2d18h**, `Login/Logs/Server.log` growing at
~1 MB/s (it blew through NLog's 50 MB rolling cap in **5 seconds** under test), and an endless wall of:

```
[DEBUG] LoginProtocolHandler - Unknown packet 0x00 from <ip>:
```

## Root cause

AAEmu 5.0 changed `PacketStream.ReadUInt16()` (and the other `ReadXxx`) from **throwing
`MarshalException`** on a short read to **logging and returning 0 without advancing `Pos`**:

```csharp
public ushort ReadUInt16()
{
    if (Pos + 2 > Count)
    {
        Logger.Debug("Attempted to read beyond the end of the stream.");
        return 0; // Возвращаем значение по умолчанию
    }
    ...
}
```

`PacketStream.cs` no longer references `MarshalException` **anywhere**, which silently turned the
`catch (MarshalException)` in all five protocol handlers into **dead code**. That catch was the only
thing handling a partial length prefix.

Trace `OnReceive` with a single leftover byte buffered:

| Step | Result |
|---|---|
| `len = stream.ReadUInt16()` | `Pos+2 > Count` → returns **0**, `Pos` stays **0** (no throw) |
| `packetLen = len + stream.Pos` | `0 + 0` = **0** |
| `if (packetLen <= stream.Count)` | `0 <= 1` → true |
| `if (stream.Count > packetLen)` | `1 > 0` → `stream3` = **the same byte**, nothing consumed |
| `type = stream2.ReadUInt16()` | reads an empty stream → **0** → logs `Unknown packet 0x00` |
| `while (stream != null && stream.Count > 0)` | still true → **repeats forever** |

Zero bytes are consumed per iteration, so the loop never terminates. Because the thread never returns
from `OnReceive`, the disconnect is never processed and the socket sits in `CLOSE-WAIT` for the life of
the process. Every stuck connection permanently costs one thread.

This also explains a very confusing symptom during diagnosis: an `nft` drop counter showed **0 packets
in 25s** from a banned IP while the log recorded **2,426 lines from that IP in the same window**. The
traffic was not real — the loop was replaying the same buffered byte forever. *Firewalling the source
does not stop the flood, because nothing is arriving.*

### How it took the whole box down
1. The website status widget (`/var/www/html/root/archeage/lib.php` `port_up()`) did a raw `fsockopen()`
   to 1237 + 1239 on **every page view**; a scanner hit 1237 from the internet.
2. Each such connection stranded one spinning thread → ~1 MB/s of DEBUG log.
3. `fail2ban`'s `aaemu-login` jail matched every line (**68,471,866 total failed / 1 banned**) and
   re-fired the ban action for an already-banned IP → action queue grew unbounded → **12.8 GB RSS on a
   14.8 GB box**.
4. OOM → 179 MB free, 3.2 GB swap → the game server swap-thrashed → its accept loop stalled → **1239's
   accept queue wedged at 1024 and players could not enter the world.**

## Fix

Two guards in each of the five handlers. The first is the actual fix; the second is a cheap invariant so
this class of bug cannot silently return.

```csharp
// Wait for a complete 2-byte length prefix before reading it.
if (stream.Pos + 2 > stream.Count)
{
    stream.Rollback();
    connection.LastPacket = stream;   // buffer the partial header for the next receive
    stream = null;
    continue;
}

var len = stream.ReadUInt16();
var packetLen = len + stream.Pos;

// Invariant: an iteration must consume at least the 2-byte length prefix.
if (packetLen <= stream.Pos)
{
    Logger.Warn("Malformed packet from {0}: declared length {1} makes no progress, dropping buffer",
                connection.Ip, len);
    break;
}
```

This restores the behaviour the dead `catch (MarshalException)` was written to provide (incomplete
header → buffer it and wait for more data) without depending on an exception that is no longer thrown.

**Deliberately not changed:** `PacketStream.ReadUInt16()` itself. Reverting it to throw would fix every
caller at once, but many callers across the tree now rely on the log-and-return-0 behaviour, so that is
a much larger blast radius. The handler-side guards are surgical. Revisit if upstream ever restores the
throwing contract.

## Reproduction

```bash
python3 -c "
import socket,time
s=socket.create_connection(('127.0.0.1',1237),timeout=5)
s.sendall(b'\x41')   # one byte: incomplete 2-byte length prefix
time.sleep(1); s.close()"
```

Before the patch this wrote **>39 MB in 5 seconds** (rolling the 50 MB log), pinned a core, and left the
socket in `CLOSE-WAIT` permanently.

## Verification (2026-07-28, live)

| Input | Before | After |
|---|---|---|
| 1 byte (the repro) | >39 MB / 5s, thread pinned forever | **+392 bytes**, clean close |
| zero-length packet `00 00` | — | +517 bytes, new invariant guard fires once |
| truncated: `len=10`, 3 bytes sent | — | +392 bytes, buffered correctly |
| valid packet + odd trailing byte | — | +471 bytes |
| connect/close, no data | — | +392 bytes |
| same tests on world port 1239 | — | +579 / +703 bytes |

Sustained idle after all tests: **0 bytes in 15s** (was ~8 MB/s). `CLOSE-WAIT` 1 on each port with no
accumulation, `Recv-Q` 0 on both, `AAEmu.Login` no longer in the top CPU list.

Build: `dotnet build AAEmu.sln -c Release` → **0 errors**, no new warnings from these files.
Tests: **361 passed / 9 failed**, all 9 pre-existing `SlaveMountSkillDataTests` failures from a missing
`Data/compact.sqlite3` test fixture (unrelated to networking; identical across two runs).

## Files
- `AAEmu.Login.Login.LoginProtocolHandler.cs.diff` — port 1237, the one that caused the outage
- `AAEmu.Login.Internal.InternalProtocolHandler.cs.diff` — port 1234 (login↔game)
- `AAEmu.Game.Game.GameProtocolHandler.cs.diff` — **port 1239 (world)**
- `AAEmu.Game.Login.LoginProtocolHandler.cs.diff`
- `AAEmu.Game.Stream.StreamProtocolHandler.cs.diff` — port 1250

All five apply with `patch -p0` from `~/aaemu-50-src` and are reverse-applicable (verified with
`patch -p0 --dry-run --reverse`).

## Companion mitigations (outside this repo)
Applied during the same incident so a future socket leak cannot take the host down:
- `/etc/systemd/system/fail2ban.service.d/10-memory-cap.conf` — `MemoryMax=512M` / `MemoryHigh=384M`.
  fail2ban had grown to 12.8 GB and was being OOM-killed every ~5h.
- `/etc/nftables-dcblock.conf` + `dc-block.service` — static blocklist in its own `inet dc-block` table
  (priority `filter - 10`), independent of fail2ban so it survives restarts and reboots.
  ⚠️ Do **not** put this in `/etc/nftables.conf`: that unit is disabled and its config begins with
  `flush ruleset`, which would wipe fail2ban's table.
- `lib.php` `port_up()` on the website box (YOUR_SERVER_IP) now caches probe results for 60s instead of
  opening a socket on the game ports for every page view.

## Status
✅ Built, deployed, and verified live 2026-07-28. Live binaries backed up as
`~/aaemu-50/{Login,Game}/AAEmu.{Login,Game}.dll.pre-socketspin-20260728-045842`.
Pristine sources kept as `<file>.cs.bak-socketspin` in `~/aaemu-50-src`.

**Worth reporting upstream (upstream / AAEmu)** — this affects every 5.0 build and is remotely triggerable
by one byte.
