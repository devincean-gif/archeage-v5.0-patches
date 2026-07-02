**Fix: wells (and self-cast gather skills) not giving items — AAEmu / AAFree 5.0**

**Symptom:** interacting with a well ("Draw Water", skill `13154`) gives no water — the skill fires but nothing drops.

**Cause:** the loot data is fine —
`well doodad → DoodadFuncUse(13154) → next phase → DoodadFuncLootItem → Water`.
It only runs when the server calls `doodad.Use()`, which needs the skill to **target the well doodad**. But the client casts the gather skill **self-targeted** (`caster == target`, no `Doodad ... Use:` ever logs), so `World.Interactions.Use.Execute` — which only acts `if (target is Doodad)` — never calls `doodad.Use()`.

**Fix:** in `Models/Game/World/Interactions/Use.cs`, add a fallback — when the target isn't a doodad, grab the nearest doodad around the caster that actually responds to the cast skill and use it. Drives the existing intact chain; doesn't touch normal (doodad-targeted) gathers.

```cs
if (target is Doodad doodad)
{
    doodad.Use(caster, skillId);
    return;
}

// Fallback: gather skills (e.g. wells) get cast self-targeted, so the doodad is never the
// target and doodad.Use() never runs. Use the nearest doodad that responds to this skill.
if (caster is Character)
{
    var nearby = WorldManager.GetAround<Doodad>(caster, 6f);
    if (nearby != null && nearby.Count > 0)
    {
        Doodad best = null;
        var bestDistSq = float.MaxValue;
        var cp = caster.Transform.World.Position;
        foreach (var d in nearby)
        {
            if (DoodadManager.Instance.GetFunc(d.FuncGroupId, skillId) == null)
                continue;
            var dp = d.Transform.World.Position;
            var distSq = (dp.X-cp.X)*(dp.X-cp.X) + (dp.Y-cp.Y)*(dp.Y-cp.Y) + (dp.Z-cp.Z)*(dp.Z-cp.Z);
            if (distSq < bestDistSq) { bestDistSq = distSq; best = d; }
        }
        best?.Use(caster, skillId);
    }
}
```

Needs `using AAEmu.Game.Core.Managers.UnitManagers;` (DoodadManager), `AAEmu.Game.Core.Managers.World;` (WorldManager), `AAEmu.Game.Models.Game.Char;` (Character).

**Result:** wells give water again, and it fixes *every* self-cast gather interaction (not just wells). 🪣
