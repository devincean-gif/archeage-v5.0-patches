-- Mate death / revive cooldown system
-- Adds a nullable revive_time column to `mates`. When a mate dies it is stored with hp=0
-- and revive_time = death + 5 minutes; it cannot be re-summoned until that time passes
-- (or it is revived early via a pet-heal item / NPC pet recovery).
ALTER TABLE `mates`
    ADD COLUMN `revive_time` DATETIME NULL DEFAULT NULL AFTER `created_at`;
