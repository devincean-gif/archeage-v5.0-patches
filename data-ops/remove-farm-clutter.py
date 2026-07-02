#!/usr/bin/env python3
"""
Remove AAFree player-farm clutter doodads (seed bundles, livestock, cages, compost,
For Sale signs, etc.) from a world's doodad_spawns_add.json, keeping natural world content.

The clutter UnitIds are in farm-clutter-ids.txt (curated; see README for the name patterns
used to build it and the false-positives that were deliberately EXCLUDED). Re-run after any
fresh spawn-data import. Backs up first. Applies on server restart.

Usage: python3 remove-farm-clutter.py [/path/to/doodad_spawns_add.json] [ids_file]
"""
import json, shutil, sys, time, os

F = sys.argv[1] if len(sys.argv) > 1 else \
    "/home/user/aaemu-50/Game/Data/Worlds/main_world/doodad_spawns_add.json"
ids_file = sys.argv[2] if len(sys.argv) > 2 else \
    os.path.join(os.path.dirname(__file__), "farm-clutter-ids.txt")

ids = {int(x) for x in open(ids_file) if x.strip().isdigit()}
bak = F + ".bak-farmclutter-" + time.strftime("%Y%m%d-%H%M%S")
shutil.copy2(F, bak); print("backup:", bak)

d = json.load(open(F, encoding="utf-8"))
before = len(d)
kept = [e for e in d if e.get("UnitId") not in ids]
json.dump(kept, open(F, "w", encoding="utf-8"))
print(f"removal ids: {len(ids)} | before={before} after={len(kept)} removed={before-len(kept)}")
