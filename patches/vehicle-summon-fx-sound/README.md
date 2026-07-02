# Vehicle summon — stuck cast FX + looping sound fix (AAFree 5.0 client)

**Status:** Sound + bulk visual = FIXED (live in `game_pak`). A faint residual visual
still needs a zone/relog to clear — root cause understood, true fix TBD (client-side).

## Symptom
Summoning ANY vehicle (118 scrolls share skill **15802 "Opening Worldgate…"**) left the
caster with a blue cast FX on hand-bone 9 **plus a looping `portal_gate_form` sound that
played forever** until zone change / relog. The looping sound was the dealbreaker
(had to mute SFX to use vehicles).

## Root cause
Skill 15802's casting FX is **fx_group 1224** = two FX items, both bone 9:
- `system_skill.reading_roll_form` (gather, event 0->3) — root `Continuous="true"`, plus a
  `Continuous` looping **sound** emitter (`portal_gate_form`) and a no-lifetime glow.
- `system_skill.reading_roll_launch` (throw, event 3->5).

Event 3 = *fire*, event 5 = *skill end*. The AAFree client does NOT process the event-3/5
stop on a *successful* cast completion (only on cancel/zone), so the continuous
`reading_roll_form` emitters (including the looping sound) are never told to stop -> play
forever.

Server side is NOT the lever: AAEmu loads but never uses a skill's `fx_group_id` /
`offhand_tool_id`; broadcasting SCSkillFired / SCCastingStopped / SCSkillStopped /
SCSkillEnded on completion does NOT clear it (client ignores them once the cast slot closed).

## Fix (client particle data)
Bound every emitter so it terminates regardless of the missing stop-event. Edits to
`game/libs/particles/abillity_skill_table_m.xml` (see `reading_roll.patch`):
- `reading_roll_form` root: `Continuous="true"` -> `"false"` (stop perpetual re-spawn) + `EmitterLifeTime="6"`.
- all `reading_roll_form` child emitters: add `EmitterLifeTime="6"`; the no-lifetime glow
  (`spell_shield_form3`, glow_big.tif) also gets `ParticleLifeTime="1.5,0.5"`.
- all `reading_roll_launch` emitters: add `EmitterLifeTime="2"` (throw starts at fire ~5s in).

`EmitterLifeTime` caps emission from particle spawn — immune to the event-timing race.
(Capping a `Continuous` emitter with `EmitterLifeTime` is a stock pattern, e.g. slave_item_spawn.)

## Applying it (in-place single-file swap — no 42GB repack)
Uses AAEmu-Packer 2.0 (AAFree "ZERO" reader). Close the client first (it locks game_pak).
The edited file fits the original slot padding, so it swaps in place + FAT update only.

    AAPakCLI.exe -o "H:\AAFree50\game_pak" +d "<stage>" game +x

where `<stage>\libs\particles\abillity_skill_table_m.xml` is the edited file.
Edited master backup: `C:\homelab_v3\aafree_vehicle_summon_fx_abillity_skill_table_m.xml`

## Known-remaining
A faint hand emission still persists until zone/relog (down from a full-body forever-loop +
looping sound). Same cast-state class (clears on zone); all of fx_group 1224 is now bounded,
so it is likely the client holding the cast state — the only true fix is making the client
honor the event-5 end. Open question for community/Discord.

## Server note
A trial `EndSkill` change (broadcast SCCastingStopped + SCSkillStopped on cast completion,
gated `CastingTime>0`) was tested in `aaemu-50-src/AAEmu.Game/Models/Game/Skills/Skill.cs`.
It did NOT fix the issue and was **REVERTED 2026-06-19** (rebuilt + redeployed) — server is
back to stock skill-end behavior. Only kept source tweak: `SCSkillStoppedPacket` log lowered
`Logger.Warn` -> `Trace` (noise reduction, aligns with the log-noise cleanup work).

## Final state (2026-06-19)
- Client `game_pak`: particle fix LIVE — looping `portal_gate_form` sound gone, summon FX
  greatly reduced. Faint hand residual still clears only on zone/relog (open question).
- Server: trial patch reverted; stock behavior.
- Reproduce: close client, `AAPakCLI.exe -o game_pak +d <stage> game +x` with the edited
  `abillity_skill_table_m.xml` (see `reading_roll.patch`); verify count stays 336952.

## Verified vs 1.2 client — exact IDs + root-cause PROOF (2026-06-19)
Compared the 1.2 client against AAFree 5.0 to settle whether the persistence is data or client.

**Exact data chain (so it is never vaguely called "the wisp/fx" again):**
fx_group **1224** (KR name 양피지읽기 = "reading parchment", the generic *use-a-scroll* cast;
all 118 vehicle scrolls share skill 15802 which uses it) -> `fx_group_fx_items` -> two `fx_items`:
- **1696** `system_skill.reading_roll_form`  — FxParticle detail **1611**, bone 9, `fx_event_start_id=0`, **`fx_event_end_id=3`**  (the looper: Continuous `portal_gate_form` sound + hand glow)
- **1698** `system_skill.reading_roll_launch` — FxParticle detail **1613**, bone 9, `fx_event_start_id=3`, **`fx_event_end_id=5`**  (the throw)

So the DB field that defines *when `_form` stops* is `fx_items.fx_event_end_id = 3`
(event 3 = the form->launch handoff / "fire"; event 5 = skill end).

**Sources compared:**
- 1.2: `H:\Archeage\game\db\compact.sqlite3` — ships **plain/unencrypted** SQLite (reads directly).
- 5.0: client `compact.sqlite` is **encrypted**; used the server's decrypted copy
  `~/aaemu-50/Game/Data/compact.sqlite3` on the host.

**Result — IDENTICAL on both sides:**
- fx_group 1224's two `fx_items` rows (events 0->3 and 3->5) are byte-identical 1.2 vs 5.0.
- The `reading_roll_form` / `reading_roll_launch` particle blocks in
  `libs/particles/abillity_skill_table_m.xml` are byte-identical 1.2 vs 5.0 (only the GUID differs).

**Conclusion:** every piece of *data* says "kill `_form` at event 3" in BOTH versions, so this is
**not** a content/DB difference. The 1.2 client fires the event-3/5 notify on *successful* cast
completion (tears down `_form`); the AAFree 5.0 client only fires it on cancel/zone, so the
Continuous emitters never receive their end-event. Pure **client-binary fx-timeline regression**.
This is also why the server-side EndSkill packet patch could not work: AAEmu has no FxEvent enum
(the server never processes fx at all) — the client drives fx events off its own local cast
animation, not off server `SCSkillStopped` / `SCCastingStopped` packets. The `EmitterLifeTime`
cap remains the correct mitigation because the real cause sits in client code we cannot edit.

## FINAL FIX — full emitter kill, confirmed clean in-game (2026-06-19)
**Status: RESOLVED.** Vehicle summon now leaves the caster's hand completely clean — no looping
sound, no lingering particle, no zone/relog needed.

### What the earlier attempts missed
The faint residual is **client-parked**: on a *successful* cast the AAFree 5.0 client freezes the
whole effect instance, so no internal timer advances (`EmitterLifeTime` *or* `ParticleLifeTime`),
and `BindToEmitter="true"` keeps any glued particle alive as long as its frozen emitter exists. So:
- The `EmitterLifeTime` caps fixed the **sound** + bulk visuals but could not clear the frozen residual.
- Flipping the `Continuous` flags (form root, then `spell_shield_form1`/`form3`) did **not** help.
- The actual lingering particle was **`spell_shield_form2`** (animated flame `Material=zz_ref_seq7`,
  aqua color `(0.51,0.992,0.827)`), which exists in **both** the `_form` and `_launch` blocks.
  Killing the blue flare (`form1`) + glow (`form3`) merely *unmasked* form2's teal color — it was
  never a new effect.

### The fix that worked
Since no timing edit can win against a frozen instance, the only deterministic cure is to make
fx_group 1224 emit **nothing visible**. Every visible emitter is zeroed (`Count="0" Alpha="0"`,
plus `LightSourceIntensity="0" LightSourceRadius="0"` where a light existed):

- `reading_roll_form`  → `spell_shield_form1`, `spell_shield_form2`, `spell_shield_form3`
- `reading_roll_launch` → `spell_shield_form1`, `spell_shield_form2`

The two `sound_112` emitters are left intact (already `EmitterLifeTime`-capped, no longer loop).
Trade-off: the scroll-cast is now **sound-only** (no hand FX during the cast), which is the accepted
cost of eliminating a forever-stuck particle. See `reading_roll.patch` for the exact edits.

### Apply / environment notes
- Live install moved to **`H:\Archeage5\game_pak`** (was `H:\AAFree50\`). `H:\AAFree50_extracted`
  still holds the pristine extracted data (diff base for the patch).
- Swap with the AAfree "ZERO" reader:
  `AAPakCLI.exe -o "H:\Archeage5\game_pak" +d "<stage>" game +x`
  (`<stage>\libs\particles\abillity_skill_table_m.xml` = patched file).
- Only the in-game client locks `game_pak`; **`AAEmu.Launcher` does NOT** — verify with a
  `FileShare.None` open before writing. After swapping, relaunch the game (pak is read at start).
- Verified live: file count stays **336952**, in-pak md5 == patched master.
