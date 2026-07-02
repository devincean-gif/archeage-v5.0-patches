# Quest-offer cutscene freezes when the server rejects the accept (2026-06-24)

## Symptom
Talking to a quest giver (e.g. Temple Priestess, quest 8000131 "Far away from the distraught world"),
clicking through the offer and pressing **Accept** left the player **frozen in the full-screen quest-offer
cutscene** — X, Esc, and Back all dead. Relogging cleared it, but it recurred on the next accept. No
server error logged.

## Root cause
`CSStartQuestContextPacket` → `CharacterQuests.AddQuest()`. The client opens the offer cutscene and
disables its buttons until the server confirms the start (`SCQuestContextStartedPacket`). But several
`AddQuest` rejection paths just `return false` **without sending anything to the client**, so it waits
forever:
- **duplicate active quest** (`ActiveQuests.ContainsKey`) — the actual trigger here: the player already
  held 8000131, so re-accepting was silently rejected.
- **start-component requirements failed** (`CanComponentRun` false).

The "already completed & not repeatable" path already avoided this by calling
`SendErrorMessage(QuestDailyLimit)`, which the client treats as a reply and dismisses the cutscene.

## Fix
Send a client error reply on the two silent rejection paths so the offer cutscene always dismisses
(`Owner.SendErrorMessage(ErrorMessageType.AlreadyRequested)`). General — fixes the freeze for any quest a
player re-clicks while already holding it, or can't meet start requirements for.

## Files
- `CharacterQuests.cs.diff` — error reply on duplicate-active and requirements-failed rejections

## Verification
Build clean (0 errors); deployed service-stopped. Confirmed in-game 2026-06-24 (restart cleared the
frozen client; re-accepting a held quest now dismisses cleanly instead of freezing).
