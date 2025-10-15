BEGIN;

-- Add indexes for better performance on sharded tables
ALTER TABLE `splassets` 
ADD INDEX `idx_name` (`name`),
ADD INDEX `idx_asset_flags` (`asset_flags`);

-- Optimize table for large datasets
ALTER TABLE `splassets` 
ENGINE=InnoDB 
ROW_FORMAT=COMPRESSED 
KEY_BLOCK_SIZE=8;

COMMIT;