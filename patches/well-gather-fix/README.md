# Well / self-cast gather fix (2026-06-16)

## Symptom
Using a well ("Draw Water", skill 13154) gives no water (item 15694). Same class of
problem for any gatherable doodad whose interaction the client casts self-targeted.

## Root cause
The water/loot chain is intact in the data:
`well doodad -> DoodadFuncUse(skill 13154) -> next phase -> DoodadFuncLootItem -> Water`.
But it only runs when the server calls `doodad.Use()` on the well — which only happens if
the skill TARGETS the well doodad. On this client the well skill is cast **self-targeted**
(`caster == target == player`, no "Doodad Use" ever logged), so `World.Interactions.Use.Execute`
(which only acts `if (target is Doodad)`) never fires `doodad.Use()` -> no loot.

## Fix  (Use.cs.diff)
Add a fallback to `Use.Execute`: when `target` is not a Doodad, search doodads around the
caster (`WorldManager.GetAround<Doodad>(caster, 6f)`) and use the NEAREST one whose current
phase actually responds to this skill (`DoodadManager.Instance.GetFunc(d.FuncGroupId, skillId) != null`),
i.e. `best.Use(caster, skillId)`. That drives the existing, intact DoodadFuncUse chain.

Only doodads that respond to the cast skill match, so it does not disturb normal gathers
(which still hit the `target is Doodad` branch and early-return). No data/client change.

## Verified
Well doodad 94138 (template 3215 "Well") phase 7330 (FakeUse) -> 7331 (LootItem: Water 15694, count 1-5)
-> 7332 (respawn Timer). Player receives water. Bonus: fixes ALL self-cast gather interactions.

## Apply
Use.cs.diff is baked into ~/aaemu-50-src; rebuild via scripts/build-deploy.sh.
