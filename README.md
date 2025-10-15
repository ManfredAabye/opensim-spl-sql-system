# SplAssets - OpenSim Database Sharding System

SplAssets is a high-performance database sharding system for OpenSim assets that distributes assets across multiple database shards based on UUID distribution. This system provides improved performance and scalability for large OpenSim grids.

## Features

- **Database Sharding**: Distributes assets across multiple shards based on UUID first 4 characters
- **Multiple Database Support**: Works with MySQL and PostgreSQL
- **Flexible Deployment**: Support for separate tables or separate databases
- **Consistent Distribution**: Even distribution of assets across shards
- **Management Commands**: Built-in console commands for monitoring and maintenance
- **HyperGrid Support**: Includes HyperGrid-compatible asset service
- **Fallback Support**: Can fallback to existing asset services during migration

## Architecture

SplAssets uses the first 4 hexadecimal characters of asset UUIDs to determine which shard an asset belongs to. This provides:

- Deterministic asset location
- Even distribution across shards
- Consistent performance regardless of shard count
- Support for 10, 20, 50 or custom shard counts

## Installation

1. **Copy Files**: Copy all source files to your OpenSim source tree:
   - `OpenSim/Data/ISplAssetData.cs` - Interface definition
   - `OpenSim/Data/MySQL/MySQLSPLAssetData.cs` - MySQL implementation
   - `OpenSim/Data/PGSQL/PGSQLSPLAssetData.cs` - PostgreSQL implementation
   - `OpenSim/Services/SplAssetService/SplAssetService.cs` - Main service
   - `OpenSim/Services/HypergridService/HGSplAssetService.cs` - HyperGrid service

2. **Database Migrations**: Copy migration files:
   - `OpenSim/Data/MySQL/Resources/SplAssetsStore_*.sql`
   - `OpenSim/Data/PGSQL/Resources/SplAssetsStore_*.sql`

3. **Compile**: Rebuild OpenSim to include the new SplAssets components

4. **Configure**: Update your configuration files (see Configuration section)

## Configuration

### Basic MySQL Configuration (Separate Tables)

```ini
[AssetService]
    LocalServiceModule = "OpenSim.Services.SplAssetService.dll:SplAssetConnector"
    ConnectionString = "Data Source=localhost;Database=opensim;User ID=opensim;Password=***;SplShards=10;SplMode=table"
    StorageProvider = "OpenSim.Data.MySQL.dll"
    Realm = "splassets"
```

### MySQL with Separate Databases

```ini
[AssetService]
    LocalServiceModule = "OpenSim.Services.SplAssetService.dll:SplAssetConnector"
    ConnectionString = "Data Source=localhost;Database=opensim;User ID=opensim;Password=***;SplShards=20;SplMode=database;SplDbPrefix=opensim_spl"
    StorageProvider = "OpenSim.Data.MySQL.dll"
    Realm = "splassets"
```

### PostgreSQL Configuration

```ini
[AssetService]
    LocalServiceModule = "OpenSim.Services.SplAssetService.dll:SplAssetConnector"
    ConnectionString = "Server=localhost;Database=opensim;User Id=opensim;Password=***;SplShards=10;SplMode=table"
    StorageProvider = "OpenSim.Data.PGSQL.dll"
    Realm = "splassets"
```

### HyperGrid Support

```ini
[HGAssetService]
    LocalServiceModule = "OpenSim.Services.HypergridService.dll:HGSplAssetService"
    ConnectionString = "Data Source=localhost;Database=opensim;User ID=opensim;Password=***;SplShards=10;SplMode=table"
    StorageProvider = "OpenSim.Data.MySQL.dll"
    Realm = "splassets"
    UserAccountsService = "OpenSim.Services.UserAccountService.dll:UserAccountService"
```

## Configuration Parameters

### SplAsset-Specific Parameters

- **SplShards**: Number of shards (recommended: 10, 20, or 50)
- **SplMode**:
  - `"table"` - Use separate tables in same database (recommended)
  - `"database"` - Use separate databases
- **SplDbPrefix**: Database name prefix when using separate databases

These parameters are automatically filtered out of the connection string for standard database operations.

## Console Commands

SplAssets provides several console commands for monitoring and maintenance:

- `show assets` - Display total asset count and shard distribution
- `show digest <ID>` - Show detailed information about a specific asset
- `show shards` - Display statistics for all shards
- `shard info <ID>` - Show which shard contains a specific asset
- `verify shards` - Check connectivity and integrity of all shards
- `delete asset <ID>` - Delete an asset from the appropriate shard
- `import <conn> <table> [<start> <count>]` - Import assets from legacy database
- `force import <conn> <table> [<start> <count>]` - Import assets, overwriting existing

## Migration from Existing Asset Systems

1. **Setup SplAssets**: Configure SplAssets alongside your existing asset service
2. **Import Assets**: Use the import command to migrate existing assets
3. **Test**: Verify asset access and functionality
4. **Switch Over**: Update configuration to use SplAssets as primary service
5. **Cleanup**: Remove old asset service configuration

Example import command:

```bash
import "Data Source=localhost;Database=opensim_old;User ID=opensim;Password=***" assets
```

## Performance Considerations

- **Shard Count**: More shards = better parallelization, but more overhead
  - Small grids (< 100K assets): 10 shards
  - Medium grids (100K - 1M assets): 20 shards
  - Large grids (> 1M assets): 50+ shards

- **Database Mode**:
  - Table mode: Simpler setup, shared connection pools
  - Database mode: Better isolation, requires more connections

- **Indexing**: Ensure proper database indexes are created (handled by migrations)

## Troubleshooting

### Common Issues

1. **Connection Errors**: Check that SplAsset parameters are properly formatted
2. **Migration Failures**: Ensure database user has CREATE TABLE permissions
3. **Missing Assets**: Use `verify shards` to check shard integrity
4. **Performance Issues**: Monitor shard distribution with `show shards`

### Logging

Enable debug logging for SplAssets:

```ini
[Logging]
    LogLevel = DEBUG
    Console = WARN
```

Look for `[SPLASSETS]` log entries for detailed information.

## Database Schema

Each shard contains a table with the following structure:

```sql
CREATE TABLE splassets (
    id CHAR(36) NOT NULL PRIMARY KEY,
    name VARCHAR(64) NOT NULL,
    description VARCHAR(64) NOT NULL,
    type TINYINT(4) NOT NULL,
    hash CHAR(80) NOT NULL,
    create_time INT(11) DEFAULT 0,
    access_time INT(11) DEFAULT 0,
    asset_flags INT(11) NOT NULL DEFAULT 0,
    -- Indexes for performance
    INDEX idx_type (type),
    INDEX idx_hash (hash),
    INDEX idx_create_time (create_time),
    INDEX idx_access_time (access_time)
);
```

## Development Status

- ✅ Core sharding functionality
- ✅ MySQL support
- ✅ PostgreSQL support
- ✅ HyperGrid integration
- ✅ Console commands
- ✅ Asset metadata handling
- ⚠️ Asset data storage (currently requires fallback service)
- ⚠️ Full standalone operation

## Future Enhancements

- Complete asset data storage in database (eliminate fallback dependency)
- Asset data compression
- Automatic shard rebalancing
- Cross-shard asset migration tools
- Advanced monitoring and statistics

## Support

For issues, questions, or contributions related to SplAssets, please refer to the OpenSim community forums and development channels.

## License

SplAssets is released under the same BSD license as OpenSim. See the individual source files for full license text.