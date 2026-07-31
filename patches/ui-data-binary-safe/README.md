# UI data blobs: lossless round-trip + resend on world entry (2026-07-31)

## What the UI data types are (measured on the wire)

| type | contents | client REQUESTs it? | contains binary? |
|------|----------|---------------------|------------------|
| 1 | client settings (`ShowFps`, `ShowPlayerHelmet`, `option_camera_fov_set`, `g_hide_tutor`) | **yes** | no (pure ASCII) |
| 2 | full keybind tree | **yes** | no |
| 3 | `version 1` stub | **yes** | no |
| 4 | small stub, `"<0xFF>" / version 1` | no | **yes** |
| 5 | small stub | no | **yes** |
| 6 | **quest tracking** (`roadmap_option`, `quest_context_state_values.checkBoxStates`) + worldmap | no | **yes** |

Types 1/2/3 are requested by the client at login and sent again on nearly every Apply.
Types 4/5/6 are **only sent by the client on logout**, and the client **never requests them** -
they reach it solely because the server pushes `SendOption(4/5/6)`.

## Bug 1 - binary blobs destroyed by a UTF-8 round-trip (FIXED)

`CSSaveUIDataPacket` used `PacketStream.ReadString()`, i.e.
`Encoding.UTF8.GetString(buf).Trim('\0')`. Types 4/5/6 begin with the binary marker byte **0xFF**,
which is not valid UTF-8, so it collapsed to **U+FFFD** - the original byte destroyed - and
`SCResponseUIDataPacket` re-encoded that as the 3 bytes `EF BF BD`. The client could not parse the
mangled blob and fell back to defaults, so quest tracking reset on every relog.

Evidence in `aaemu_game_5070.options`, `LENGTH(value) - CHAR_LENGTH(value)`:

| owner | key 1 | key 2 | key 4 | key 5 | key 6 |
|---|---|---|---|---|---|
| 1  | +3 | 0 | 0 | 0 | +14 |
| 10 | 0 | 0 | **+2** | **+2** | **+20** |
| 12 | 0 | 0 | **+2** | **+2** | **+2** |

Rows starting `22 EF BF BD 22` are exactly the mangled ones. Keys 2/3 are pure ASCII and were fine.

**Fix:** map bytes 1:1 through **Latin-1** on both read and write, keeping `ReadString()`'s NUL trim.
Verified byte-exact on the wire afterwards:

```
RAW  type=6 len=2890 nulls=0 nonAscii=6 head=[22 FF 22 0D 0A 72 6F 61 64 6D 61 70 ...]
SAVE type=6 decodedChars=2890
DB   key 6 = 2896 bytes / 2890 chars      (+6 = the 6 high chars stored as 2 UTF-8 bytes each)
SEND type=6 len=2890 head=[22 FF 22 ...]  (leading 0xFF intact)
```

Note `Write(byte[], true)` emits the same ushort-length + payload framing `Write(string)` did, so the
wire format is unchanged - only the encoding is now lossless.

## Bug 2 - types 4/5/6 pushed before the world exists (FIXED, insufficient alone)

`CSSelectCharacterPacket` pushes `SendOption(4/5/6)` at **character select**, before the world and
its quest-tracker UI exist. Added the same push to `CSSpawnCharacterPacket` (the point the client
signals it has entered the world, where visible objects are already resent).

## Remaining: the client ignores UI data it did not request - CLIENT-SIDE

With both fixes live, the server verifiably delivers the correct blob at world entry:

```
04:23:21  SEND charId=1 type=1/2/3   <- responses to client REQUESTs, applied fine (options work)
04:23:26  SEND charId=1 type=6 len=2890 head=[22 FF 22 ...]   <- resend on world entry
```

...and quests still come back untracked. The pattern is consistent: **types the client requests are
applied; types only pushed are discarded.** No further server-side change will fix this.

Next step is client-side (`x2game.dll`, same RE setup as the accented-name text hook): find the
`SCResponseUIDataPacket` handler, check whether types 4/5/6 have a handler at all or whether it only
processes types with a pending request. Likely smallest patch is to make the client **request** 4/5/6
alongside 1/2/3 at login rather than to accept unsolicited pushes.

## Gotchas recorded

- ⛔ **The live DB is `aaemu_game_5070`** (`Config.json` -> `Connections.MySQLProvider.Database`), not
  `aaemu_game`. The box also has stale `aaemu_game`, `aaemu_game_v2`, `aaemu_game_3042`,
  `aaemu_game_test`. Querying the wrong one made saving look catastrophically broken (a June copy
  showing level 21 / `updated_at 2026-06-14` for a level 28 character).
- ⛔ **`AutoSaveInterval` is 5 minutes.** `SetOption()` updates memory immediately; the row is not
  written until the next autosave or logout. Reading the DB straight after pressing Apply shows stale
  data and looks like a save failure.
- Client-side `Documents/system.cfg` holds only graphics/sound settings - none of the Options-window
  toggles in question.
