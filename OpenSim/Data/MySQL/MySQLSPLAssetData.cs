/*
 * Copyright (c) Contributors, http://opensimulator.org/
 * See CONTRIBUTORS.TXT for a full list of copyright holders.
 *
 * Redistribution and use in source and binary forms, with or without
 * modification, are permitted provided that the following conditions are met:
 *     * Redistributions of source code must retain the above copyright
 *       notice, this list of conditions and the following disclaimer.
 *     * Redistributions in binary form must reproduce the above copyright
 *       notice, this list of conditions and the following disclaimer in the
 *       documentation and/or other materials provided with the distribution.
 *     * Neither the name of the OpenSimulator Project nor the
 *       names of its contributors may be used to endorse or promote products
 *       derived from this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE DEVELOPERS ``AS IS'' AND ANY
 * EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
 * WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL THE CONTRIBUTORS BE LIABLE FOR ANY
 * DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
 * (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
 * LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
 * ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
 * (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
 * SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
 */

using System;
using System.Data;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using MySql.Data.MySqlClient;
using log4net;
using OpenMetaverse;
using OpenSim.Framework;
using OpenSim.Data.MySQL;
using OpenSim.Data;

namespace OpenSim.Data.MySQL
{
    /// <summary>
    /// MySQL Sharded Asset Database Plugin for SplAssets System
    /// Distributes assets across multiple database shards based on UUID distribution
    /// </summary>
    public class MySQLSPLAssetData : MySQLGenericTableHandler<AssetBase>, ISplAssetDataPlugin
    {
        private static readonly ILog m_log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);
        
        protected string m_ConnectionString;
        protected int m_ShardCount = 10; // Default to 10 shards
        protected string m_DatabasePrefix = "opensim_spl"; // Default prefix for separate databases
        protected bool m_UseSeparateDatabases = false; // Use separate DBs or separate tables
        protected Dictionary<string, int> m_UuidShardMap; // UUID first 4 chars -> shard mapping
        
        protected int DaysBetweenAccessTimeUpdates = 30;

        public MySQLSPLAssetData(string connectionString, string realm) :
                base(connectionString, realm, "SplAssetsData")
        {
        }

        public MySQLSPLAssetData(string connectionString, string realm, int lifeTime) :
                base(connectionString, realm, lifeTime, "SplAssetsData")
        {
        }

        #region IPlugin Members

        public string Version { get { return "1.0.0.0"; } }

        public void Initialise(string connect)
        {
            // Parse SPL-specific connection parameters
            ParseSplParameters(connect);
            
            // Initialize base class
            m_ConnectionString = connect;
            
            // Initialize shard mapping
            InitializeShardMapping();
            
            // Initialize shards
            InitializeShards();
        }

        /// <summary>
        /// Parse SplAsset specific connection parameters and clean connection string
        /// </summary>
        private void ParseSplParameters(string connectionString)
        {
            List<string> validParams = new List<string>();
            
            foreach (string param in connectionString.Split(';'))
            {
                string trimmed = param.Trim();
                if (string.IsNullOrEmpty(trimmed))
                    continue;
                
                string[] keyValue = trimmed.Split('=');
                if (keyValue.Length != 2)
                {
                    validParams.Add(trimmed);
                    continue;
                }
                
                string key = keyValue[0].Trim().ToLower();
                string value = keyValue[1].Trim();
                
                switch (key)
                {
                    case "splshards":
                        if (int.TryParse(value, out int shards) && shards > 0)
                        {
                            m_ShardCount = shards;
                            m_log.InfoFormat("[SPLASSETS]: Configured for {0} shards", m_ShardCount);
                        }
                        break;
                        
                    case "splmode":
                        if (value.ToLower() == "database")
                        {
                            m_UseSeparateDatabases = true;
                            m_log.Info("[SPLASSETS]: Using separate databases mode");
                        }
                        else if (value.ToLower() == "table")
                        {
                            m_UseSeparateDatabases = false;
                            m_log.Info("[SPLASSETS]: Using separate tables mode");
                        }
                        break;
                        
                    case "spldbprefix":
                        m_DatabasePrefix = value;
                        m_log.InfoFormat("[SPLASSETS]: Database prefix set to: {0}", m_DatabasePrefix);
                        break;
                        
                    default:
                        // Keep all other standard MySQL parameters
                        validParams.Add(trimmed);
                        break;
                }
            }
            
            // Rebuild clean connection string without SPL parameters
            m_ConnectionString = string.Join(";", validParams);
            
            m_log.DebugFormat("[SPLASSETS]: Cleaned connection string (SPL params removed)");
        }

        /// <summary>
        /// Initialize UUID to shard mapping for consistent distribution
        /// </summary>
        private void InitializeShardMapping()
        {
            m_UuidShardMap = new Dictionary<string, int>();
            
            // Generate all possible 4-character hex combinations (0000-FFFF = 65536 combinations)
            // Distribute them evenly across shards
            for (int i = 0; i < 65536; i++)
            {
                string hexKey = i.ToString("X4");
                int shardId = i % m_ShardCount;
                m_UuidShardMap[hexKey] = shardId;
            }
            
            m_log.InfoFormat("[SPLASSETS]: Initialized UUID mapping for {0} shards", m_ShardCount);
        }

        /// <summary>
        /// Initialize all shard databases/tables
        /// </summary>
        private void InitializeShards()
        {
            for (int shardId = 0; shardId < m_ShardCount; shardId++)
            {
                try
                {
                    string connectionString = GetShardConnectionString(shardId);
                    
                    using (MySqlConnection conn = new MySqlConnection(connectionString))
                    {
                        // For separate database mode, create database if needed
                        if (m_UseSeparateDatabases)
                        {
                            // Connect without database specification to create it
                            string createDbConnStr = connectionString.Replace($"Database={GetShardDatabaseName(shardId)}", "");
                            using (MySqlConnection createConn = new MySqlConnection(createDbConnStr))
                            {
                                createConn.Open();
                                using (MySqlCommand cmd = new MySqlCommand($"CREATE DATABASE IF NOT EXISTS `{GetShardDatabaseName(shardId)}`", createConn))
                                {
                                    cmd.ExecuteNonQuery();
                                }
                                createConn.Close();
                            }
                        }
                        
                        conn.Open();
                        
                        // Run migration to ensure table exists
                        Migration m = new Migration(conn, GetAssembly(), "SplAssetsStore");
                        m.Update();

                        // If using table sharding, ensure shard table exists
                        if (!m_UseSeparateDatabases)
                        {
                            EnsureShardTable(conn, shardId);
                        }

                        conn.Close();
                    }
                }
                catch (Exception e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Failed to initialize shard {0}: {1}", shardId, e.Message);
                    throw;
                }
            }
            
            m_log.InfoFormat("[SPLASSETS]: Successfully initialized {0} shards", m_ShardCount);
        }

        private void EnsureShardTable(MySqlConnection conn, int shardId)
        {
            string shardTable = GetShardTableName(shardId);
            string checkSql = $"SHOW TABLES LIKE '{shardTable}'";
            
            using (MySqlCommand cmd = new MySqlCommand(checkSql, conn))
            {
                object result = cmd.ExecuteScalar();
                if (result == null)
                {
                    // Create shard table based on main table structure
                    string createSql = $"CREATE TABLE `{shardTable}` LIKE `{m_Table}`";
                    using (MySqlCommand createCmd = new MySqlCommand(createSql, conn))
                    {
                        createCmd.ExecuteNonQuery();
                        m_log.InfoFormat("[SPLASSETS]: Created shard table {0}", shardTable);
                    }
                }
            }
        }

        public void Initialise()
        {
            throw new NotImplementedException();
        }

        public void Dispose() { }

        public string Name
        {
            get { return "MySQL SplAsset storage engine"; }
        }

        #endregion

        #region Shard Helper Methods

        private int GetShardId(string assetId)
        {
            // Extract first 4 characters from UUID (without dashes)
            string cleanId = assetId.Replace("-", "").ToUpper();
            if (cleanId.Length < 4)
                return 0; // Default to shard 0 for invalid UUIDs
            
            string firstFour = cleanId.Substring(0, 4);
            
            if (m_UuidShardMap.ContainsKey(firstFour))
                return m_UuidShardMap[firstFour];
            
            // Fallback calculation
            int hexValue = int.Parse(firstFour, NumberStyles.HexNumber);
            return hexValue % m_ShardCount;
        }

        private string GetShardTableName(int shardId)
        {
            if (m_UseSeparateDatabases)
                return m_Table; // Use original table name in separate database
            else
                return $"{m_Table}_{shardId:D2}"; // assets_00, assets_01, etc.
        }

        private string GetShardDatabaseName(int shardId)
        {
            return $"{m_DatabasePrefix}_{shardId:D2}";
        }

        private string GetShardConnectionString(int shardId)
        {
            if (!m_UseSeparateDatabases)
                return m_ConnectionString; // Same database, different tables
            
            // Different database per shard
            string[] parts = m_ConnectionString.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Trim().ToLower().StartsWith("database=") || 
                    parts[i].Trim().ToLower().StartsWith("initial catalog="))
                {
                    parts[i] = $"Database={GetShardDatabaseName(shardId)}";
                    break;
                }
            }
            return string.Join(";", parts);
        }

        private MySqlConnection GetShardConnection(string assetId)
        {
            int shardId = GetShardId(assetId);
            return new MySqlConnection(GetShardConnectionString(shardId));
        }

        private string GetShardTable(string assetId)
        {
            int shardId = GetShardId(assetId);
            return GetShardTableName(shardId);
        }

        #endregion

        private bool ExecuteNonQuery(MySqlCommand cmd)
        {
            using (MySqlConnection conn = new MySqlConnection(m_ConnectionString))
            {
                try
                {
                    conn.Open();
                }
                catch (MySqlException e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Database open failed with {0}", e.ToString());
                    return false;
                }

                cmd.Connection = conn;
                try
                {
                    cmd.ExecuteNonQuery();
                }
                catch (MySqlException e)
                {
                    cmd.Connection = null;
                    conn.Close();
                    m_log.ErrorFormat("[SPLASSETS]: Query {0} failed with {1}", cmd.CommandText, e.ToString());
                    return false;
                }
                conn.Close();
                cmd.Connection = null;
            }

            return true;
        }

        #region ISplAssetDataPlugin Members

        public AssetMetadata Get(string id, out string hash)
        {
            hash = String.Empty;
            AssetMetadata meta = new AssetMetadata();

            using (MySqlConnection conn = GetShardConnection(id))
            {
                try
                {
                    conn.Open();
                }
                catch (MySqlException e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Database open failed with {0}", e.ToString());
                    return null;
                }

                string tableName = GetShardTable(id);
                using (MySqlCommand cmd = conn.CreateCommand())
                {
                    cmd.CommandText = String.Format("select id, name, description, type, hash, create_time, asset_flags, access_time from {0} where id = ?id", tableName);
                    cmd.Parameters.AddWithValue("?id", id);

                    using (IDataReader reader = cmd.ExecuteReader())
                    {
                        if (!reader.Read())
                            return null;

                        hash = reader["hash"].ToString();

                        meta.ID = id;
                        meta.FullID = new UUID(id);

                        meta.Name = reader["name"].ToString();
                        meta.Description = reader["description"].ToString();
                        meta.Type = (sbyte)Convert.ToInt32(reader["type"]);
                        meta.ContentType = SLUtil.SLAssetTypeToContentType(meta.Type);
                        meta.CreationDate = Util.ToDateTime(Convert.ToInt32(reader["create_time"]));
                        meta.Flags = (AssetFlags)Convert.ToInt32(reader["asset_flags"]);

                        int AccessTime = Convert.ToInt32(reader["access_time"]);
                        UpdateAccessTime(id, AccessTime);
                    }
                }
                conn.Close();
            }

            return meta;
        }

        private void UpdateAccessTime(string AssetID, int AccessTime)
        {
            // Reduce DB work by only updating access time if asset hasn't recently been accessed
            // 0 By Default, Config option is "DaysBetweenAccessTimeUpdates"
            if (DaysBetweenAccessTimeUpdates > 0 && (DateTime.UtcNow - Utils.UnixTimeToDateTime(AccessTime)).TotalDays < DaysBetweenAccessTimeUpdates)
                return;

            using (MySqlConnection conn = GetShardConnection(AssetID))
            {
                try
                {
                    conn.Open();
                }
                catch (MySqlException e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Database open failed with {0}", e.ToString());
                    return;
                }

                string tableName = GetShardTable(AssetID);
                using (MySqlCommand cmd = conn.CreateCommand())
                {
                    cmd.CommandText = String.Format("update {0} set access_time = ?access_time where id = ?id", tableName);

                    cmd.Parameters.AddWithValue("?id", AssetID);
                    cmd.Parameters.AddWithValue("?access_time", (int)Utils.DateTimeToUnixTime(DateTime.UtcNow));

                    cmd.ExecuteNonQuery();
                }
                conn.Close();
            }
        }

        public bool Store(AssetMetadata meta, string hash)
        {
            try
            {
                string oldhash;
                AssetMetadata existingAsset = Get(meta.ID, out oldhash);

                using (MySqlConnection conn = GetShardConnection(meta.ID))
                {
                    conn.Open();

                    string tableName = GetShardTable(meta.ID);
                    MySqlCommand cmd = conn.CreateCommand();

                    if (existingAsset == null)
                    {
                        cmd.CommandText = String.Format("insert into {0} (id, name, description, type, hash, create_time, access_time, asset_flags) values ( ?id, ?name, ?description, ?type, ?hash, ?create_time, ?access_time, ?asset_flags)", tableName);

                        cmd.Parameters.AddWithValue("?id", meta.ID);
                        cmd.Parameters.AddWithValue("?name", meta.Name);
                        cmd.Parameters.AddWithValue("?description", meta.Description);
                        cmd.Parameters.AddWithValue("?type", meta.Type.ToString());
                        cmd.Parameters.AddWithValue("?hash", hash);
                        cmd.Parameters.AddWithValue("?create_time", Utils.DateTimeToUnixTime(meta.CreationDate));
                        cmd.Parameters.AddWithValue("?access_time", Utils.DateTimeToUnixTime(DateTime.UtcNow));
                        cmd.Parameters.AddWithValue("?asset_flags", meta.Flags);

                        cmd.ExecuteNonQuery();

                        cmd.Dispose();
                    }
                    else
                    {
                        // Update existing asset
                        cmd.CommandText = String.Format("update {0} set name = ?name, description = ?description, type = ?type, hash = ?hash, access_time = ?access_time, asset_flags = ?asset_flags where id = ?id", tableName);

                        cmd.Parameters.AddWithValue("?id", meta.ID);
                        cmd.Parameters.AddWithValue("?name", meta.Name);
                        cmd.Parameters.AddWithValue("?description", meta.Description);
                        cmd.Parameters.AddWithValue("?type", meta.Type.ToString());
                        cmd.Parameters.AddWithValue("?hash", hash);
                        cmd.Parameters.AddWithValue("?access_time", Utils.DateTimeToUnixTime(DateTime.UtcNow));
                        cmd.Parameters.AddWithValue("?asset_flags", meta.Flags);

                        cmd.ExecuteNonQuery();
                        cmd.Dispose();
                    }

                    conn.Close();
                }
            }
            catch (Exception e)
            {
                m_log.ErrorFormat("[SPLASSETS]: MySQL failure creating asset {0} with name \"{1}\". Error: {2}", meta.ID, meta.Name, e.Message);
                return false;
            }

            return true;
        }

        public bool[] AssetsExist(UUID[] uuids)
        {
            if (uuids.Length == 0)
                return new bool[0];

            // Group UUIDs by shard for efficient querying
            Dictionary<int, List<UUID>> shardGroups = new Dictionary<int, List<UUID>>();
            for (int i = 0; i < uuids.Length; i++)
            {
                int shardId = GetShardId(uuids[i].ToString());
                if (!shardGroups.ContainsKey(shardId))
                    shardGroups[shardId] = new List<UUID>();
                shardGroups[shardId].Add(uuids[i]);
            }

            HashSet<UUID> exists = new HashSet<UUID>();

            // Query each shard
            foreach (var kvp in shardGroups)
            {
                int shardId = kvp.Key;
                List<UUID> shardUuids = kvp.Value;
                string tableName = GetShardTableName(shardId);
                string connectionString = GetShardConnectionString(shardId);

                string ids = "'" + string.Join("','", shardUuids) + "'";
                string sql = string.Format("SELECT id FROM {0} WHERE id IN ({1})", tableName, ids);

                using (MySqlConnection conn = new MySqlConnection(connectionString))
                {
                    conn.Open();
                    using (MySqlCommand cmd = new MySqlCommand(sql, conn))
                    {
                        using (MySqlDataReader dbReader = cmd.ExecuteReader())
                        {
                            while (dbReader.Read())
                            {
                                UUID id = new UUID(dbReader["id"].ToString());
                                exists.Add(id);
                            }
                        }
                    }
                    conn.Close();
                }
            }

            bool[] results = new bool[uuids.Length];
            for (int i = 0; i < uuids.Length; i++)
                results[i] = exists.Contains(uuids[i]);

            return results;
        }

        public bool Delete(string id)
        {
            using (MySqlConnection conn = GetShardConnection(id))
            {
                conn.Open();

                string tableName = GetShardTable(id);
                using (MySqlCommand cmd = new MySqlCommand())
                {
                    cmd.CommandText = String.Format("delete from {0} where id = ?id", tableName);
                    cmd.Parameters.AddWithValue("?id", id);
                    cmd.Connection = conn;
                    cmd.ExecuteNonQuery();
                }
                conn.Close();
            }

            return true;
        }

        public void Import(string conn, string table, int start, int count, bool force, SplStoreDelegate store)
        {
            // Import functionality - distribute imported assets across shards
            using (MySqlConnection connection = new MySqlConnection(conn))
            {
                connection.Open();

                using (MySqlCommand cmd = connection.CreateCommand())
                {
                    string limit = String.Empty;
                    if (count != -1)
                    {
                        limit = String.Format(" limit {0},{1}", start, count);
                    }

                    cmd.CommandText = String.Format("select id, name, description, type, hash, create_time, asset_flags, access_time from {0}{1}", table, limit);

                    MainConsole.Instance.Output("Querying database");
                    using (IDataReader reader = cmd.ExecuteReader())
                    {
                        MainConsole.Instance.Output("Reading data");

                        while (reader.Read())
                        {
                            if ((reader["id"] != null) && (reader["hash"] != null))
                            {
                                AssetMetadata meta = new AssetMetadata();

                                meta.ID = reader["id"].ToString();
                                meta.FullID = new UUID(meta.ID);

                                meta.Name = reader["name"].ToString();
                                meta.Description = reader["description"].ToString();
                                meta.Type = (sbyte)Convert.ToInt32(reader["type"]);
                                meta.ContentType = SLUtil.SLAssetTypeToContentType(meta.Type);
                                meta.CreationDate = Util.ToDateTime(Convert.ToInt32(reader["create_time"]));
                                meta.Flags = (AssetFlags)Convert.ToInt32(reader["asset_flags"]);

                                string hash = reader["hash"].ToString();

                                // Check if we already have this asset in the appropriate shard
                                string existingHash;
                                AssetMetadata existingAsset = Get(meta.ID, out existingHash);
                                if (existingAsset == null || force)
                                {
                                    Store(meta, hash);
                                }
                            }
                        }
                    }
                }

                connection.Close();
            }
        }

        public int Count()
        {
            int count = 0;

            // Count assets across all shards
            for (int shardId = 0; shardId < m_ShardCount; shardId++)
            {
                try
                {
                    string connectionString = GetShardConnectionString(shardId);
                    string tableName = GetShardTableName(shardId);

                    using (MySqlConnection conn = new MySqlConnection(connectionString))
                    {
                        conn.Open();
                        using (MySqlCommand cmd = new MySqlCommand($"SELECT COUNT(*) FROM {tableName}", conn))
                        {
                            count += Convert.ToInt32(cmd.ExecuteScalar());
                        }
                        conn.Close();
                    }
                }
                catch (Exception e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Error counting assets in shard {0}: {1}", shardId, e.Message);
                }
            }

            return count;
        }

        // SplAssets specific methods
        public int GetShardCount()
        {
            return m_ShardCount;
        }

        public string GetShardInfo(string id)
        {
            int shardId = GetShardId(id);
            string cleanId = id.Replace("-", "").ToUpper();
            string firstFour = cleanId.Length >= 4 ? cleanId.Substring(0, 4) : cleanId;
            
            if (m_UseSeparateDatabases)
            {
                return $"Asset {id} -> Shard {shardId:D2}, Database: {GetShardDatabaseName(shardId)}, Table: {m_Table}, First4: {firstFour}";
            }
            else
            {
                return $"Asset {id} -> Shard {shardId:D2}, Table: {GetShardTableName(shardId)}, First4: {firstFour}";
            }
        }

        public Dictionary<int, long> GetShardStatistics()
        {
            Dictionary<int, long> stats = new Dictionary<int, long>();

            for (int shardId = 0; shardId < m_ShardCount; shardId++)
            {
                try
                {
                    string connectionString = GetShardConnectionString(shardId);
                    string tableName = GetShardTableName(shardId);

                    using (MySqlConnection conn = new MySqlConnection(connectionString))
                    {
                        conn.Open();
                        using (MySqlCommand cmd = new MySqlCommand($"SELECT COUNT(*) FROM {tableName}", conn))
                        {
                            stats[shardId] = Convert.ToInt64(cmd.ExecuteScalar());
                        }
                        conn.Close();
                    }
                }
                catch (Exception e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Error getting statistics for shard {0}: {1}", shardId, e.Message);
                    stats[shardId] = -1; // Error indicator
                }
            }

            return stats;
        }

        public bool VerifyShardIntegrity()
        {
            bool allShardsOk = true;

            for (int shardId = 0; shardId < m_ShardCount; shardId++)
            {
                try
                {
                    string connectionString = GetShardConnectionString(shardId);
                    string tableName = GetShardTableName(shardId);

                    using (MySqlConnection conn = new MySqlConnection(connectionString))
                    {
                        conn.Open();
                        
                        // Simple connectivity and table existence check
                        using (MySqlCommand cmd = new MySqlCommand($"SELECT 1 FROM {tableName} LIMIT 1", conn))
                        {
                            cmd.ExecuteScalar();
                        }
                        
                        conn.Close();
                    }
                    
                    m_log.DebugFormat("[SPLASSETS]: Shard {0} integrity check passed", shardId);
                }
                catch (Exception e)
                {
                    m_log.ErrorFormat("[SPLASSETS]: Shard {0} integrity check failed: {1}", shardId, e.Message);
                    allShardsOk = false;
                }
            }

            return allShardsOk;
        }

        #endregion
    }
}