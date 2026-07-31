# item-use-skill-lifetime-expired

Items carrying `items.use_skill_lifetime` were created already expired and could never be used.
Files: `ItemManager.cs`, `ItemTemplate.cs`.

Status: **built clean (0 err), DEPLOYED 2026-07-31 18:16 UTC, verified in game.**

---

## Symptom

`/item add self 44647 1` (Red Dragon mount) puts the item in the bag, but its tooltip `Use:` block
reads **`Expired`** and the client refuses to cast, printing **"Can't be used in this state."**

Nothing at all appears in `Server.log` — the client never sends the cast, so there is no server-side
error to find. That combination (a hard client refusal with total server silence) is the tell that
the item data the server *sent* is what is wrong, not anything the server *did*.

## Root cause

`use_skill_lifetime` (43200 on the dragons) is a claim window: the client computes the deadline as
`chargeUseSkillTime + use_skill_lifetime`. `Item.ChargeUseSkillTime` is serialised into the item
packet, but `ItemManager.Create()` never assigned it, so it kept its field initialiser of
`DateTime.MinValue`. The client evaluated `0 + 12h < now` and marked the item expired the instant it
was created.

The template loader was not reading the column either — before this patch,
`grep -rn "use_skill_lifetime"` over the whole tree returned zero hits.

Confirm on any suspect item (the column is `NULL` when unset):

```sql
select id, template_id, charge_use_skill_time from items where template_id = 44647;
```

## Fix

1. `ItemTemplate.UseSkillLifetime` added.
2. Loaded from the `items` table. Safe without touching the query — it is `SELECT * FROM items`.
3. `Create()` stamps `ChargeUseSkillTime = DateTime.UtcNow` when the template has a lifetime, so the
   claim window starts when the item is handed out.

Guarded on `> 0` so items with no lifetime keep `DateTime.MinValue` and nothing else changes.
`SlaveEquip` creation already did this for vehicle equipment; the general path simply never did.

## Existing items

The fix only applies at creation. Items already in the world need a DB update, **and the shard must
be stopped for it** — `ItemManager.LoadUserItems()` reads items once at boot and `SaveManager` will
overwrite a live edit:

```sql
UPDATE items SET charge_use_skill_time = UTC_TIMESTAMP() WHERE id = <itemId>;
```

## Traps

- **The "Eternal Flame Scroll" (item 44918) does not work on this build.** It looks like the
  supported route — the dragon's `use_skill_recharge_restrict_item_id` points at it, its skill 38877
  resolves to effect 70343 -> special effect type **120**, `SpecialEffectType.RechargeItemSkill = 120`
  exists, and `RechargeItemSkill.cs` does exactly `item.ChargeUseSkillTime = DateTime.UtcNow`. It
  still silently no-ops: the cast bar completes, the scroll is not consumed, the column stays `NULL`,
  and **nothing is logged** — no `RechargeItemSkill` debug line (DEBUG is on) and no
  `Unknown special effect: 120` warning, so `SpecialEffect.Apply` is never reached. Item-target casts
  are dropped somewhere upstream. Not chased further; out of scope for this patch.
- `/item expire` is unrelated — it sets `ExpirationTime`, a different field.
- After a failed item-on-item cast both items go grey and unusable client-side, waiting on an
  `SCItemTaskSuccessPacket` that never arrives. Relogging clears it.
- `No items found in container: Bag with templateId: N` is benign noise from `/item add`
  (`AcquireDefaultItemEx` probing for a stack to merge into), not a failure.

## Dragon mount reference

| item  | name         | mate npc | use_skill_lifetime |
|-------|--------------|----------|--------------------|
| 44647 | Red Dragon   | 18259    | 43200              |
| 45129 | Green Dragon | 18414    | 43200              |
| 45130 | Black Dragon | 18415    | 43200              |
| 44795 | Frost Dragon | 18262    | none               |

Frost Dragon was usable before this patch precisely because it has no lifetime, which is what
isolated the cause. All four summon through skill 32211; `item_summon_mates` holds the item -> mate
mapping, and a missing row there means a dud item.

See also `patches/mate-type-dragon-category/` — the dragons needed a second, independent fix before
they behaved as mounts rather than battle pets.
