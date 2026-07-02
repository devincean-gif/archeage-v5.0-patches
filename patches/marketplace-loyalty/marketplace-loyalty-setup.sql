-- Marketplace on Loyalty currency (5.0) - run against aaemu_game_5070
-- Step 1 (run separately first): import the upstream catalog
--   mysql -u aaemu -p<pw> aaemu_game_5070 < SQL/examples/example-ics-default-en.sql
-- Step 2: force every SKU to the in-game Loyalty token (CashShopCurrencyType.Loyalty = 2)
UPDATE ics_skus SET currency = 2;

-- Optional: grant a player Loyalty to test (account 1 = Devincean)
-- UPDATE accounts SET loyalty = loyalty + 5000 WHERE account_id = 1;
