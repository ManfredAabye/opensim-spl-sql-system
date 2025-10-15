BEGIN;

CREATE TABLE IF NOT EXISTS splassets (
    id CHAR(36) NOT NULL PRIMARY KEY,
    name VARCHAR(64) NOT NULL,
    description VARCHAR(64) NOT NULL,
    type SMALLINT NOT NULL,
    hash CHAR(80) NOT NULL,
    create_time INTEGER DEFAULT 0,
    access_time INTEGER DEFAULT 0,
    asset_flags INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS idx_splassets_type ON splassets (type);
CREATE INDEX IF NOT EXISTS idx_splassets_hash ON splassets (hash);
CREATE INDEX IF NOT EXISTS idx_splassets_create_time ON splassets (create_time);
CREATE INDEX IF NOT EXISTS idx_splassets_access_time ON splassets (access_time);

COMMIT;