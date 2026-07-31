# socket-disposed-on-accept

**Crash-loop: a disposed socket on the accept path aborts the whole world server.**

Files: `AAEmu.Commons/Network/Core/Session.cs`, `AAEmu.Commons/Network/Core/Server.cs`
(shared by Game **and** Login).

Status: **STAGED, NOT DEPLOYED** as of 2026-07-30 — source patched + builds clean, but
`scripts/build-deploy.sh` has not been run (it restarts both services).

## Symptom

The 5.0 game server died and restarted several times a day. Players were dropped; each
event cost roughly a minute of downtime (`RestartSec=15` plus ~40 s of world load).

```
aaemu-game-50.service: Main process exited, code=dumped, status=6/ABRT
aaemu-game-50.service: Failed with result 'core-dump'.
```

**122 aborts in 7 days.** The login server, running this *same* `Server.cs`/`Session.cs`,
had **0** in the same window and 2.5 days of uptime.

## Cause

```
Unhandled exception. System.ObjectDisposedException: Cannot access a disposed object.
Object name: 'System.Net.Sockets.Socket'.
   at System.Net.Sockets.Socket.get_RemoteEndPoint()
   at AAEmu.Commons.Network.Core.Server.OnConnected(TcpSession session) in Server.cs:line 39
   at NetCoreServer.TcpServer.OnConnectedInternal(TcpSession session)
   at NetCoreServer.TcpServer.ProcessAccept(SocketAsyncEventArgs e)
   ...
   at System.Threading.ThreadPoolWorkQueue.Dispatch()
```

A peer that connects and closes again immediately can have its accepted `Socket` disposed
before the accept callbacks run. `Socket.RemoteEndPoint` then throws. NetCoreServer invokes
these callbacks directly from a thread-pool completion, so **nothing is above them on the
stack to catch** — the exception goes unhandled and .NET aborts the process.

Two unguarded dereferences on that path, both of which had to be fixed:

| Site | Why it matters |
|---|---|
| `Session.OnConnecting()` — `(IPEndPoint)Socket.RemoteEndPoint` | Runs **first**. Also a hard cast, so a null endpoint would NRE on the next line. |
| `Server.OnConnected()` — `session.Socket.RemoteEndPoint` | The site in the observed stack traces. |

Fixing only one leaves an identical abort reachable through the other.

### What was actually triggering it

Uptime Kuma monitor **[26] "ArcheAge"**, `type=port`, `deadlycrusaders.com:1239`,
`interval=60`. A Kuma port monitor is a bare TCP connect-then-close — precisely the race.
It fires 1440 times a day and won the race ~6 times a day. **The health check was killing
the server it was checking**, and each kill produced the next failed check.

⭐ The login server (1237) is not probed by anything and never crashed — same code, no
probe, no aborts. That contrast is the cleanest evidence for the cause.

⛔ **Log-reading trap:** `Game/Logs/Server.log` timestamps are `HH:MM:SS` with **no date**,
and the file spans days. Grepping it by time-of-day (`grep '17:28:5'`) returns lines from
*different days* that look like a burst of connections within one second. There was no
burst — the steady state is exactly one probe per minute. Always confirm against
`journalctl`, which has real dates.

## Fix

Guard both dereferences. On failure keep `Ip`/`RemoteEndPoint` **non-null** —
`GameProtocolHandler.OnDisconnect()` calls `session.Ip.ToString()` *before* its `try`
block, so a null `Ip` would simply trade this crash for an NRE on the same connection.
The fallback `SessionId` hashes the session's own `Id` instead of a shared placeholder
endpoint, so dead sessions cannot collide in `GameConnectionTable`.

Behaviour on a live connection is unchanged; the log line reads `disconnected` instead of
an endpoint when the peer is already gone.

## Verify after deploy

```bash
journalctl -u aaemu-game-50 --since '24 hours ago' | grep -c 'status=6/ABRT'   # expect 0
systemctl show aaemu-game-50 -p ActiveEnterTimestamp -p NRestarts             # uptime should grow past ~1h
```

Baseline before the fix: an abort every ~30–90 min. Uptime surviving a full day with the
Kuma monitor still at `interval=60` is the real confirmation.

## Follow-up (NOT changed here)

`Server._sessions` is a plain `HashSet<Session>` mutated from `OnConnected`/`OnDisconnected`
— i.e. from concurrent thread-pool threads — with no synchronisation, and `GetSessions()`
hands the raw set out to callers that enumerate it. Concurrent `Add`/`Remove` on a
`HashSet` can corrupt it or spin. Not the cause of this crash and not touched, because
fixing it properly means auditing every `GetSession`/`GetSessions` caller. Worth doing
separately.
