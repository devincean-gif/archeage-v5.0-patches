# data-ops — reproducible data fixes (re-run after fresh AAFree data imports)

These are **data operations**, not code patches. The AAFree 5.0 `compact.sqlite3` and the
world `doodad_spawns_*.json` are imported assets — if they're ever re-imported, these
re-apply our two data fixes. Each script backs up before writing. Both apply on **server
restart** (static data loads at boot).

## 1. apply-english-localization.py  — English server DB
Translates `compact.sqlite3` display columns to English from the built-in `localized_texts`
table (the English is already in the data; .name/.description ship Korean). ~442k rows /
202 table-columns. Safe: server matches by ID not name; in-game text uses the client's own
game_pak localization (unaffected); localized_texts has no model/path identifier columns.
```
python3 apply-english-localization.py /home/user/aaemu-50/Game/Data/compact.sqlite3
```

## 2. remove-farm-clutter.py + farm-clutter-ids.txt  — land cleanup
Removes AAFree player-farm dump doodads from `main_world/doodad_spawns_add.json` (the "added"
layer; base flora is in the same file so it's a SELECTIVE id-based strip, not a nuke).
Total removed in the 2026-06-16 pass: **23,051** (main_world 121,987 -> 98,935 doodads).
```
python3 remove-farm-clutter.py /home/user/aaemu-50/Game/Data/Worlds/main_world/doodad_spawns_add.json
```

### How farm-clutter-ids.txt (59 ids) was built
Identified by English name via localized_texts (no clean category column exists:
place_area_kind_id=0 for all, group_id overlaps, max_time doesn't separate farm from
natural). Name patterns: `Seed Bundle, Spore Bundle, Experia, Compost, Aging Larder,
For Sale Sign, Under Construction, Regrade Brazier, Piglet, Gosling, Duckling, Calf,
Cornucopia Cow, Blizzard Cub, Lamb, Bamboo Coop` + the cage follow-up
(8031 Bamboo Duck Cage, 8032 Bamboo Goose Cage=ingame "Gosling Cage", 972 Bamboo Trap,
2668 Beehive, 2321 Trough, 3990/5720 Cage, 3988 Wolf Cage, 2550 Second Animal Cage).

### EXCLUDED on purpose (do NOT add — false positives / keep):
- Natural: trees, oysters, coral, iron veins, treasure chests, wild flowers, Penshell, Aspen Tree
- Wildlife/baby-mounts (spawn/tame naturally): Elk Calf, Lilyut Foal, Wild Foal, Black Donkey
  Foal, Ynys Sacred Calf, Rohna's/Pet Chicken (ids 5105 5944 5943 4607 5106 5940 5939 4606
  6011 5129 11252 5321 4617)
- Quest/structures: Anno's Cage(2938), Verith's Cage(2146), Worldgates, Carpentry Workbench

### To extend (more clutter found, or other continents)
Uproot one in-game and watch Server.log for `Doodad ... Use: TemplateId: <id>` to get the id,
verify its localized name, add to farm-clutter-ids.txt, re-run (point it at that world's
doodad_spawns_add.json). Was main_world only; other zones (Auroria/ocean) not yet done.
