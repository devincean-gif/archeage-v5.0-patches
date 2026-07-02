-- Target: Game/Data/compact.sqlite3 (static client data) -- NOT MariaDB.
-- Removes exact-duplicate (npc_id, mount_skill_id) rows that MateManager loads,
-- warns on ("Duplicate entry for npc_mount_skills"), then skips. Functionally a no-op
-- to remove them; it just silences ~1,403 startup warnings.
-- Before: 2875 rows / 1472 distinct pairs.  After: 1472 rows.
-- Apply:  sqlite3 ~/aaemu-50/Game/Data/compact.sqlite3 < npc_mount_skills-dedup.sql
DELETE FROM npc_mount_skills
WHERE rowid NOT IN (SELECT MIN(rowid) FROM npc_mount_skills GROUP BY npc_id, mount_skill_id);
