using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TradosAIMonitor.Resources;
using TradosAIMonitor.Services;

namespace TradosAIMonitor.Data
{
    public class DatabaseManager
    {
        private readonly string _connectionString;
        private readonly string _dbPath;

        public const string DefaultProxyBypassList = "*.adobe.com;*.adobe.io;*.adobelogin.com;*.services.adobe.com;<local>";

        public DatabaseManager() : this(DefaultPath())
        {
        }

        // The tests give a path of their own, so that they never open the user's database
        public DatabaseManager(string dbPath)
        {
            _dbPath = dbPath;
            _connectionString = $"Data Source={_dbPath}";

            InitializeDatabase();
        }

        private static string DefaultPath()
        {
            string appDataPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TradosAIMonitor"
            );
            Directory.CreateDirectory(appDataPath);

            return Path.Combine(appDataPath, "tradosai.db");
        }

        private void InitializeDatabase()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS ApiCalls (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Timestamp TEXT NOT NULL,
                    Model TEXT NOT NULL,
                    PromptTokens INTEGER NOT NULL,
                    CachedTokens INTEGER NOT NULL DEFAULT 0,
                    CompletionTokens INTEGER NOT NULL,
                    TotalTokens INTEGER NOT NULL,
                    Cost REAL NOT NULL,
                    RequestSummary TEXT,
                    FullRequest TEXT,
                    FullResponse TEXT,
                    Reference1 TEXT,
                    Reference2 TEXT,
                    PriceMissing INTEGER NOT NULL DEFAULT 0,
                    Provider TEXT NOT NULL DEFAULT 'openai',
                    CacheWriteTokens INTEGER NOT NULL DEFAULT 0,
                    ServiceTier TEXT,
                    IsExplanation INTEGER NOT NULL DEFAULT 0,
                    IsRefused INTEGER NOT NULL DEFAULT 0,
                    StatusCode INTEGER
                );

                CREATE INDEX IF NOT EXISTS idx_timestamp ON ApiCalls(Timestamp);
                CREATE INDEX IF NOT EXISTS idx_model ON ApiCalls(Model);

                CREATE TABLE IF NOT EXISTS PriceList (
                    Provider TEXT NOT NULL,
                    ApiModelId TEXT NOT NULL,
                    InputPrice REAL NOT NULL,
                    CachedInputPrice REAL,
                    OutputPrice REAL NOT NULL,
                    Date TEXT NOT NULL,
                    Source TEXT,
                    CacheWritePrice REAL,
                    PRIMARY KEY (Provider, ApiModelId)
                );

                CREATE TABLE IF NOT EXISTS ExtraRates (
                    Provider TEXT NOT NULL,
                    ApiModelId TEXT NOT NULL,
                    Tier TEXT NOT NULL,
                    AbovePromptTokens INTEGER NOT NULL,
                    InputPrice REAL NOT NULL,
                    CachedInputPrice REAL,
                    CacheWritePrice REAL,
                    OutputPrice REAL NOT NULL,
                    PRIMARY KEY (Provider, ApiModelId, Tier, AbovePromptTokens)
                );

                CREATE TABLE IF NOT EXISTS OwnPrices (
                    Provider TEXT NOT NULL,
                    ApiModelId TEXT NOT NULL,
                    InputPrice REAL NOT NULL,
                    CachedInputPrice REAL,
                    OutputPrice REAL NOT NULL,
                    Date TEXT NOT NULL,
                    PRIMARY KEY (Provider, ApiModelId)
                );

                CREATE TABLE IF NOT EXISTS AppSettings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    ExplainProvider TEXT,
                    ExplanationPrompt TEXT,
                    DefaultPricingVersion TEXT,
                    ProxyBypassList TEXT,
                    CheckForUpdates INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS ExplainAccounts (
                    Provider TEXT PRIMARY KEY,
                    ProtectedKey TEXT NOT NULL,
                    Model TEXT NOT NULL
                );
            ";
            command.ExecuteNonQuery();

            // Run migrations for existing databases
            MigrateDatabase(connection);
            RepairMisreadCalls(connection);
            RemoveLeftovers(connection);

            // Insert default settings if table is empty
            var settingsCheckCommand = connection.CreateCommand();
            settingsCheckCommand.CommandText = "SELECT COUNT(*) FROM AppSettings";
            var settingsCount = (long)settingsCheckCommand.ExecuteScalar()!;

            if (settingsCount == 0)
            {
                InsertDefaultSettings(connection);
            }

            UpdateInstalledPrices(connection);
        }

        private void MigrateDatabase(SqliteConnection connection)
        {
            // Check if PriceMissing column exists in ApiCalls
            var checkCallsCommand = connection.CreateCommand();
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'PriceMissing'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                // Earlier versions stored a call with no price as costing 0.
                // One transaction, or a failure in between would leave those calls unmarked for good.
                using var transaction = connection.BeginTransaction();
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = @"
                    ALTER TABLE ApiCalls ADD COLUMN PriceMissing INTEGER NOT NULL DEFAULT 0;
                    UPDATE ApiCalls SET PriceMissing = 1 WHERE Cost = 0 AND PromptTokens + CompletionTokens > 0;";
                alterCommand.ExecuteNonQuery();
                transaction.Commit();
                LogManager.Info("Database migrated: Added PriceMissing column to ApiCalls");
            }

            // Check if Provider column exists in ApiCalls
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'Provider'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                // Earlier versions recorded only OpenAI's calls
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE ApiCalls ADD COLUMN Provider TEXT NOT NULL DEFAULT 'openai'";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added Provider column to ApiCalls");
            }

            // Check if CacheWriteTokens column exists in ApiCalls
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'CacheWriteTokens'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                using var transaction = connection.BeginTransaction();
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = @"
                    ALTER TABLE ApiCalls ADD COLUMN CacheWriteTokens INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE ApiCalls ADD COLUMN ServiceTier TEXT;";
                alterCommand.ExecuteNonQuery();
                transaction.Commit();
                LogManager.Info("Database migrated: Added CacheWriteTokens and ServiceTier columns to ApiCalls");
            }

            // Check if IsExplanation column exists in ApiCalls
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'IsExplanation'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                // Explain's calls that an earlier version recorded can't be told from Trados Studio's
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE ApiCalls ADD COLUMN IsExplanation INTEGER NOT NULL DEFAULT 0";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added IsExplanation column to ApiCalls");
            }

            // Check if IsRefused column exists in ApiCalls
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'IsRefused'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                // One transaction, or a failure in between would leave the refused calls unmarked for good
                using var transaction = connection.BeginTransaction();
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = @"
                    ALTER TABLE ApiCalls ADD COLUMN IsRefused INTEGER NOT NULL DEFAULT 0;
                    ALTER TABLE ApiCalls ADD COLUMN StatusCode INTEGER;";
                alterCommand.ExecuteNonQuery();
                int refused = MarkRefusedCalls(connection);
                transaction.Commit();
                LogManager.Info($"Database migrated: Added IsRefused and StatusCode columns to ApiCalls, and marked {refused} calls as refused");
            }

            // Check which columns exist in AppSettings
            var checkSettingsCommand = connection.CreateCommand();
            checkSettingsCommand.CommandText = "PRAGMA table_info(AppSettings)";

            bool hasDefaultPricingVersion = false;
            bool hasProxyBypassList = false;
            bool hasCheckForUpdates = false;

            using (var reader = checkSettingsCommand.ExecuteReader())
            {
                while (reader.Read())
                {
                    var columnName = reader.GetString(1);
                    if (columnName == "DefaultPricingVersion") hasDefaultPricingVersion = true;
                    if (columnName == "ProxyBypassList") hasProxyBypassList = true;
                    if (columnName == "CheckForUpdates") hasCheckForUpdates = true;
                }
            }

            if (!hasDefaultPricingVersion)
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE AppSettings ADD COLUMN DefaultPricingVersion TEXT";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added DefaultPricingVersion column to AppSettings");
            }

            if (!hasProxyBypassList)
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE AppSettings ADD COLUMN ProxyBypassList TEXT";
                alterCommand.ExecuteNonQuery();

                // Set default value for existing databases
                var updateCommand = connection.CreateCommand();
                updateCommand.CommandText = "UPDATE AppSettings SET ProxyBypassList = @bypass WHERE Id = 1";
                updateCommand.Parameters.AddWithValue("@bypass", DefaultProxyBypassList);
                updateCommand.ExecuteNonQuery();

                LogManager.Info("Database migrated: Added ProxyBypassList column to AppSettings");
            }

            if (!hasCheckForUpdates)
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE AppSettings ADD COLUMN CheckForUpdates INTEGER NOT NULL DEFAULT 1";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added CheckForUpdates column to AppSettings");
            }

            // Check if CacheWritePrice column exists in PriceList
            checkCallsCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('PriceList') WHERE name = 'CacheWritePrice'";

            if ((long)checkCallsCommand.ExecuteScalar()! == 0)
            {
                using var transaction = connection.BeginTransaction();
                var alterCommand = connection.CreateCommand();
                // Without a version, the installed prices are added to the list again, now with their extra rates
                alterCommand.CommandText = @"
                    ALTER TABLE PriceList ADD COLUMN CacheWritePrice REAL;
                    UPDATE AppSettings SET DefaultPricingVersion = NULL;";
                alterCommand.ExecuteNonQuery();
                transaction.Commit();
                LogManager.Info("Database migrated: Added CacheWritePrice column to PriceList");
            }

            MoveOldPrices(connection);
            ProtectKeys(connection);
            MoveOpenAIAccount(connection);
        }

        /// <summary>
        /// Earlier versions stored a refused call as one that used nothing. This finds them by the error in the response, and returns how many there were.
        /// </summary>
        private static int MarkRefusedCalls(SqliteConnection connection)
        {
            var refused = new List<(long Id, int? StatusCode)>();
            var readCommand = connection.CreateCommand();
            readCommand.CommandText = "SELECT Id, FullResponse FROM ApiCalls WHERE PromptTokens + CompletionTokens + TotalTokens = 0 AND FullResponse IS NOT NULL";
            using (var reader = readCommand.ExecuteReader())
            {
                while (reader.Read())
                {
                    var response = reader.GetString(1);
                    // Only Google's errors name the status, so the others stay without it
                    if (Refusal.IsError(response))
                        refused.Add((reader.GetInt64(0), Refusal.StatusIn(response)));
                }
            }

            foreach (var (id, statusCode) in refused)
            {
                var updateCommand = connection.CreateCommand();
                updateCommand.CommandText = "UPDATE ApiCalls SET IsRefused = 1, StatusCode = @status WHERE Id = @id";
                updateCommand.Parameters.AddWithValue("@id", id);
                updateCommand.Parameters.AddWithValue("@status", (object?)statusCode ?? DBNull.Value);
                updateCommand.ExecuteNonQuery();
            }

            return refused.Count;
        }

        /// <summary>
        /// Earlier versions stored the keys as plain text. This encrypts them.
        /// </summary>
        private static void ProtectKeys(SqliteConnection connection)
        {
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ExplainAccounts') WHERE name = 'ApiKey'";
            if ((long)checkCommand.ExecuteScalar()! == 0)
                return;

            // The column's name says whether the keys are encrypted, so both change together or not at all
            using var transaction = connection.BeginTransaction();
            var keys = new Dictionary<string, string>();
            var readCommand = connection.CreateCommand();
            readCommand.CommandText = "SELECT Provider, ApiKey FROM ExplainAccounts";
            using (var reader = readCommand.ExecuteReader())
            {
                while (reader.Read())
                    keys[reader.GetString(0)] = reader.GetString(1);
            }

            foreach (var (providerId, key) in keys)
            {
                var updateCommand = connection.CreateCommand();
                updateCommand.CommandText = "UPDATE ExplainAccounts SET ApiKey = @key WHERE Provider = @provider";
                updateCommand.Parameters.AddWithValue("@key", KeyProtection.Protect(key));
                updateCommand.Parameters.AddWithValue("@provider", providerId);
                updateCommand.ExecuteNonQuery();
            }

            var renameCommand = connection.CreateCommand();
            renameCommand.CommandText = "ALTER TABLE ExplainAccounts RENAME COLUMN ApiKey TO ProtectedKey";
            renameCommand.ExecuteNonQuery();
            transaction.Commit();
            LogManager.Info("Database migrated: Encrypted the API keys");
        }

        /// <summary>
        /// Removes what earlier versions left in the file, once: keys in plain text and the texts of calls that the user had cleared.
        /// </summary>
        private static void RemoveLeftovers(SqliteConnection connection)
        {
            var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA user_version";
            if ((long)versionCommand.ExecuteScalar()! >= 2 || !TryRebuildFile(connection))
                return;

            versionCommand.CommandText = "PRAGMA user_version = 2";
            versionCommand.ExecuteNonQuery();
            LogManager.Info("Database migrated: removed deleted text from the file");
        }

        /// <summary>
        /// Writes the file anew with only what is still stored. SQLite otherwise keeps deleted text until something else needs the space.
        /// </summary>
        private static bool TryRebuildFile(SqliteConnection connection)
        {
            try
            {
                var command = connection.CreateCommand();
                command.CommandText = "VACUUM";
                command.ExecuteNonQuery();
                return true;
            }
            catch (SqliteException ex)
            {
                // It needs room for a second copy, and no other program using the file. The application works without it
                LogManager.Error(ex, "The database file could not be rebuilt");
                return false;
            }
        }

        /// <summary>
        /// Earlier versions could explain only with OpenAI. This moves its key and model to ExplainAccounts and leaves OpenAI chosen.
        /// </summary>
        private static void MoveOpenAIAccount(SqliteConnection connection)
        {
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('AppSettings') WHERE name = 'OpenAIApiKey'";
            if ((long)checkCommand.ExecuteScalar()! == 0)
                return;

            // The key is moved and its column is removed together or not at all
            using var transaction = connection.BeginTransaction();
            var keyCommand = connection.CreateCommand();
            keyCommand.CommandText = "SELECT OpenAIApiKey FROM AppSettings WHERE Id = 1";
            var key = keyCommand.ExecuteScalar() as string ?? "";

            var moveCommand = connection.CreateCommand();
            moveCommand.CommandText = @"
                INSERT OR REPLACE INTO ExplainAccounts (Provider, ProtectedKey, Model)
                    SELECT @provider, @key, COALESCE(SelectedModel, '') FROM AppSettings WHERE Id = 1;
                ALTER TABLE AppSettings DROP COLUMN OpenAIApiKey;
                ALTER TABLE AppSettings DROP COLUMN SelectedModel;
                ALTER TABLE AppSettings ADD COLUMN ExplainProvider TEXT;
                UPDATE AppSettings SET ExplainProvider = @provider;";
            moveCommand.Parameters.AddWithValue("@provider", Provider.OpenAI.Id);
            moveCommand.Parameters.AddWithValue("@key", KeyProtection.Protect(key));
            moveCommand.ExecuteNonQuery();

            // A prompt that the user has changed stays as it is
            var readCommand = connection.CreateCommand();
            readCommand.CommandText = "SELECT ExplanationPrompt FROM AppSettings WHERE Id = 1";
            if (ExplainPrompt.IsEarlierDefault(readCommand.ExecuteScalar() as string))
            {
                var promptCommand = connection.CreateCommand();
                promptCommand.CommandText = "UPDATE AppSettings SET ExplanationPrompt = @prompt WHERE Id = 1";
                promptCommand.Parameters.AddWithValue("@prompt", ExplainPrompt.Default);
                promptCommand.ExecuteNonQuery();
            }

            transaction.Commit();
            LogManager.Info("Database migrated: Moved the OpenAI key and model to ExplainAccounts");
        }

        /// <summary>
        /// Earlier versions kept every price in one table, ModelPricing. This moves them to OwnPrices and PriceList and removes the table.
        /// All of them were OpenAI's.
        /// </summary>
        private static void MoveOldPrices(SqliteConnection connection)
        {
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT COUNT(*), COALESCE(SUM(name = 'IsUserModified'), 0) FROM pragma_table_info('ModelPricing')";
            bool hasIsUserModified;
            using (var reader = checkCommand.ExecuteReader())
            {
                reader.Read();
                if (reader.GetInt64(0) == 0)
                    return;
                // The first versions did not record which prices the user had entered
                hasIsUserModified = reader.GetInt64(1) > 0;
            }

            // The prices are moved and the table is removed together or not at all
            using var transaction = connection.BeginTransaction();
            var readCommand = connection.CreateCommand();
            // A row at zero was waiting for its price, and one with the placeholder ID was never finished
            readCommand.CommandText = $@"
                SELECT ApiModelId, InputPrice, CachedInputPrice, OutputPrice, LastChecked, {(hasIsUserModified ? "COALESCE(IsUserModified, 0)" : "0")}
                FROM ModelPricing
                WHERE InputPrice + OutputPrice > 0 AND ApiModelId <> 'new-model-id'";

            var prices = new List<ModelPrice>();
            using (var reader = readCommand.ExecuteReader())
            {
                while (reader.Read())
                {
                    prices.Add(new ModelPrice(
                        Provider.OpenAI.Id,
                        reader.GetString(0),
                        reader.GetDouble(1),
                        reader.IsDBNull(2) ? null : reader.GetDouble(2),
                        reader.GetDouble(3),
                        null,
                        DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                        reader.GetInt64(5) == 1));
                }
            }

            // A row where the user changed only the name has the installed price
            var own = prices.Where(price => price.IsOwn && DefaultPricing.Find(price.ProviderId, price.ApiModelId)?.CostsTheSameAs(price) != true).ToList();
            foreach (var price in own)
                SaveOwnPrice(connection, price);
            // The installed prices are added next. The dates of the earlier ones say when they were installed, not when they were checked
            SaveListedPrices(connection, prices.Where(price => !price.IsOwn && DefaultPricing.Find(price.ProviderId, price.ApiModelId) == null));

            var dropCommand = connection.CreateCommand();
            // Without a version, the installed prices are added to the list next
            dropCommand.CommandText = "DROP TABLE ModelPricing; UPDATE AppSettings SET DefaultPricingVersion = NULL";
            dropCommand.ExecuteNonQuery();
            transaction.Commit();
            LogManager.Info($"Database migrated: moved {own.Count} prices that the user entered to OwnPrices");
        }

        /// <summary>
        /// Version 1.3.2 and earlier stored UTF-8 text as if it were ISO-8859-1. This corrects those calls, once.
        /// </summary>
        private static void RepairMisreadCalls(SqliteConnection connection)
        {
            // The database's own version number, 0 until something sets it, says whether this has been done
            var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA user_version";
            if ((long)versionCommand.ExecuteScalar()! >= 1)
                return;

            // The repair and the new version number are saved together or not at all
            using var transaction = connection.BeginTransaction();

            var ids = new List<long>();
            var idCommand = connection.CreateCommand();
            idCommand.CommandText = "SELECT Id FROM ApiCalls";
            using (var reader = idCommand.ExecuteReader())
            {
                while (reader.Read())
                    ids.Add(reader.GetInt64(0));
            }

            int repaired = 0;
            foreach (var id in ids)
            {
                if (RepairMisreadCall(connection, id))
                    repaired++;
            }

            var setVersionCommand = connection.CreateCommand();
            setVersionCommand.CommandText = "PRAGMA user_version = 1";
            setVersionCommand.ExecuteNonQuery();
            transaction.Commit();

            if (repaired > 0)
                LogManager.Info($"Database migrated: corrected the characters in {repaired} recorded calls");
        }

        private static bool RepairMisreadCall(SqliteConnection connection, long id)
        {
            var before = new string[3];
            var readCommand = connection.CreateCommand();
            readCommand.CommandText = "SELECT RequestSummary, FullRequest, FullResponse FROM ApiCalls WHERE Id = @id";
            readCommand.Parameters.AddWithValue("@id", id);
            using (var reader = readCommand.ExecuteReader())
            {
                reader.Read();
                for (int i = 0; i < before.Length; i++)
                    before[i] = reader.IsDBNull(i) ? "" : reader.GetString(i);
            }

            var after = before.Select(MessageText.RepairMisreadUtf8).ToArray();
            if (after.SequenceEqual(before))
                return false;

            var updateCommand = connection.CreateCommand();
            updateCommand.CommandText = @"
                UPDATE ApiCalls
                SET RequestSummary = @summary, FullRequest = @request, FullResponse = @response
                WHERE Id = @id";
            updateCommand.Parameters.AddWithValue("@id", id);
            updateCommand.Parameters.AddWithValue("@summary", after[0]);
            updateCommand.Parameters.AddWithValue("@request", after[1]);
            updateCommand.Parameters.AddWithValue("@response", after[2]);
            updateCommand.ExecuteNonQuery();
            return true;
        }

        /// <summary>
        /// Puts the installed prices in the price list, once for each version of them.
        /// </summary>
        private static void UpdateInstalledPrices(SqliteConnection connection)
        {
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT (SELECT COUNT(*) FROM PriceList), (SELECT DefaultPricingVersion FROM AppSettings WHERE Id = 1)";
            using (var reader = checkCommand.ExecuteReader())
            {
                reader.Read();
                if (reader.GetInt64(0) > 0 && !reader.IsDBNull(1) && string.CompareOrdinal(reader.GetString(1), DefaultPricing.Version) >= 0)
                    return;
            }

            using var transaction = connection.BeginTransaction();
            SaveListedPrices(connection, DefaultPricing.Prices);

            var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "UPDATE AppSettings SET DefaultPricingVersion = @version WHERE Id = 1";
            versionCommand.Parameters.AddWithValue("@version", DefaultPricing.Version);
            versionCommand.ExecuteNonQuery();
            transaction.Commit();
            LogManager.Info($"Installed prices of {DefaultPricing.Version} added to the price list");
        }

        private void InsertDefaultSettings(SqliteConnection connection)
        {
            var insertCommand = connection.CreateCommand();
            insertCommand.CommandText = @"
                INSERT INTO AppSettings (Id, ExplainProvider, ExplanationPrompt, DefaultPricingVersion, ProxyBypassList)
                VALUES (1, @provider, @prompt, @version, @bypass);
            ";
            insertCommand.Parameters.AddWithValue("@provider", Provider.OpenAI.Id);
            insertCommand.Parameters.AddWithValue("@prompt", ExplainPrompt.Default);
            insertCommand.Parameters.AddWithValue("@version", DefaultPricing.Version);
            insertCommand.Parameters.AddWithValue("@bypass", DefaultProxyBypassList);
            insertCommand.ExecuteNonQuery();
        }

        /// <summary>
        /// Reads the price list and the user's own prices.
        /// </summary>
        public PriceBook GetPrices()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            return new PriceBook(
                ReadPrices(connection, "SELECT Provider, ApiModelId, InputPrice, CachedInputPrice, OutputPrice, Date, NULL, NULL FROM OwnPrices", true),
                ReadPrices(connection, "SELECT Provider, ApiModelId, InputPrice, CachedInputPrice, OutputPrice, Date, Source, CacheWritePrice FROM PriceList", false));
        }

        private static List<ModelPrice> ReadPrices(SqliteConnection connection, string sql, bool isOwn)
        {
            var extraRates = isOwn ? null : ReadExtraRates(connection);
            var prices = new List<ModelPrice>();
            var command = connection.CreateCommand();
            command.CommandText = sql;

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                prices.Add(new ModelPrice(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetDouble(2),
                    reader.IsDBNull(3) ? null : reader.GetDouble(3),
                    reader.GetDouble(4),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                    isOwn)
                {
                    CacheWritePrice = reader.IsDBNull(7) ? null : reader.GetDouble(7),
                    ExtraRates = TierRates.InOrder(extraRates?[(reader.GetString(0), reader.GetString(1))] ?? Enumerable.Empty<TierRates>())
                });
            }

            return prices;
        }

        private static ILookup<(string, string), TierRates> ReadExtraRates(SqliteConnection connection)
        {
            var extraRates = new List<((string, string) Model, TierRates Rates)>();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Provider, ApiModelId, Tier, AbovePromptTokens, InputPrice, CachedInputPrice, CacheWritePrice, OutputPrice FROM ExtraRates";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                extraRates.Add(((reader.GetString(0), reader.GetString(1)), new TierRates(
                    reader.GetString(2),
                    reader.GetInt32(3),
                    new TokenRates(
                        reader.GetDouble(4),
                        reader.IsDBNull(5) ? null : reader.GetDouble(5),
                        reader.IsDBNull(6) ? null : reader.GetDouble(6),
                        reader.GetDouble(7)))));
            }

            return extraRates.ToLookup(rates => rates.Model, rates => rates.Rates);
        }

        /// <summary>
        /// Saves a price the user entered. It is used in place of the price list until it is removed.
        /// </summary>
        public void SaveOwnPrice(ModelPrice price)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            SaveOwnPrice(connection, price);
        }

        private static void SaveOwnPrice(SqliteConnection connection, ModelPrice price)
        {
            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT OR REPLACE INTO OwnPrices (Provider, ApiModelId, InputPrice, CachedInputPrice, OutputPrice, Date)
                VALUES (@provider, @id, @input, @cached, @output, @date)";
            AddPriceParameters(command, price);
            command.ExecuteNonQuery();
        }

        public void DeleteOwnPrice(string providerId, string apiModelId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM OwnPrices WHERE Provider = @provider AND ApiModelId = @id";
            command.Parameters.AddWithValue("@provider", providerId);
            command.Parameters.AddWithValue("@id", apiModelId);

            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Updates the price list, all or none. A model that is not among the prices keeps the one it has.
        /// </summary>
        public void UpdatePriceList(IEnumerable<ModelPrice> prices)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            SaveListedPrices(connection, prices);
            transaction.Commit();
        }

        private static void SaveListedPrices(SqliteConnection connection, IEnumerable<ModelPrice> prices)
        {
            foreach (var price in prices)
            {
                var command = connection.CreateCommand();
                // An installed price does not replace one that was fetched after it was checked
                command.CommandText = @"
                    INSERT INTO PriceList (Provider, ApiModelId, InputPrice, CachedInputPrice, OutputPrice, Date, Source, CacheWritePrice)
                    VALUES (@provider, @id, @input, @cached, @output, @date, @source, @cacheWrite)
                    ON CONFLICT(Provider, ApiModelId) DO UPDATE SET
                        InputPrice = @input,
                        CachedInputPrice = @cached,
                        OutputPrice = @output,
                        Date = @date,
                        Source = @source,
                        CacheWritePrice = @cacheWrite
                    WHERE Date <= @date";
                AddPriceParameters(command, price);
                command.Parameters.AddWithValue("@source", (object?)price.Source ?? DBNull.Value);
                command.Parameters.AddWithValue("@cacheWrite", (object?)price.CacheWritePrice ?? DBNull.Value);

                if (command.ExecuteNonQuery() > 0)
                    SaveExtraRates(connection, price);
            }
        }

        private static void SaveExtraRates(SqliteConnection connection, ModelPrice price)
        {
            var deleteCommand = connection.CreateCommand();
            deleteCommand.CommandText = "DELETE FROM ExtraRates WHERE Provider = @provider AND ApiModelId = @id";
            deleteCommand.Parameters.AddWithValue("@provider", price.ProviderId);
            deleteCommand.Parameters.AddWithValue("@id", price.ApiModelId);
            deleteCommand.ExecuteNonQuery();

            foreach (var extra in price.ExtraRates)
            {
                var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO ExtraRates (Provider, ApiModelId, Tier, AbovePromptTokens, InputPrice, CachedInputPrice, CacheWritePrice, OutputPrice)
                    VALUES (@provider, @id, @tier, @above, @input, @cached, @cacheWrite, @output)";
                command.Parameters.AddWithValue("@provider", price.ProviderId);
                command.Parameters.AddWithValue("@id", price.ApiModelId);
                command.Parameters.AddWithValue("@tier", extra.Tier);
                command.Parameters.AddWithValue("@above", extra.AbovePromptTokens);
                command.Parameters.AddWithValue("@input", extra.Rates.InputPrice);
                command.Parameters.AddWithValue("@cached", (object?)extra.Rates.CachedInputPrice ?? DBNull.Value);
                command.Parameters.AddWithValue("@cacheWrite", (object?)extra.Rates.CacheWritePrice ?? DBNull.Value);
                command.Parameters.AddWithValue("@output", extra.Rates.OutputPrice);
                command.ExecuteNonQuery();
            }
        }

        private static void AddPriceParameters(SqliteCommand command, ModelPrice price)
        {
            command.Parameters.AddWithValue("@provider", price.ProviderId);
            command.Parameters.AddWithValue("@id", price.ApiModelId);
            command.Parameters.AddWithValue("@input", price.InputPrice);
            command.Parameters.AddWithValue("@cached", price.CachedInputPrice.HasValue ? price.CachedInputPrice.Value : DBNull.Value);
            command.Parameters.AddWithValue("@output", price.OutputPrice);
            command.Parameters.AddWithValue("@date", price.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The models the user has called, with the number of calls to each. Refused calls are left out, because they need no price.
        /// </summary>
        public List<CalledModel> GetCalledModels()
        {
            var models = new List<CalledModel>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT Provider, Model, COUNT(*) FROM ApiCalls WHERE IsRefused = 0 GROUP BY Provider, Model";

            using var reader = command.ExecuteReader();
            while (reader.Read())
                models.Add(new CalledModel(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));

            return models;
        }

        public void LogApiCall(ApiCallData data)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO ApiCalls (Timestamp, Provider, Model, PromptTokens, CachedTokens, CompletionTokens, 
                                     TotalTokens, Cost, PriceMissing, RequestSummary, FullRequest, FullResponse, Reference1, Reference2,
                                     CacheWriteTokens, ServiceTier, IsExplanation, IsRefused, StatusCode)
                VALUES (@timestamp, @provider, @model, @promptTokens, @cachedTokens, @completionTokens, 
                       @totalTokens, @cost, @priceMissing, @summary, @request, @response, @ref1, @ref2,
                       @cacheWriteTokens, @serviceTier, @isExplanation, @isRefused, @statusCode);
                SELECT last_insert_rowid();
            ";

            command.Parameters.AddWithValue("@timestamp", data.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"));
            command.Parameters.AddWithValue("@provider", data.ProviderId);
            command.Parameters.AddWithValue("@model", data.Model);
            command.Parameters.AddWithValue("@promptTokens", data.PromptTokens);
            command.Parameters.AddWithValue("@cachedTokens", data.CachedTokens);
            command.Parameters.AddWithValue("@completionTokens", data.CompletionTokens);
            command.Parameters.AddWithValue("@totalTokens", data.TotalTokens);
            command.Parameters.AddWithValue("@cost", data.Cost ?? 0.0);
            command.Parameters.AddWithValue("@priceMissing", data.Cost.HasValue ? 0 : 1);
            command.Parameters.AddWithValue("@summary", data.RequestSummary ?? "");
            command.Parameters.AddWithValue("@request", data.FullRequest ?? "");
            command.Parameters.AddWithValue("@response", data.FullResponse ?? "");
            command.Parameters.AddWithValue("@ref1", data.Reference1 ?? "");
            command.Parameters.AddWithValue("@ref2", data.Reference2 ?? "");
            command.Parameters.AddWithValue("@cacheWriteTokens", data.CacheWriteTokens);
            command.Parameters.AddWithValue("@serviceTier", (object?)data.ServiceTier ?? DBNull.Value);
            command.Parameters.AddWithValue("@isExplanation", data.IsExplanation ? 1 : 0);
            command.Parameters.AddWithValue("@isRefused", data.IsRefused ? 1 : 0);
            command.Parameters.AddWithValue("@statusCode", (object?)data.StatusCode ?? DBNull.Value);

            var newId = (long?)command.ExecuteScalar();
            if (newId.HasValue)
            {
                data.Id = newId.Value;
                LogManager.Info($"LogApiCall: New ID assigned: {data.Id}");
            }
        }

        /// <summary>
        /// The latest calls, oldest first.
        /// </summary>
        public List<ApiCallData> GetRecentCalls(int limit = 100)
        {
            var calls = new List<ApiCallData>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, Reference1, Reference2, PriceMissing, Provider, CacheWriteTokens, ServiceTier, IsExplanation, IsRefused, StatusCode
                FROM (SELECT * FROM ApiCalls ORDER BY Timestamp DESC, Id DESC LIMIT @limit)
                ORDER BY Timestamp ASC, Id ASC
            ";
            command.Parameters.AddWithValue("@limit", limit);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                calls.Add(new ApiCallData
                {
                    Id = reader.GetInt64(0),
                    Timestamp = DateTime.Parse(reader.GetString(1)),
                    Model = reader.GetString(2),
                    PromptTokens = reader.GetInt32(3),
                    CachedTokens = reader.GetInt32(4),
                    CompletionTokens = reader.GetInt32(5),
                    TotalTokens = reader.GetInt32(6),
                    Cost = reader.GetInt32(11) == 1 ? null : reader.GetDouble(7),
                    RequestSummary = reader.GetString(8),
                    Reference1 = reader.IsDBNull(9) ? "" : reader.GetString(9),
                    Reference2 = reader.IsDBNull(10) ? "" : reader.GetString(10),
                    ProviderId = reader.GetString(12),
                    CacheWriteTokens = reader.GetInt32(13),
                    ServiceTier = reader.IsDBNull(14) ? null : reader.GetString(14),
                    IsExplanation = reader.GetInt32(15) == 1,
                    IsRefused = reader.GetInt32(16) == 1,
                    StatusCode = reader.IsDBNull(17) ? null : reader.GetInt32(17)
                });
            }

            return calls;
        }

        public ApiCallData? GetCallById(long id)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, FullRequest, FullResponse, Reference1, Reference2, PriceMissing, Provider, CacheWriteTokens, ServiceTier, IsExplanation, IsRefused, StatusCode
                FROM ApiCalls
                WHERE Id = @id
            ";
            command.Parameters.AddWithValue("@id", id);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new ApiCallData
                {
                    Id = reader.GetInt64(0),
                    Timestamp = DateTime.Parse(reader.GetString(1)),
                    Model = reader.GetString(2),
                    PromptTokens = reader.GetInt32(3),
                    CachedTokens = reader.GetInt32(4),
                    CompletionTokens = reader.GetInt32(5),
                    TotalTokens = reader.GetInt32(6),
                    Cost = reader.GetInt32(13) == 1 ? null : reader.GetDouble(7),
                    RequestSummary = reader.IsDBNull(8) ? "" : reader.GetString(8),
                    FullRequest = reader.IsDBNull(9) ? "" : reader.GetString(9),
                    FullResponse = reader.IsDBNull(10) ? "" : reader.GetString(10),
                    Reference1 = reader.IsDBNull(11) ? "" : reader.GetString(11),
                    Reference2 = reader.IsDBNull(12) ? "" : reader.GetString(12),
                    ProviderId = reader.GetString(14),
                    CacheWriteTokens = reader.GetInt32(15),
                    ServiceTier = reader.IsDBNull(16) ? null : reader.GetString(16),
                    IsExplanation = reader.GetInt32(17) == 1,
                    IsRefused = reader.GetInt32(18) == 1,
                    StatusCode = reader.IsDBNull(19) ? null : reader.GetInt32(19)
                };
            }

            return null;
        }

        public List<ApiCallData> GetAllCalls()
        {
            var calls = new List<ApiCallData>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, FullRequest, FullResponse, Reference1, Reference2, PriceMissing, Provider, CacheWriteTokens, ServiceTier, IsExplanation, IsRefused, StatusCode
                FROM ApiCalls
                ORDER BY Timestamp ASC
            ";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var call = new ApiCallData
                {
                    Id = reader.GetInt64(0),
                    Timestamp = DateTime.Parse(reader.GetString(1)),
                    Model = reader.GetString(2),
                    PromptTokens = reader.GetInt32(3),
                    CachedTokens = reader.GetInt32(4),
                    CompletionTokens = reader.GetInt32(5),
                    TotalTokens = reader.GetInt32(6),
                    Cost = reader.GetInt32(13) == 1 ? null : reader.GetDouble(7),
                    RequestSummary = reader.IsDBNull(8) ? "" : reader.GetString(8),
                    FullRequest = reader.IsDBNull(9) ? "" : reader.GetString(9),
                    FullResponse = reader.IsDBNull(10) ? "" : reader.GetString(10),
                    Reference1 = reader.IsDBNull(11) ? "" : reader.GetString(11),
                    Reference2 = reader.IsDBNull(12) ? "" : reader.GetString(12),
                    ProviderId = reader.GetString(14),
                    CacheWriteTokens = reader.GetInt32(15),
                    ServiceTier = reader.IsDBNull(16) ? null : reader.GetString(16),
                    IsExplanation = reader.GetInt32(17) == 1,
                    IsRefused = reader.GetInt32(18) == 1,
                    StatusCode = reader.IsDBNull(19) ? null : reader.GetInt32(19)
                };

                calls.Add(call);
            }

            LogManager.Info($"GetAllCalls: Total calls retrieved: {calls.Count}");
            return calls;
        }

        /// <summary>
        /// The recorded calls whose model had no price, without their text.
        /// </summary>
        public List<ApiCallData> GetCallsWithoutPrice()
        {
            var calls = new List<ApiCallData>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Provider, CacheWriteTokens, ServiceTier FROM ApiCalls WHERE PriceMissing = 1";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                calls.Add(new ApiCallData
                {
                    Id = reader.GetInt64(0),
                    Model = reader.GetString(1),
                    PromptTokens = reader.GetInt32(2),
                    CachedTokens = reader.GetInt32(3),
                    CompletionTokens = reader.GetInt32(4),
                    TotalTokens = reader.GetInt32(5),
                    Cost = null,
                    ProviderId = reader.GetString(6),
                    CacheWriteTokens = reader.GetInt32(7),
                    ServiceTier = reader.IsDBNull(8) ? null : reader.GetString(8)
                });
            }

            return calls;
        }

        /// <summary>
        /// Gives a call with no price its cost. A call that already has a cost is not changed.
        /// </summary>
        public void SetMissingCost(long id, double cost)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "UPDATE ApiCalls SET Cost = @cost, PriceMissing = 0 WHERE Id = @id AND PriceMissing = 1";
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@cost", cost);
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// The total cost leaves out the calls with no price.
        /// </summary>
        public (int TotalCalls, int TotalTokens, double TotalCost, int CallsWithoutPrice, int RefusedCalls) GetStatistics()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT COUNT(*), SUM(TotalTokens), SUM(Cost), SUM(PriceMissing), SUM(IsRefused)
                FROM ApiCalls
            ";

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return (
                    reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                    reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                    reader.IsDBNull(2) ? 0.0 : reader.GetDouble(2),
                    reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                    reader.IsDBNull(4) ? 0 : reader.GetInt32(4)
                );
            }

            return (0, 0, 0.0, 0, 0);
        }

        /// <summary>
        /// The part of the statistics that is Explain's own calls. The cost is null when none of them has a price.
        /// </summary>
        public (int Calls, double? Cost) GetExplanationStatistics()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT COUNT(*), SUM(CASE WHEN PriceMissing = 0 THEN Cost END)
                FROM ApiCalls
                WHERE IsExplanation = 1
            ";

            using var reader = command.ExecuteReader();
            reader.Read();
            return (reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetDouble(1));
        }

        public void UpdateReference(long id, string reference1, string reference2)
        {
            LogManager.Info($"UpdateReference: Id={id}");

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                UPDATE ApiCalls
                SET Reference1 = @ref1, Reference2 = @ref2
                WHERE Id = @id
            ";

            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@ref1", reference1 ?? "");
            command.Parameters.AddWithValue("@ref2", reference2 ?? "");

            int rowsAffected = command.ExecuteNonQuery();
            LogManager.Info($"UpdateReference: Rows affected: {rowsAffected}");
        }

        public AppSettingsData GetAppSettings()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT ExplainProvider, ExplanationPrompt, ProxyBypassList, CheckForUpdates FROM AppSettings WHERE Id = 1";

            var settings = new AppSettingsData();
            using (var reader = command.ExecuteReader())
            {
                if (reader.Read())
                {
                    settings.ExplainProviderId = reader.IsDBNull(0) ? Provider.OpenAI.Id : reader.GetString(0);
                    settings.ExplanationPrompt = reader.IsDBNull(1) ? "" : reader.GetString(1);
                    settings.ProxyBypassList = reader.IsDBNull(2) ? DefaultProxyBypassList : reader.GetString(2);
                    settings.CheckForUpdates = reader.GetInt32(3) == 1;
                }
            }

            command.CommandText = "SELECT Provider, ProtectedKey, Model FROM ExplainAccounts";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                    settings.ExplainAccounts[reader.GetString(0)] = new ExplainAccount(KeyProtection.Unprotect(reader.GetString(1)), reader.GetString(2));
            }

            return settings;
        }

        public void SaveAppSettings(AppSettingsData settings)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var transaction = connection.BeginTransaction();
            var command = connection.CreateCommand();
            // The version of the installed prices is in the same row and stays as it is
            command.CommandText = @"
                INSERT INTO AppSettings (Id, ExplainProvider, ExplanationPrompt, ProxyBypassList, CheckForUpdates)
                VALUES (1, @provider, @prompt, @bypass, @updates)
                ON CONFLICT (Id) DO UPDATE SET
                    ExplainProvider = excluded.ExplainProvider,
                    ExplanationPrompt = excluded.ExplanationPrompt,
                    ProxyBypassList = excluded.ProxyBypassList,
                    CheckForUpdates = excluded.CheckForUpdates;";
            command.Parameters.AddWithValue("@provider", settings.ExplainProviderId);
            command.Parameters.AddWithValue("@prompt", settings.ExplanationPrompt ?? "");
            command.Parameters.AddWithValue("@bypass", settings.ProxyBypassList ?? DefaultProxyBypassList);
            command.Parameters.AddWithValue("@updates", settings.CheckForUpdates ? 1 : 0);
            command.ExecuteNonQuery();

            foreach (var (providerId, account) in settings.ExplainAccounts)
            {
                var accountCommand = connection.CreateCommand();
                accountCommand.CommandText = "INSERT OR REPLACE INTO ExplainAccounts (Provider, ProtectedKey, Model) VALUES (@provider, @key, @model)";
                accountCommand.Parameters.AddWithValue("@provider", providerId);
                accountCommand.Parameters.AddWithValue("@key", KeyProtection.Protect(account.ApiKey));
                accountCommand.Parameters.AddWithValue("@model", account.Model);
                accountCommand.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public void ClearAllData()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            // Overwrites the texts, so they are gone even if the file can't be rebuilt
            var command = connection.CreateCommand();
            command.CommandText = @"
                PRAGMA secure_delete = ON;
                DELETE FROM ApiCalls;";
            command.ExecuteNonQuery();

            TryRebuildFile(connection);
        }
    }

    public record CalledModel(string ProviderId, string ApiModelId, int Calls);

    public class ApiCallData
    {
        public long Id { get; set; }
        public DateTime Timestamp { get; set; }

        /// <summary>
        /// The Id of the Provider the call went to.
        /// </summary>
        public required string ProviderId { get; set; }

        public string Model { get; set; } = "";
        public int PromptTokens { get; set; }
        public int CachedTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }

        /// <summary>
        /// The prompt tokens that were written to the cache.
        /// </summary>
        public int CacheWriteTokens { get; set; }

        /// <summary>
        /// The tier the call was processed in. Null when the response did not say, or an earlier version recorded the call.
        /// </summary>
        public string? ServiceTier { get; set; }

        /// <summary>
        /// Whether Explain made the call. The others are Trados Studio's.
        /// </summary>
        public bool IsExplanation { get; set; }

        /// <summary>
        /// The model as the list and the details show it, which marks a call that Explain made.
        /// </summary>
        public string ModelText => IsExplanation ? string.Format(Strings.Main_ExplanationCall, Model) : Model;

        public TokenUsage Usage => new TokenUsage(PromptTokens, CachedTokens, CompletionTokens, TotalTokens, CacheWriteTokens, ServiceTier);

        /// <summary>
        /// Null when the model had no price, so the cost is not known.
        /// </summary>
        public double? Cost { get; set; } = 0.0;

        /// <summary>
        /// Whether the provider refused the call, or failed to answer it, which then used nothing and cost nothing.
        /// </summary>
        public bool IsRefused { get; set; }

        /// <summary>
        /// The HTTP status of the response. Null when it is not known, as for a call that an earlier version recorded,
        /// or when it says nothing about a call that failed.
        /// </summary>
        public int? StatusCode { get; set; }

        /// <summary>
        /// What stands in place of the cost of a refused call.
        /// </summary>
        public string RefusedText => StatusCode.HasValue ? string.Format(Strings.Main_RefusedStatus, StatusCode) : Strings.Main_Refused;

        /// <summary>
        /// The cost as the list shows it.
        /// </summary>
        public string CostText => IsRefused ? RefusedText : Cost.HasValue ? Cost.Value.ToString("$0.0000", CultureInfo.InvariantCulture) : Strings.Main_NoPrice;

        public string? RequestSummary { get; set; }
        public string? FullRequest { get; set; }
        public string? FullResponse { get; set; }
        public string Reference1 { get; set; } = "";
        public string Reference2 { get; set; } = "";
    }

    /// <summary>
    /// What Explain needs to call a provider. Each is empty until the user has entered it.
    /// </summary>
    public record ExplainAccount(string ApiKey, string Model);

    public class AppSettingsData
    {
        /// <summary>
        /// The provider whose AI explains.
        /// </summary>
        public string ExplainProviderId { get; set; } = Provider.OpenAI.Id;

        /// <summary>
        /// The key and the model for each provider, by its Id. A provider that was never chosen is not in it.
        /// </summary>
        public Dictionary<string, ExplainAccount> ExplainAccounts { get; } = new();

        /// <summary>
        /// The key and the model of the provider that is chosen.
        /// </summary>
        public ExplainAccount ExplainAccount
        {
            get => ExplainAccounts.TryGetValue(ExplainProviderId, out var account) ? account : new ExplainAccount("", "");
            set => ExplainAccounts[ExplainProviderId] = value;
        }

        public string ExplanationPrompt { get; set; } = "";
        public string ProxyBypassList { get; set; } = DatabaseManager.DefaultProxyBypassList;

        /// <summary>
        /// Whether the application looks for a newer version at each start.
        /// </summary>
        public bool CheckForUpdates { get; set; } = true;
    }
}