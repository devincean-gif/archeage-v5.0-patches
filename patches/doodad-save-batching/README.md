# doodad-save-batching

`Doodad.FlushSaves()` opened one pooled MySQL connection per dirty doodad. This drains the client
connection pool and takes player saves down with it.

## What happened

2026-07-31: enabling world doodad growth persistence (`world-doodad-growth-persistence`) took the
count of persisting doodads from **87** to **~50,000**. Eleven minutes after deploy:

```
[FATAL] MySQL - Error on DB connect: Timeout expired. The timeout period elapsed prior to
        obtaining a connection from the pool ... max pool size was reached
[ERROR] SaveManager - DoSave Exception             <- player saves failing
[ERROR] AccountManager - Object reference not set   <- a player was disconnected
```

Rate climbed from 6/min to 36-48/min as more doodads persisted. The growth feature was rolled back;
this patch fixes the underlying defect so it can be re-enabled.

**MariaDB was never the bottleneck.** `Max_used_connections` peaked at **12** against a
`max_connections` of 151, with 23 sockets to :3306 and no TIME_WAIT buildup. The ceiling is the
**MySqlConnector client pool**, exhausted by thousands of concurrent single-doodad save tasks.

The `NullReferenceException` seen per doodad was downstream, not the cause: `MySQL.CreateConnection()`
returns null on failure, then `.CreateCommand()` throws. Thousands of those stack traces buried the
real "could not connect" message.

## The defect

```csharp
foreach (var doodad in _dirtyDoodads.Values)
    ThreadPool.QueueUserWorkItem(s_SaveCallback, doodad);   // one connection EACH
_dirtyDoodads.Clear();
```

`FlushSaves()` throttles how *often* it flushes (5s) but not how many connections a flush opens. That
was invisible while only a handful of doodads persisted. `_dirtyDoodads.Clear()` is also racy: a
doodad dirtied during the loop is dropped without being saved.

## The fix

* **One connection, one transaction per flush.** `SaveBatch()` opens a single pooled connection and
  writes the whole batch inside one transaction. A single bad row is logged and skipped instead of
  losing the batch.
* **`_batchInFlight` guard** so two batches can never run concurrently. Without it a flush slower than
  the 5s tick lets the next one start alongside, and connection pressure compounds again.
* **`DrainDirty()` replaces `Clear()`** — removes up to N entries and leaves the rest queued, so a
  doodad dirtied mid-flush is saved on the next pass instead of being dropped. `_saveQueued` is
  released at drain time, matching the old behaviour, so a doodad that changes again during a save
  re-queues with its newer state.
* **`World.MaxDoodadSavesPerFlush`** (default 1000) bounds how long one flush holds its connection.
  A backlog of N drains in roughly `(N / limit) * 5` seconds.
* **Null-connection check** so a DB outage logs one clear line per batch rather than thousands of
  misleading NREs.
* Batches log when slow, large, or containing failures:
  `Doodad save batch: 121 written, 0 failed, 5081 ms, 0 still queued`

## Verification

Deployed 2026-07-31 09:23 UTC with growth persistence re-enabled:

```
errors (pool / DoSave / doodad save):  0
Max_used_connections:                  12      <- unchanged, no pool pressure
batches: 45, 1000, 930, 317, 630, 121 written, 0 failed
queue:   drained to 0 at 09:26:29
```

## Null guard on the world doodad load path (added after a crash-loop)

`SpawnPersistentWorldDoodads()` did `DoodadManager.Instance.Create(...)` and dereferenced the result
with no null check. `Create()` returns null for a template the client data does not define, and this
loop runs during startup, so a single bad row **crash-looped the shard before it could finish
booting**. It now logs and skips the row.

This was latent while only ~83 rows existed. It surfaced at 53,208 rows.

## Known limitation — write throughput

The batch path runs at roughly **42 ms per row**, and the dominant cost is per-row round trips: it
builds a fresh command and calls `Prepare()` for every row.

⚠️ An earlier revision of this file claimed the database could do 0.53 ms/row and that this path was
therefore ~80x slower. **That benchmark was invalid** and the claim is withdrawn. All 500 test rows
shared identical `(source_template_id, x, y, z)`, which is this table's unique key, so they collapsed
into a single row: it measured one row being replaced 500 times, not 500 inserts. A fair comparison
against distinct rows has not been made.

What is still true and independently observed: the queue drains to zero between flushes, so it keeps
up today; and the `_batchInFlight` guard means falling behind degrades into lag rather than a
stampede. Lagging saves do mean more state lost on an unclean shutdown, so reducing per-row round
trips is still worth doing — drop the per-row `Prepare()`, then consider multi-row
`INSERT ... ON DUPLICATE KEY UPDATE`. Benchmark it properly first, with distinct rows.

## The same defect elsewhere — also fixed

`PublicFarmManager.PublicFarmTick()` runs **every 60 seconds** over **every** player doodad and called
`doodad.Save()` per expired one, each opening its own connection. Unbounded, and it scaled directly
with how many players were farming. Now routed through `ScheduleSave()`, so it flows through this
batcher. Safe because the doodad stays referenced by the dirty set after `RemovePlayerDoodad()` and
`Delete()` is not called, so the deferred write still lands.

`Doodad.ScheduleSave()` was made public for this, documented as the preferred call anywhere doodads
are written in a loop.

`House.cs:116` also calls `Save()` in a loop but only when `IsBuildingNewHouse`, bounded by a house's
attach points, and is deliberately immediate. Left alone.
