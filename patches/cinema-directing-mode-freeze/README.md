# Story-quest cinema freeze — directing-mode cinema never advances the quest (2026-06-26)

## Symptom
After watching a story-quest cutscene the player is **frozen**: can't move, Esc does nothing, no menus
work — while the rest of the world keeps moving. Only a force-close + relog recovers. (First seen on
quest 3894, cinema 76, near the end of a Closing-the-Gate-line story step.)

## Root cause
Quest cinemas advance via `QuestActObjCinema`, which subscribes to `OnCinemaStarted`/`OnCinemaEnded`:
- `OnCinemaStarted` sets `player.CurrentlyPlayingCinemaId = <act's CinemaId>`
- `OnCinemaEnded` (from `CSCompletedCinemaPacket`) checks `CurrentlyPlayingCinemaId == CinemaId`, and only
  then `SetObjective(1)` to advance the quest.

The **normal** path fires `OnCinemaStarted` from `CSStartedCinemaPacket`. But **scripted/"directing
mode" cinemas** come through `CSRequestPermissionToPlayCinemaForDirectingModePacket` instead — which was
a **no-op stub** in every AAEmu version (and there is no SC "permission granted" packet in the protocol).
So `OnCinemaStarted` never fired, `CurrentlyPlayingCinemaId` stayed 0, and when the client finished and
sent `CSCompletedCinema`, `OnCinemaEnded` bailed on the id mismatch (0 vs 76). The quest objective never
completed, so the client sat waiting for the quest to acknowledge the cutscene → permanent input lock.

## Fix
In `CSRequestPermissionToPlayCinemaForDirectingModePacket.Read`, fire `OnCinemaStarted` (exactly like the
normal `CSStartedCinemaPacket`) so the active quest's cinema act registers `CurrentlyPlayingCinemaId`.
The subsequent `CSCompletedCinema` then matches, advances the quest objective, and the client releases
control. Harmless when no cinema quest act is subscribed (the event handlers filter by their own ActId).

## Files
- `CSRequestPermissionToPlayCinemaForDirectingModePacket.cs.diff`

## Status
Build clean (0 errors), deployed service-stopped. Needs in-game confirmation on the next directing-mode
story cinema (the one that froze, quest 3894, was already passed via relog).
