#!/bin/bash
# Export the recorded NPC-floor navmesh (built by walking caves with /sg true) for sharing.
# navigation_mesh_raw = per-step samples; navigation_mesh = compacted. Keyed by zone_id.
# Auto-scrubs glitch samples (impossible Z from falls/zone-transitions) + tiny stray zones first.
# Import on another server: mysql -u aaemu -p<pw> aaemu_game_5070 < server_navmesh_floors.sql
set -e
DB=aaemu_game_5070
OUT=${1:-~/server_navmesh_floors.sql}
echo "[scrub] removing impossible-Z (>500) glitch samples + <5-sample stray zones..."
mysql -u aaemu -pCHANGEME $DB -e "DELETE FROM navigation_mesh_raw WHERE az>500 OR bz>500 OR cz>500; DELETE FROM navigation_mesh WHERE az>500 OR bz>500 OR cz>500; DELETE FROM navigation_mesh_raw WHERE zone_id IN (SELECT z FROM (SELECT zone_id z FROM navigation_mesh_raw GROUP BY zone_id HAVING COUNT(*)<5) t);"
mysqldump -u aaemu -pCHANGEME $DB navigation_mesh_raw navigation_mesh > "$OUT"
echo "wrote $OUT"
mysql -u aaemu -pCHANGEME $DB -e "SELECT zone_id, COUNT(*) triangles, ROUND(MIN(az),1) minZ, ROUND(MAX(az),1) maxZ FROM navigation_mesh_raw GROUP BY zone_id ORDER BY zone_id;"
