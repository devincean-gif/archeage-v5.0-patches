# archeage-v5.0-patches

AAFree **5.0.7.0** ArcheAge server — build/deploy workflow, config, and customizations.
Runs on a bare-metal i5-3570K host, .NET 10, as an **eval** alongside a separate 1.2 prod build.
5.0 fixes the NPC terrain float/sink + jitter that 1.2 could not.

> **Public release note:** environment-specific values have been replaced with placeholders —
> `YOUR_SERVER_IP` (the host IP), `CHANGEME` (DB password / SecretKey), and `/home/user/…`
> (Linux user + home path). Fill these in for your own deployment. Config files under `configs/`
> and the systemd units are reference copies; adjust ports/paths/credentials to taste.

## Source
- Full source tree = **13.06.2026 state** (includes the 2026-06-13 pathfinding update).
- net10 already (Directory.Build.props + global.json 10.0.0). 3307 .cs. Builds clean (0 err / 0 warn).
- On the host: `~/aaemu-50-src`. **NOTE:** the small `update.YYYYMMDD` delta archives are NOT self-contained
  (they reference types like `LootOwnerType` defined only in the full tree) — always use the full source archive to (re)build.

## Build + deploy
- `scripts/build-deploy.sh` — publishes Game+Login and rsyncs over `~/aaemu-50`, **preserving** Config.json,
  Configurations/ClientData.json, Data/ (compact.sqlite3), and ClientData/ (the 5.5GB game_pak).
- net10 SDK 10.0.301 on the host. Precompiled-binary fallback DLLs at `~/aaemu-50-precompiled-bak`.

## Source patches — RE-APPLY after pulling a newer upstream tree
`~/aaemu-50-src` is **not** a git checkout, so dropping in a newer upstream source tree wipes our
source edits. Each dir under `patches/` with a `*.cs.diff` is a unified diff vs the pristine upstream
file (+ a `README.md` explaining the cause/fix). After replacing the tree, re-apply each diff from
`~/aaemu-50-src` (`patch -p0 < ~/archeage-v5.0-patches/patches/<name>/<File>.cs.diff`, or hand-port if
the file moved/changed), then run `scripts/build-deploy.sh`.

| Patch | File(s) | What it fixes |
|-------|---------|---------------|
| `packetstream-roundup-overflow` | AAEmu.Commons/Network/PacketStream.cs | **infinite-loop DoS**: `Roundup` overflowed Int32 on a >2^30 packet length -> thread spun at 100%, jammed StreamNetwork, all logins hung at the loading screen. Overflow-guarded. Shared by Game+Login. ✅ live 2026-06-16. |
| `autoattack-continuous` | CSStartSkillPacket.cs, UseAutoAttackSkillTask.cs, SCSkillFiredPacket.cs | **continuous auto-attack** (click once, keep swinging). Server-side repeat existed but was never started + AutoAttack.cs is a stub. Wired `StartAutoSkill` on basic attack (mirrors 1.2), ported 1.2's polished repeat task (range/skill pause, dual-wield, weapon-speed), and stopped the skill-2 fired packet sending `TooFarRange` when auto-attacking (would kill the hit FX). Originals in `original/`. ✅ live 2026-06-17. |
| `npc-cave-float-clamp` | TrackAndStoreCoordinates.cs, Configurations.cs, World.json | NPCs floated up through cave roofs when chasing (cave collision/geodata absent -> chase-height fell back to surface heightmap). Added `World.SpawnHeight.MaxGroundRise` (default 8m) clamp in GetReferenceHeight: reject upward snaps >Nm above the NPC's ref Z so it stays on the cave floor. Option A; Option B (generate server_ai_geo_data + GeoDataMode) is TODO. ✅ live 2026-06-17. |
| `autoattack-hit-fx` | Skill.cs | melee **auto-attack** showed no damage number / hit FX+sound. `ScheduleEffects` instant path (totalDelay==0, which skill 2 always hits: fire_anim_id=0) ran `EndSkill` (releases TlId, sends SCSkillEndedPacket) **before** `ApplyEffects`, so the SCUnitDamagedPacket carried a dead TlId=0 and the client dropped number+FX (HP still fell via SCUnitPointsPacket). Reordered to ApplyEffects-then-EndSkill (matches ApplySkillTask). Commit `7445a57`. ✅ live + confirmed in-game 2026-06-16. |
| `mate-death-revive` | Unit.cs, CharacterMates.cs, HealPet.cs, CSStartInteractionPacket.cs | Mate death + 5-min revive cooldown. |
| `character-death-penalty` | Unit.cs, Character.cs, SCUnitDeathPacket.cs | Level-scaled XP + durability loss on death >lvl15. |
| `server-gc-and-stability` | GameProtocolHandler.cs (+ .csproj) | Server GC + crash-guard, debug off. |
| `log-noise-perf-cleanup` | SpecialtyManager.cs (+ NLog.config, sql) | Kill ~85k WARN/hr (also DoodadManager/PhysicsManager via NLog drop). |
| `well-gather-fix` | Use.cs | Wells / self-cast gather nearby-doodad fallback. |

Data/config-only (no source rebuild needed): `marketplace-loyalty`, `0001-stop-scanner-junk-error-flood`, `0002-summon-fx-stuck-effect`.

## Runtime layout (`~/aaemu-50`)
- `Game/` + `Login/` (from-source net10 build). Version banner 5.0.7.0-alpha.
- `Game/ClientData/aafree_5070_server_game_pak` = custom decrypted server game_pak (single 5.5GB FILE; real client pak is encrypted).
- `Game/Data/compact.sqlite3` (147MB static data) + `compact.server.table.sqlite3`.
- Configs in `configs/` here are reference copies of the live ones.

## Databases (MariaDB on the host)
- `aaemu_game_5070` (48 tbl) + `aaemu_login_5070`. App user `aaemu`/`CHANGEME`.
- Imported from full-tree `SQL/aaemu_game.sql` + `aaemu_login.sql`. Schema IDENTICAL between 30.05 and 13.06.
- ⚠️ `SQL/aaemu_login.sql` hardcodes `CREATE DATABASE/USE aaemu_login` (= PROD 1.2 login DB!) — STRIP those 2 lines before importing into _5070.
- `game_servers` row: id=1 'MY 5.0 TEST' YOUR_SERVER_IP:1239 hidden=0 (this build reads server list from DB).

## systemd
- `aaemu-login-50.service` + `aaemu-game-50.service` (Restart=no, DISABLED — manual start). In `systemd/`.
- ⚠️ Uses DEFAULT ports 1237/1239/1250/1280/1234 → **CONFLICTS with 1.2 prod** (`aaemu-login`/`aaemu-game`). Only one set runs at a time.
- Start: `sudo systemctl start aaemu-login-50 && sleep 6 && sudo systemctl start aaemu-game-50`
- Revert to 1.2 prod: `sudo systemctl stop aaemu-game-50 aaemu-login-50 && sudo systemctl start aaemu-login aaemu-game`

## Client
- `AAEmu.Launcher v0.5.6.4`; settings: loginType `trino_1_2`, serverIPAddress `YOUR_SERVER_IP`, pathToGame `<client>\bin32\archeage.exe`.
- 5.0.7.0 client = `Setup50/setup.zip` (16.3GB). AutoAccount on (any user/pass creates account); first account = access_level 100 (full GM).

## GM
- access_level 100 = full Admin (AccessLevels.json: 50=moderator). Commands prefix `/` (e.g. `/testslave` spawns a boat, `/item add <id> <n>`).

## Known issues / TODO
- Carriages show `<id> DO NOT TRANSLATE` — AAFree localization gap (untranslated nickname strings in compact.sqlite3). Possible fix: multilingual compact DB.
- Guards spawn ~half HP / no regen — under investigation (data/regen).
- Housing-plot areas have wildlife/doodad spawns (world `Data/Worlds/<zone>/{npc,doodad}_spawns.json`); not player-placed. Clearing needs zone scoping.
- Rates: World.json multipliers are native 1.0 (NOT inflated). Set <1.0 if slower desired.
