BEGIN;

CREATE TABLE IF NOT EXISTS `splassets` (
    `id` CHAR(36) NOT NULL PRIMARY KEY,
    `name` VARCHAR(64) NOT NULL,
    `description` VARCHAR(64) NOT NULL,
    `type` TINYINT(4) NOT NULL,
    `hash` CHAR(80) NOT NULL,
    `create_time` INT(11) DEFAULT 0,
    `access_time` INT(11) DEFAULT 0,
    `asset_flags` INT(11) NOT NULL DEFAULT 0,
    INDEX `idx_type` (`type`),
    INDEX `idx_hash` (`hash`),
    INDEX `idx_create_time` (`create_time`),
    INDEX `idx_access_time` (`access_time`)
) ENGINE=InnoDB;

COMMIT;