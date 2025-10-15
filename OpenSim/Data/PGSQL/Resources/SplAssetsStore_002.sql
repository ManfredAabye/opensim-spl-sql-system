BEGIN;

-- Add additional indexes for better performance on sharded tables
CREATE INDEX IF NOT EXISTS idx_splassets_name ON splassets (name);
CREATE INDEX IF NOT EXISTS idx_splassets_asset_flags ON splassets (asset_flags);

-- Add partial index for frequently accessed assets
CREATE INDEX IF NOT EXISTS idx_splassets_recent_access ON splassets (access_time DESC) 
WHERE access_time > EXTRACT(EPOCH FROM NOW() - INTERVAL '30 days');

COMMIT;