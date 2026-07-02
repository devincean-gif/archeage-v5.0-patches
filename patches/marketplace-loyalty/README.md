# Marketplace on Loyalty token currency (5.0)

Mirrors the 1.2 grindable cash shop, for the 5.0 from-source eval (aaemu_game_5070).

## What it does
- The ICS (in-game cash shop) tables shipped empty. Imported the upstream example catalog
  (342 menu / 165 shop items / 187 SKUs) and forced every SKU to the Loyalty currency
  (CashShopCurrencyType.Loyalty = 2), so the whole shop is buyable with the in-game,
  playtime-earned Loyalty token (shown client-side as BmPoint). No real cash involved.
- Loyalty is made grindable via playtime in CharacterSettings.json:
  TickAmount 0->10 (online), TickAmountPremium 0->15, every TickMinutes=5 (so ~120/hr online),
  plus DailyLogin 5.
- 5.0's CashShopBuyTask already implements the Loyalty path fully (cost check =
  IngameShopNotEnoughBmMileage; deduction = AccountManager.AddLoyalty(account, -price)).
  Loyalty lives on aaemu_game.accounts.loyalty. No code change was required.

## Apply (DB = aaemu_game_5070)
1. mysql ... aaemu_game_5070 < SQL/examples/example-ics-default-en.sql
2. UPDATE ics_skus SET currency = 2;            -- everything priced in Loyalty
3. CharacterSettings.json: Loyalty.TickAmount=10, TickAmountPremium=15 (deploy + source tree;
   build-deploy.sh does NOT exclude CharacterSettings.json, so the source copy must match).
4. Restart aaemu-game-50 (CashShopManager.Load reads the ICS tables at startup).

## Notes / tuning
- Prices kept from the example catalog: 15..14000, avg ~1249 Loyalty.
- Granting Loyalty manually: UPDATE accounts SET loyalty = loyalty + N WHERE account_id = ?;
- FUTURE (as on 1.2): vote/recommend website -> reward Loyalty.
- Some example SKUs may reference item templates absent from the trimmed AAFree compact.sqlite3;
  those individual buys would fail at grant time (shop still displays). Prune per-item if found.
