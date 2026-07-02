#!/usr/bin/env python3
"""
Translate compact.sqlite3 display text to English, in place, from the built-in
`localized_texts` table (tbl_name, tbl_column_name, idx, en_us). idx == the row's id.

WHY: AAFree 5.0 compact.sqlite3 ships Korean in the .name/.description columns, but the
English is already present in localized_texts (it's how the client localizes). This makes
the SERVER-SIDE data (logs/admin) English. In-game text is unaffected (client uses its own
game_pak localization). Safe: server matches by ID not name; localized_texts holds only
display text (no model/transfer-path identifier columns).

RE-RUN this after any fresh compact.sqlite3 import (it'll be Korean again). Backs up first.

Usage: python3 apply-english-localization.py [/path/to/compact.sqlite3]
"""
import sqlite3, shutil, sys, time

SQ = sys.argv[1] if len(sys.argv) > 1 else "/home/user/aaemu-50/Game/Data/compact.sqlite3"
bak = SQ + ".bak-preEnglish-" + time.strftime("%Y%m%d-%H%M%S")
shutil.copy2(SQ, bak)
print("backup:", bak)

con = sqlite3.connect(SQ); cur = con.cursor()
cur.execute("CREATE INDEX IF NOT EXISTS ix_lt_lookup ON localized_texts(tbl_name,tbl_column_name,idx)")
combos = cur.execute("SELECT DISTINCT tbl_name, tbl_column_name FROM localized_texts").fetchall()
applied = tables = skipped = 0
for tbl, col in combos:
    if not cur.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?", (tbl,)).fetchone():
        skipped += 1; continue
    cols = [r[1] for r in cur.execute(f'PRAGMA table_info("{tbl}")').fetchall()]
    if col not in cols or "id" not in cols:
        skipped += 1; continue
    n = cur.execute(
        f'''UPDATE "{tbl}" SET "{col}" = (SELECT en_us FROM localized_texts lt
              WHERE lt.tbl_name=? AND lt.tbl_column_name=? AND lt.idx="{tbl}".id)
            WHERE EXISTS (SELECT 1 FROM localized_texts lt
              WHERE lt.tbl_name=? AND lt.tbl_column_name=? AND lt.idx="{tbl}".id)''',
        (tbl, col, tbl, col)).rowcount
    applied += n; tables += 1
con.commit(); con.close()
print(f"translated {applied} rows across {tables} table/columns ({skipped} skipped)")
