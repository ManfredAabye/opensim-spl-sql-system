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

using log4net;
using Nini.Config;
using OpenMetaverse;
using OpenSim.Data;
using OpenSim.Framework;
using OpenSim.Framework.Serialization.External;
using OpenSim.Services.Base;
using OpenSim.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;

namespace OpenSim.Services.SplAssetService
{
    public class SplAssetConnector : ServiceBase, IAssetService
    {
        private static readonly ILog m_log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

        static System.Text.ASCIIEncoding enc = new System.Text.ASCIIEncoding();

        static byte[] ToCString(string s)
        {
            byte[] ret = enc.GetBytes(s);
            Array.Resize(ref ret, ret.Length + 1);
            ret[ret.Length - 1] = 0;

            return ret;
        }

        protected IAssetLoader m_AssetLoader = null;
        protected ISplAssetDataPlugin m_DataConnector = null;
        protected IAssetService m_FallbackService;
        protected object m_statsLock = new object();
        protected int m_readCount = 0;
        protected int m_readTicks = 0;
        protected int m_missingAssets = 0;
        protected bool m_showStats = true;

        private static bool m_mainInitialized;
        private static object m_initLock = new object();

        private bool m_isMainInstance;

        public SplAssetConnector(IConfigSource config)
            : this(config, "AssetService")
        {
        }

        public SplAssetConnector(IConfigSource config, string configName) : base(config)
        {
            IConfig assetConfig = config.Configs[configName];
            if (assetConfig == null)
                throw new Exception("No AssetService configuration");

            lock (m_initLock)
            {
                if (!m_mainInitialized)
                {
                    m_mainInitialized = true;
                    m_isMainInstance = !assetConfig.GetBoolean("SecondaryInstance", false);

                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "show assets", "show assets", "Show SplAsset stats",
                            HandleShowAssets);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "show digest", "show digest <ID>", "Show asset digest",
                            HandleShowDigest);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "delete asset", "delete asset <ID>",
                            "Delete asset from database",
                            HandleDeleteAsset);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "import", "import <conn> <table> [<start> <count>]",
                            "Import legacy assets",
                            HandleImportAssets);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "force import", "force import <conn> <table> [<start> <count>]",
                            "Import legacy assets, overwriting current content",
                            HandleImportAssets);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "show shards", "show shards", "Show shard statistics",
                            HandleShowShards);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "shard info", "shard info <ID>", "Show shard info for asset ID",
                            HandleShardInfo);
                    MainConsole.Instance.Commands.AddCommand("spl", false,
                            "verify shards", "verify shards", "Verify shard integrity",
                            HandleVerifyShards);
                }
                else
                {
                    m_isMainInstance = false; // yes redundant...
                }
            }

            // Get Database Connector from Asset Config (If present)
            string dllName = assetConfig.GetString("StorageProvider", string.Empty);
            string connectionString = assetConfig.GetString("ConnectionString", string.Empty);
            string realm = assetConfig.GetString("Realm", "splassets");

            int SkipAccessTimeDays = assetConfig.GetInt("DaysBetweenAccessTimeUpdates", 0);

            // If not found above, fallback to Database defaults
            IConfig dbConfig = config.Configs["DatabaseService"];

            if (dbConfig != null)
            {
                if (dllName.Length == 0)
                    dllName = dbConfig.GetString("StorageProvider", String.Empty);

                if (connectionString.Length == 0)
                    connectionString = dbConfig.GetString("ConnectionString", String.Empty);
            }

            // No databse connection found in either config
            if (string.IsNullOrEmpty(dllName))
                throw new Exception("No StorageProvider configured");

            if (string.IsNullOrEmpty(connectionString))
                throw new Exception("Missing database connection string");

            // Create Storage Provider
            m_DataConnector = LoadPlugin<ISplAssetDataPlugin>(dllName);

            if (m_DataConnector == null)
                throw new Exception(string.Format("Could not find a storage interface in the module {0}", dllName));

            // Initialize DB And perform any migrations required
            m_DataConnector.Initialise(connectionString, realm, SkipAccessTimeDays);

            // Setup Fallback Service
            string str = assetConfig.GetString("FallbackService", string.Empty);

            if (str.Length > 0)
            {
                object[] args = new object[] { config };
                m_FallbackService = LoadPlugin<IAssetService>(str, args);
                if (m_FallbackService != null)
                {
                    m_log.Info("[SPLASSETS]: Fallback service loaded");
                }
                else
                {
                    m_log.Error("[SPLASSETS]: Failed to load fallback service");
                }
            }

            // Default is to show stats to retain original behaviour
            m_showStats = assetConfig.GetBoolean("ShowConsoleStats", m_showStats);

            if (m_isMainInstance)
            {
                string loader = assetConfig.GetString("DefaultAssetLoader", string.Empty);
                if (loader.Length > 0)
                {
                    m_AssetLoader = LoadPlugin<IAssetLoader>(loader);

                    if (m_AssetLoader == null)
                        m_log.Error("[SPLASSETS]: Asset loader could not be loaded");
                }
            }

            m_log.Info("[SPLASSETS]: SplAsset service enabled with database sharding support");
        }

        #region Console Commands

        void HandleShowAssets(string module, string[] args)
        {
            if (!m_isMainInstance)
                return;

            int count = m_DataConnector.Count();
            MainConsole.Instance.Output($"Total assets: {count}");

            // Show shard distribution
            var stats = m_DataConnector.GetShardStatistics();
            MainConsole.Instance.Output($"Shards: {m_DataConnector.GetShardCount()}");
            
            foreach (var kvp in stats)
            {
                string status = kvp.Value >= 0 ? $"{kvp.Value} assets" : "ERROR";
                MainConsole.Instance.Output($"  Shard {kvp.Key:D2}: {status}");
            }
        }

        void HandleShowDigest(string module, string[] args)
        {
            if (args.Length < 3)
            {
                MainConsole.Instance.Output("Syntax: show digest <ID>");
                return;
            }

            string hash;
            AssetMetadata metadata = m_DataConnector.Get(args[2], out hash);

            if (metadata == null)
            {
                MainConsole.Instance.Output("Asset not found");
                return;
            }

            MainConsole.Instance.Output($"Asset {args[2]}:");
            MainConsole.Instance.Output($"  Name: {metadata.Name}");
            MainConsole.Instance.Output($"  Description: {metadata.Description}");
            MainConsole.Instance.Output($"  Type: {metadata.Type}");
            MainConsole.Instance.Output($"  Hash: {hash}");
            MainConsole.Instance.Output($"  Flags: {metadata.Flags}");
            MainConsole.Instance.Output($"  Created: {metadata.CreationDate}");
        }

        void HandleDeleteAsset(string module, string[] args)
        {
            if (args.Length < 3)
            {
                MainConsole.Instance.Output("Syntax: delete asset <ID>");
                return;
            }

            if (m_DataConnector.Delete(args[2]))
                MainConsole.Instance.Output("Asset deleted successfully");
            else
                MainConsole.Instance.Output("Asset deletion failed");
        }

        void HandleImportAssets(string module, string[] args)
        {
            if (args.Length < 3)
            {
                MainConsole.Instance.Output("Syntax: import <connection string> <table> [<start> <count>]");
                return;
            }

            string conn = args[1];
            string table = args[2];
            int start = 0;
            int count = -1;
            bool force = (args[0] == "force");

            if (args.Length > 3)
                int.TryParse(args[3], out start);

            if (args.Length > 4)
                int.TryParse(args[4], out count);

            m_DataConnector.Import(conn, table, start, count, force, HandleStoreAsset);
        }

        void HandleShowShards(string module, string[] args)
        {
            if (!m_isMainInstance)
                return;

            var stats = m_DataConnector.GetShardStatistics();
            MainConsole.Instance.Output($"SplAssets Shard Statistics ({m_DataConnector.GetShardCount()} shards):");
            
            long totalAssets = 0;
            foreach (var kvp in stats)
            {
                if (kvp.Value >= 0)
                    totalAssets += kvp.Value;
                
                string status = kvp.Value >= 0 ? $"{kvp.Value:N0} assets" : "ERROR";
                MainConsole.Instance.Output($"  Shard {kvp.Key:D2}: {status}");
            }
            
            MainConsole.Instance.Output($"Total: {totalAssets:N0} assets");
            
            if (stats.Count > 1)
            {
                long avg = totalAssets / stats.Count;
                MainConsole.Instance.Output($"Average per shard: {avg:N0} assets");
            }
        }

        void HandleShardInfo(string module, string[] args)
        {
            if (args.Length < 3)
            {
                MainConsole.Instance.Output("Syntax: shard info <asset-id>");
                return;
            }

            string info = m_DataConnector.GetShardInfo(args[2]);
            MainConsole.Instance.Output(info);
        }

        void HandleVerifyShards(string module, string[] args)
        {
            if (!m_isMainInstance)
                return;

            MainConsole.Instance.Output("Verifying shard integrity...");
            bool result = m_DataConnector.VerifyShardIntegrity();
            
            if (result)
                MainConsole.Instance.Output("All shards passed integrity check");
            else
                MainConsole.Instance.Output("Some shards failed integrity check - see log for details");
        }

        #endregion

        #region IAssetService Members

        public virtual AssetBase Get(string id)
        {
            string hash;
            return Get(id, out hash);
        }

        public AssetBase Get(string id, out string hash)
        {
            hash = String.Empty;

            AssetMetadata metadata = m_DataConnector.Get(id, out hash);

            if (metadata == null)
            {
                if (m_FallbackService != null)
                {
                    AssetBase fallbackAsset = m_FallbackService.Get(id);
                    if (fallbackAsset != null)
                    {
                        // Store in SplAssets for future
                        Store(fallbackAsset);
                        hash = HashAsset(fallbackAsset.Data);
                        return fallbackAsset;
                    }
                }
                return null;
            }

            // SplAssets stores data in database, not filesystem!
            // We need to get the actual asset data from the database
            // For now, we'll use the fallback service until the database connector is extended
            if (m_FallbackService != null)
            {
                AssetBase fallbackAsset = m_FallbackService.Get(id);
                if (fallbackAsset != null)
                    return fallbackAsset;
            }

            // TODO: Implement proper SplAsset data retrieval from database
            // The ISplAssetDataPlugin interface needs to be extended to return full AssetBase
            m_log.ErrorFormat("[SPLASSETS]: Asset data retrieval not yet implemented for pure SplAsset mode. Asset {0} metadata found but data unavailable.", id);
            return null;
        }

        public virtual AssetMetadata GetMetadata(string id)
        {
            string hash;
            AssetMetadata metadata = m_DataConnector.Get(id, out hash);

            if (metadata == null && m_FallbackService != null)
                return m_FallbackService.GetMetadata(id);

            return metadata;
        }

        public virtual byte[] GetData(string id)
        {
            string hash;
            AssetBase asset = Get(id, out hash);
            return asset?.Data;
        }

        public bool Get(string id, object sender, AssetRetrieved handler)
        {
            AssetBase asset = Get(id);
            handler(id, sender, asset);
            return asset != null;
        }

        public bool[] AssetsExist(string[] ids)
        {
            UUID[] uuids = Array.ConvertAll(ids, s => UUID.Parse(s));
            return m_DataConnector.AssetsExist(uuids);
        }

        public virtual string Store(AssetBase asset)
        {
            if (asset.Temporary || asset.Local)
            {
                if (m_FallbackService != null)
                    return m_FallbackService.Store(asset);
                return asset.ID;
            }

            // TODO: SplAssets should store the full asset data in database, not just metadata
            // Currently the ISplAssetDataPlugin interface only supports metadata storage
            // For now, use fallback service until the interface is extended
            
            if (m_FallbackService != null)
            {
                string result = m_FallbackService.Store(asset);
                
                // Also store metadata in SplAssets for sharding
                string hash = HashAsset(asset.Data);
                AssetMetadata metadata = new AssetMetadata();
                metadata.ID = asset.ID;
                metadata.FullID = asset.FullID;
                metadata.Name = asset.Name;
                metadata.Description = asset.Description;
                metadata.Type = asset.Type;
                metadata.ContentType = asset.Metadata.ContentType;
                metadata.CreationDate = asset.Metadata.CreationDate;
                metadata.Flags = asset.Flags;

                m_DataConnector.Store(metadata, hash);
                return result;
            }

            m_log.ErrorFormat("[SPLASSETS]: Asset storage not yet implemented for pure SplAsset mode. Asset {0} cannot be stored.", asset.ID);
            return null;
        }

        public bool UpdateContent(string id, byte[] data)
        {
            // TODO: SplAssets should update asset data in database, not filesystem
            m_log.ErrorFormat("[SPLASSETS]: UpdateContent not yet implemented for pure SplAsset mode. Asset {0} cannot be updated.", id);
            return false;
        }

        public virtual bool Delete(string id)
        {
            return m_DataConnector.Delete(id);
        }

        #endregion

        #region Helper Methods

        private string HashAsset(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return Convert.ToBase64String(sha.ComputeHash(data));
            }
        }

        private string HandleStoreAsset(AssetBase asset, bool force)
        {
            if (!force)
            {
                AssetMetadata existing = GetMetadata(asset.ID);
                if (existing != null)
                    return asset.ID;
            }

            return Store(asset);
        }

        public AssetBase Get(string id, string ForeignAssetService, bool dummy)
        {
            return null;
        }

        public AssetBase GetCached(string id)
        {
            return Get(id);
        }

        public void Get(string id, string ForeignAssetService, bool StoreOnLocalGrid, SimpleAssetRetrieved callBack)
        {
            return;
        }

        #endregion
    }
}