# Character Death Penalty (XP + Durability), level-scaled (5.0)

Wires real death penalties into SCUnitDeathPacket (previously hardcoded lostExp=0, durabilityLoss=0).

## Behavior
- No penalty at or below level 15.
- Severity scales linearly: 0 at level 15 to max at level 50 (capped beyond 50).
- Experience loss: 1% (lvl 16) to 5% (lvl 50+) of the current level's exp band.
  Never causes a de-level (clamped to the level floor). Lost exp is added to RecoverableExp
  (recoverable at a Nui statue) and reported via SCExpChangedPacket + SCUnitDeathPacket.
- Durability loss: 1% (lvl 16) to 4% (lvl 50+) of each equipped item's max durability,
  minimum 1 point per item. Pushed to client via SCItemTaskSuccessPacket(DurabilityLoss).
- Applies to all death reasons (including falls), per request.

## Files
- Character.cs         - new ApplyDeathPenalty(out lostExp, out durabilityLossRatio)
- Unit.cs              - DoDie calls ApplyDeathPenalty for Character victims, feeds the packet
- SCUnitDeathPacket.cs - new lostExp / durabilityLossRatio ctor params, writes real values

## Tunables
Edit the percentages in Character.ApplyDeathPenalty (xpPct 0.01-0.05, durPct 0.01-0.04)
and the level window (15..50).
