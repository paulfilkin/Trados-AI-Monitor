using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using TradosAIMonitor.Services;

namespace TradosAIMonitor.Data
{
    public class DatabaseManager
    {
        private readonly string _connectionString;
        private readonly string _dbPath;

        public const string CurrentDefaultPricingVersion = DefaultPricing.Version;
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
                    Provider TEXT NOT NULL DEFAULT 'openai'
                );

                CREATE INDEX IF NOT EXISTS idx_timestamp ON ApiCalls(Timestamp);
                CREATE INDEX IF NOT EXISTS idx_model ON ApiCalls(Model);

                CREATE TABLE IF NOT EXISTS ModelPricing (
                    Provider TEXT NOT NULL DEFAULT 'openai',
                    ApiModelId TEXT NOT NULL,
                    ModelName TEXT NOT NULL,
                    InputPrice REAL NOT NULL,
                    CachedInputPrice REAL,
                    OutputPrice REAL NOT NULL,
                    LastChecked TEXT NOT NULL,
                    IsUserModified INTEGER DEFAULT 0,
                    Source TEXT,
                    PRIMARY KEY (Provider, ApiModelId)
                );

                CREATE TABLE IF NOT EXISTS AppSettings (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    OpenAIApiKey TEXT,
                    SelectedModel TEXT,
                    ExplanationPrompt TEXT,
                    DefaultPricingVersion TEXT,
                    ProxyBypassList TEXT
                );
            ";
            command.ExecuteNonQuery();

            // Run migrations for existing databases
            MigrateDatabase(connection);
            RepairMisreadCalls(connection);

            // Insert default pricing if table is empty
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT COUNT(*) FROM ModelPricing";
            var count = (long)checkCommand.ExecuteScalar()!;

            if (count == 0)
            {
                InsertDefaultPricing(connection);
            }

            // Insert default settings if table is empty
            var settingsCheckCommand = connection.CreateCommand();
            settingsCheckCommand.CommandText = "SELECT COUNT(*) FROM AppSettings";
            var settingsCount = (long)settingsCheckCommand.ExecuteScalar()!;

            if (settingsCount == 0)
            {
                InsertDefaultSettings(connection);
            }
        }

        private void MigrateDatabase(SqliteConnection connection)
        {
            // Check if IsUserModified column exists in ModelPricing
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "PRAGMA table_info(ModelPricing)";

            bool hasIsUserModified = false;
            bool hasSource = false;

            using (var reader = checkCommand.ExecuteReader())
            {
                while (reader.Read())
                {
                    var columnName = reader.GetString(1);
                    if (columnName == "IsUserModified") hasIsUserModified = true;
                    if (columnName == "Source") hasSource = true;
                }
            }

            if (!hasIsUserModified)
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE ModelPricing ADD COLUMN IsUserModified INTEGER DEFAULT 0";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added IsUserModified column to ModelPricing");
            }

            if (!hasSource)
            {
                var alterCommand = connection.CreateCommand();
                alterCommand.CommandText = "ALTER TABLE ModelPricing ADD COLUMN Source TEXT";
                alterCommand.ExecuteNonQuery();
                LogManager.Info("Database migrated: Added Source column to ModelPricing");
            }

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

            AddProvider(connection);

            // Check which columns exist in AppSettings
            var checkSettingsCommand = connection.CreateCommand();
            checkSettingsCommand.CommandText = "PRAGMA table_info(AppSettings)";

            bool hasDefaultPricingVersion = false;
            bool hasProxyBypassList = false;

            using (var reader = checkSettingsCommand.ExecuteReader())
            {
                while (reader.Read())
                {
                    var columnName = reader.GetString(1);
                    if (columnName == "DefaultPricingVersion") hasDefaultPricingVersion = true;
                    if (columnName == "ProxyBypassList") hasProxyBypassList = true;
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
        }

        /// <summary>
        /// Earlier versions recorded only OpenAI's calls and prices, and did not store the provider.
        /// </summary>
        private static void AddProvider(SqliteConnection connection)
        {
            var checkCommand = connection.CreateCommand();
            checkCommand.CommandText = "SELECT COUNT(*) FROM pragma_table_info('ApiCalls') WHERE name = 'Provider'";
            if ((long)checkCommand.ExecuteScalar()! > 0)
                return;

            // SQLite cannot change a primary key, so the price table is made again.
            // One transaction, so that a failure leaves both tables as they were.
            using var transaction = connection.BeginTransaction();
            var command = connection.CreateCommand();
            command.CommandText = @"
                ALTER TABLE ApiCalls ADD COLUMN Provider TEXT NOT NULL DEFAULT 'openai';

                CREATE TABLE ModelPricingWithProvider (
                    Provider TEXT NOT NULL DEFAULT 'openai',
                    ApiModelId TEXT NOT NULL,
                    ModelName TEXT NOT NULL,
                    InputPrice REAL NOT NULL,
                    CachedInputPrice REAL,
                    OutputPrice REAL NOT NULL,
                    LastChecked TEXT NOT NULL,
                    IsUserModified INTEGER DEFAULT 0,
                    Source TEXT,
                    PRIMARY KEY (Provider, ApiModelId)
                );

                INSERT INTO ModelPricingWithProvider
                    (Provider, ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source)
                SELECT 'openai', ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source
                FROM ModelPricing;

                DROP TABLE ModelPricing;
                ALTER TABLE ModelPricingWithProvider RENAME TO ModelPricing;";
            command.ExecuteNonQuery();
            transaction.Commit();
            LogManager.Info("Database migrated: Added the provider to ApiCalls and ModelPricing");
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

        private void InsertDefaultPricing(SqliteConnection connection)
        {
            foreach (var model in DefaultPricing.Models)
            {
                InsertDefaultModel(connection, model);
            }

            // Set the version when inserting defaults
            var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "UPDATE AppSettings SET DefaultPricingVersion = @version WHERE Id = 1";
            versionCommand.Parameters.AddWithValue("@version", CurrentDefaultPricingVersion);
            versionCommand.ExecuteNonQuery();
        }

        private static void InsertDefaultModel(SqliteConnection connection, DefaultModelPricing model)
        {
            var insertCommand = connection.CreateCommand();
            insertCommand.CommandText = @"
                INSERT INTO ModelPricing (Provider, ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified)
                VALUES (@provider, @id, @name, @input, @cached, @output, @date, 0)";
            insertCommand.Parameters.AddWithValue("@provider", Provider.OpenAI.Id);
            insertCommand.Parameters.AddWithValue("@id", model.ApiModelId);
            insertCommand.Parameters.AddWithValue("@name", model.ModelName);
            insertCommand.Parameters.AddWithValue("@input", model.InputPrice);
            insertCommand.Parameters.AddWithValue("@cached", model.CachedInputPrice.HasValue ? model.CachedInputPrice.Value : DBNull.Value);
            insertCommand.Parameters.AddWithValue("@output", model.OutputPrice);
            insertCommand.Parameters.AddWithValue("@date", CurrentDefaultPricingVersion);
            insertCommand.ExecuteNonQuery();
        }

        private void InsertDefaultSettings(SqliteConnection connection)
        {
            var defaultPrompt = @"You are analysing an OpenAI API call to explain token usage and cost.

Model: {model}
Prompt Tokens (uncached): {promptTokens}
Cached Tokens: {cachedTokens}
Completion Tokens: {completionTokens}
Total Tokens: {totalTokens}

Pricing rates (per million tokens):
- Input: ${inputRate}
- Cached Input: ${cachedRate}
- Output: ${outputRate}

Request excerpt (first 500 chars): {requestExcerpt}
Response excerpt (first 500 chars): {responseExcerpt}

Explain clearly and concisely:
1. Why each token count is what it is (consider system prompts, user message, formatting, etc.)
2. The detailed cost calculation breakdown showing the maths
3. Any factors affecting the counts
4. Why cached tokens may be zero (e.g., first call in conversation, cache miss, different conversation context, or no cacheable content)


Keep the explanation practical and to the point and DO NOT offer further assistance as this is not a chat feature.";

            var insertCommand = connection.CreateCommand();
            insertCommand.CommandText = @"
                INSERT INTO AppSettings (Id, OpenAIApiKey, SelectedModel, ExplanationPrompt, DefaultPricingVersion, ProxyBypassList)
                VALUES (1, '', '', @prompt, @version, @bypass);
            ";
            insertCommand.Parameters.AddWithValue("@prompt", defaultPrompt);
            insertCommand.Parameters.AddWithValue("@version", CurrentDefaultPricingVersion);
            insertCommand.Parameters.AddWithValue("@bypass", DefaultProxyBypassList);
            insertCommand.ExecuteNonQuery();
        }

        public List<ModelPricingData> GetAllPricing()
        {
            var pricing = new List<ModelPricingData>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source, Provider FROM ModelPricing ORDER BY ApiModelId, Provider";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                pricing.Add(new ModelPricingData
                {
                    ApiModelId = reader.GetString(0),
                    ModelName = reader.GetString(1),
                    InputPrice = reader.GetDouble(2),
                    CachedInputPrice = reader.IsDBNull(3) ? (double?)null : reader.GetDouble(3),
                    OutputPrice = reader.GetDouble(4),
                    LastChecked = DateTime.Parse(reader.GetString(5)),
                    IsUserModified = !reader.IsDBNull(6) && reader.GetInt32(6) == 1,
                    Source = reader.IsDBNull(7) ? null : reader.GetString(7),
                    ProviderId = reader.GetString(8)
                });
            }

            return pricing;
        }

        /// <summary>
        /// Finds the price of a provider's model. A dated name, such as gpt-5.5-2026-04-23, falls back to the name without the date.
        /// </summary>
        public ModelPricingData? GetPricing(string providerId, string apiModelId)
        {
            var pricing = GetExactPricing(providerId, apiModelId);
            if (pricing is { HasPrice: true })
                return pricing;

            var undatedId = PriceList.WithoutDate(apiModelId);
            pricing = undatedId == apiModelId ? null : GetExactPricing(providerId, undatedId);
            return pricing is { HasPrice: true } ? pricing : null;
        }

        private ModelPricingData? GetExactPricing(string providerId, string apiModelId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source, Provider FROM ModelPricing WHERE Provider = @provider AND ApiModelId = @id";
            command.Parameters.AddWithValue("@provider", providerId);
            command.Parameters.AddWithValue("@id", apiModelId);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new ModelPricingData
                {
                    ApiModelId = reader.GetString(0),
                    ModelName = reader.GetString(1),
                    InputPrice = reader.GetDouble(2),
                    CachedInputPrice = reader.IsDBNull(3) ? (double?)null : reader.GetDouble(3),
                    OutputPrice = reader.GetDouble(4),
                    LastChecked = DateTime.Parse(reader.GetString(5)),
                    IsUserModified = !reader.IsDBNull(6) && reader.GetInt32(6) == 1,
                    Source = reader.IsDBNull(7) ? null : reader.GetString(7),
                    ProviderId = reader.GetString(8)
                };
            }

            return null;
        }

        public void ResetPricingToDefaults()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            // Clear all existing pricing
            var deleteCommand = connection.CreateCommand();
            deleteCommand.CommandText = "DELETE FROM ModelPricing";
            deleteCommand.ExecuteNonQuery();

            // Insert defaults
            InsertDefaultPricing(connection);

            LogManager.Info("Pricing reset to defaults");
        }

        public void ApplyDefaultPricingUpdates()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var previousVersion = GetDefaultPricingVersion() ?? DefaultPricing.FirstVersion;

            foreach (var model in DefaultPricing.Models)
            {
                // Check if model exists
                var checkCommand = connection.CreateCommand();
                checkCommand.CommandText = "SELECT IsUserModified FROM ModelPricing WHERE Provider = @provider AND ApiModelId = @id";
                checkCommand.Parameters.AddWithValue("@provider", Provider.OpenAI.Id);
                checkCommand.Parameters.AddWithValue("@id", model.ApiModelId);

                var result = checkCommand.ExecuteScalar();

                if (result == null)
                {
                    // Model doesn't exist - user may have deleted it, don't re-add
                    // unless it is new since the prices the user has
                    if (string.Compare(model.AddedIn, previousVersion, StringComparison.Ordinal) > 0)
                        InsertDefaultModel(connection, model);

                    continue;
                }

                var isUserModified = Convert.ToInt32(result) == 1;

                if (!isUserModified)
                {
                    // Update pricing for unmodified models, unless their price was fetched after these were checked
                    var updateCommand = connection.CreateCommand();
                    updateCommand.CommandText = @"
                        UPDATE ModelPricing 
                        SET InputPrice = @input, CachedInputPrice = @cached, OutputPrice = @output, LastChecked = @date, Source = NULL
                        WHERE Provider = @provider AND ApiModelId = @id AND LastChecked <= @date";
                    updateCommand.Parameters.AddWithValue("@provider", Provider.OpenAI.Id);
                    updateCommand.Parameters.AddWithValue("@id", model.ApiModelId);
                    updateCommand.Parameters.AddWithValue("@input", model.InputPrice);
                    updateCommand.Parameters.AddWithValue("@cached", model.CachedInputPrice.HasValue ? model.CachedInputPrice.Value : DBNull.Value);
                    updateCommand.Parameters.AddWithValue("@output", model.OutputPrice);
                    updateCommand.Parameters.AddWithValue("@date", CurrentDefaultPricingVersion);
                    updateCommand.ExecuteNonQuery();
                }
            }

            // Update version
            SetDefaultPricingVersion(CurrentDefaultPricingVersion);

            LogManager.Info("Default pricing updates applied");
        }

        public string? GetDefaultPricingVersion()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT DefaultPricingVersion FROM AppSettings WHERE Id = 1";

            var result = command.ExecuteScalar();
            return result == DBNull.Value ? null : result?.ToString();
        }

        public void SetDefaultPricingVersion(string version)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "UPDATE AppSettings SET DefaultPricingVersion = @version WHERE Id = 1";
            command.Parameters.AddWithValue("@version", version);
            command.ExecuteNonQuery();
        }

        public bool HasDefaultPricingUpdatesAvailable()
        {
            var currentVersion = GetDefaultPricingVersion();
            return string.IsNullOrEmpty(currentVersion) ||
                   string.Compare(currentVersion, CurrentDefaultPricingVersion, StringComparison.Ordinal) < 0;
        }

        public void UpsertPricing(ModelPricingData pricing)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO ModelPricing (Provider, ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified)
                VALUES (@provider, @id, @name, @input, @cached, @output, @date, 1)
                ON CONFLICT(Provider, ApiModelId) DO UPDATE SET
                    ModelName = @name,
                    InputPrice = @input,
                    CachedInputPrice = @cached,
                    OutputPrice = @output,
                    LastChecked = @date,
                    IsUserModified = 1,
                    Source = NULL";

            command.Parameters.AddWithValue("@provider", pricing.ProviderId);
            command.Parameters.AddWithValue("@id", pricing.ApiModelId);
            command.Parameters.AddWithValue("@name", pricing.ModelName);
            command.Parameters.AddWithValue("@input", pricing.InputPrice);
            command.Parameters.AddWithValue("@cached", pricing.CachedInputPrice.HasValue ? pricing.CachedInputPrice.Value : DBNull.Value);
            command.Parameters.AddWithValue("@output", pricing.OutputPrice);
            command.Parameters.AddWithValue("@date", pricing.LastChecked.ToString("yyyy-MM-dd"));

            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Saves prices from a public list, all or none. The name the user sees for a model is kept.
        /// </summary>
        public void ApplyListedPrices(IEnumerable<ListedPrice> prices, string source, DateTime date)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();

            foreach (var price in prices)
            {
                var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO ModelPricing (Provider, ApiModelId, ModelName, InputPrice, CachedInputPrice, OutputPrice, LastChecked, IsUserModified, Source)
                    VALUES (@provider, @id, @id, @input, @cached, @output, @date, 0, @source)
                    ON CONFLICT(Provider, ApiModelId) DO UPDATE SET
                        InputPrice = @input,
                        CachedInputPrice = @cached,
                        OutputPrice = @output,
                        LastChecked = @date,
                        IsUserModified = 0,
                        Source = @source";
                command.Parameters.AddWithValue("@provider", price.ProviderId);
                command.Parameters.AddWithValue("@id", price.ApiModelId);
                command.Parameters.AddWithValue("@input", price.InputPrice);
                command.Parameters.AddWithValue("@cached", price.CachedInputPrice.HasValue ? price.CachedInputPrice.Value : DBNull.Value);
                command.Parameters.AddWithValue("@output", price.OutputPrice);
                command.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@source", source);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public void DeletePricing(string providerId, string apiModelId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM ModelPricing WHERE Provider = @provider AND ApiModelId = @id";
            command.Parameters.AddWithValue("@provider", providerId);
            command.Parameters.AddWithValue("@id", apiModelId);

            command.ExecuteNonQuery();
        }

        public void LogApiCall(ApiCallData data)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO ApiCalls (Timestamp, Provider, Model, PromptTokens, CachedTokens, CompletionTokens, 
                                     TotalTokens, Cost, PriceMissing, RequestSummary, FullRequest, FullResponse, Reference1, Reference2)
                VALUES (@timestamp, @provider, @model, @promptTokens, @cachedTokens, @completionTokens, 
                       @totalTokens, @cost, @priceMissing, @summary, @request, @response, @ref1, @ref2);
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
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, Reference1, Reference2, PriceMissing, Provider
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
                    ProviderId = reader.GetString(12)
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
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, FullRequest, FullResponse, Reference1, Reference2, PriceMissing, Provider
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
                    ProviderId = reader.GetString(14)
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
                SELECT Id, Timestamp, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Cost, RequestSummary, FullRequest, FullResponse, Reference1, Reference2, PriceMissing, Provider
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
                    ProviderId = reader.GetString(14)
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
            command.CommandText = "SELECT Id, Model, PromptTokens, CachedTokens, CompletionTokens, TotalTokens, Provider FROM ApiCalls WHERE PriceMissing = 1";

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
                    ProviderId = reader.GetString(6)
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
        public (int TotalCalls, int TotalTokens, double TotalCost, int CallsWithoutPrice) GetStatistics()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT COUNT(*), SUM(TotalTokens), SUM(Cost), SUM(PriceMissing)
                FROM ApiCalls
            ";

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return (
                    reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                    reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                    reader.IsDBNull(2) ? 0.0 : reader.GetDouble(2),
                    reader.IsDBNull(3) ? 0 : reader.GetInt32(3)
                );
            }

            return (0, 0, 0.0, 0);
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
            command.CommandText = "SELECT OpenAIApiKey, SelectedModel, ExplanationPrompt, ProxyBypassList FROM AppSettings WHERE Id = 1";

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                return new AppSettingsData
                {
                    OpenAIApiKey = reader.IsDBNull(0) ? "" : reader.GetString(0),
                    SelectedModel = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    ExplanationPrompt = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    ProxyBypassList = reader.IsDBNull(3) ? DefaultProxyBypassList : reader.GetString(3)
                };
            }

            return new AppSettingsData { ProxyBypassList = DefaultProxyBypassList };
        }

        public void SaveAppSettings(AppSettingsData settings)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            // First get the current DefaultPricingVersion to preserve it
            var getVersionCommand = connection.CreateCommand();
            getVersionCommand.CommandText = "SELECT DefaultPricingVersion FROM AppSettings WHERE Id = 1";
            var currentVersion = getVersionCommand.ExecuteScalar()?.ToString();

            var command = connection.CreateCommand();
            command.CommandText = @"
        INSERT OR REPLACE INTO AppSettings (Id, OpenAIApiKey, SelectedModel, ExplanationPrompt, DefaultPricingVersion, ProxyBypassList)
        VALUES (1, @apiKey, @model, @prompt, @version, @bypass);
    ";

            command.Parameters.AddWithValue("@apiKey", settings.OpenAIApiKey ?? "");
            command.Parameters.AddWithValue("@model", settings.SelectedModel ?? "");
            command.Parameters.AddWithValue("@prompt", settings.ExplanationPrompt ?? "");
            command.Parameters.AddWithValue("@version", currentVersion ?? (object)DBNull.Value);
            command.Parameters.AddWithValue("@bypass", settings.ProxyBypassList ?? DefaultProxyBypassList);

            command.ExecuteNonQuery();
        }

        public void ClearAllData()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM ApiCalls";
            command.ExecuteNonQuery();
        }

        public void ResetModelToDefault(string providerId, string apiModelId)
        {
            var defaultModel = DefaultPricing.Find(providerId, apiModelId);

            if (defaultModel == null)
                return; // Not a default model, can't reset

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
        UPDATE ModelPricing 
        SET ModelName = @name, InputPrice = @input, CachedInputPrice = @cached, 
            OutputPrice = @output, LastChecked = @date, IsUserModified = 0, Source = NULL
        WHERE Provider = @provider AND ApiModelId = @id";
            command.Parameters.AddWithValue("@provider", providerId);
            command.Parameters.AddWithValue("@id", defaultModel.ApiModelId);
            command.Parameters.AddWithValue("@name", defaultModel.ModelName);
            command.Parameters.AddWithValue("@input", defaultModel.InputPrice);
            command.Parameters.AddWithValue("@cached", defaultModel.CachedInputPrice.HasValue ? defaultModel.CachedInputPrice.Value : DBNull.Value);
            command.Parameters.AddWithValue("@output", defaultModel.OutputPrice);
            command.Parameters.AddWithValue("@date", CurrentDefaultPricingVersion);
            command.ExecuteNonQuery();

            LogManager.Info($"Reset model {apiModelId} to defaults");
        }
    }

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
        /// Null when the model had no price, so the cost is not known.
        /// </summary>
        public double? Cost { get; set; } = 0.0;

        public string? RequestSummary { get; set; }
        public string? FullRequest { get; set; }
        public string? FullResponse { get; set; }
        public string Reference1 { get; set; } = "";
        public string Reference2 { get; set; } = "";
    }

    public class ModelPricingData
    {
        /// <summary>
        /// Whether the application is installed with a price for the model, so there is one to go back to.
        /// </summary>
        public bool HasInstalledPrice => DefaultPricing.Find(ProviderId, ApiModelId) != null;

        /// <summary>
        /// The Id of the Provider the price is for.
        /// </summary>
        public required string ProviderId { get; set; }

        public string ApiModelId { get; set; } = "";
        public string ModelName { get; set; } = "";
        public double InputPrice { get; set; }
        public double? CachedInputPrice { get; set; }
        public double OutputPrice { get; set; }
        public DateTime LastChecked { get; set; }
        public bool IsUserModified { get; set; }

        /// <summary>
        /// The public list the price came from. Null for an installed price or one the user entered.
        /// </summary>
        public string? Source { get; set; }

        /// <summary>
        /// A new row starts at zero, so a model with both prices at zero has not been given a price yet.
        /// </summary>
        public bool HasPrice => InputPrice > 0 || OutputPrice > 0;

        /// <summary>
        /// The row was added in the Settings window now open, so its API model ID can still be entered.
        /// </summary>
        public bool IsNew { get; set; }
    }

    public class AppSettingsData
    {
        public string OpenAIApiKey { get; set; } = "";
        public string SelectedModel { get; set; } = "";
        public string ExplanationPrompt { get; set; } = "";
        public string ProxyBypassList { get; set; } = DatabaseManager.DefaultProxyBypassList;
    }
}