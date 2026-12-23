# Trados AI Monitor - Technical Design Document

**Author:** multifarious  
**Framework:** .NET 10 (WPF)  
**Target:** Windows x64

---

## Table of Contents

1. [Executive Summary](#executive-summary)
2. [System Architecture](#system-architecture)
3. [Project Structure](#project-structure)
4. [Core Components](#core-components)
5. [Network Traffic Management](#network-traffic-management)
6. [Data Storage](#data-storage)
7. [Localisation](#localisation)
8. [Build and Deployment](#build-and-deployment)
9. [Dependencies](#dependencies)
10. [Configuration](#configuration)
11. [Critical Design Decisions](#critical-design-decisions)

---

## Executive Summary

Trados AI Monitor is a Windows application that shows what Trados Studio's AI calls cost. It runs a local proxy, reads the token usage from each response, works out the cost and stores the call.

**Key Features:**
- Real-time interception of calls to OpenAI, Anthropic and Google Gemini via HTTP proxy
- Token usage tracking (input, output, cached)
- Cost calculation, with prices the user can edit or fetch
- Excel export with full request/response data
- AI-powered explanation of a call, by the AI the user chooses
- 12-language localisation (including RTL languages)
- Comprehensive proxy state management with crash recovery

---

## System Architecture

### Application Model

The application follows a three-process architecture:

```
┌─────────────────────────────────────────────────────┐
│            TradosAIMonitor.exe                      │
│            (Main Application)                       │
│  ┌──────────────────────────────────────────────┐   │
│  │  • WPF UI                                    │   │
│  │  • TradosProxyServer (Titanium.Web.Proxy)    │   │
│  │  • DatabaseManager (SQLite)                  │   │
│  │  • HeartbeatService                          │   │
│  └──────────────────────────────────────────────┘   │
└─────────────────────────────────────────────────────┘
           │                               │
           │ Launches                      │ Updates
           │                               │ heartbeat
           ↓                               ↓
┌──────────────────────┐         ┌─────────────────────┐
│   Watchdog.exe       │         │  Heartbeat File     │
│  (Console Monitor)   │←────────│  (Temp Directory)   │
│                      │ Monitors│                     │
│  • Monitors parent   │         └─────────────────────┘
│  • Checks heartbeat  │
│  • Restores proxy    │
│    on crash          │
└──────────────────────┘
           │
           │ Registers
           ↓
┌──────────────────────┐
│  ProxyCleanup.exe    │
│  (Emergency Cleanup) │
│                      │
│  • RunOnce registry  │
│  • Next logon safety │
└──────────────────────┘
```

### Data Flow

```
┌─────────────────┐
│  Trados Studio  │
│                 │
└────────┬────────┘
         │ HTTPS Request
         │ to an AI provider
         ↓
┌─────────────────────────────────────┐
│  Windows Proxy (127.0.0.1:8888)     │
│  Set via Registry                   │
└────────┬────────────────────────────┘
         │ 
         ↓
┌──────────────────────────────────────┐
│  Titanium.Web.Proxy                  │
│  • SSL Decryption (Studio to AI)     │
│  • Request Capture                   │
│  • Response Interception             │
└────────┬─────────────────────────────┘
         │
         ├─────────────────────┐
         │                     │
         ↓                     ↓
┌─────────────────┐    ┌──────────────────┐
│  AI provider    │    │  DatabaseManager │
│  (Forwarded)    │    │  • Parse tokens  │
└─────────────────┘    │  • Calculate cost│
                       │  • Store call    │
                       └──────────────────┘
```

---

## Project Structure

`TradosAIMonitor.sln` is at the top of the repository, beside the three project folders below.

### Main Application (TradosAIMonitor.csproj)

```
TradosAIMonitor/
├── App.xaml[.cs]                   # Application entry point, startup logic
├── MainWindow.xaml[.cs]            # Primary UI, statistics dashboard
├── AboutWindow.xaml[.cs]           # About dialog
├── SettingsWindow.xaml[.cs]        # Settings: the Prices, Explain, Proxy and Updates pages
├── UpdateWindow.xaml[.cs]          # Offers a newer version and downloads it
├── Updates/                        # Finding, downloading and verifying a newer version
├── PriceChangesWindow.xaml[.cs]    # Prices that a fetched list would change, to accept or cancel
├── Explanationwindow.xaml[.cs]     # AI explanation display
├── LanguageManager.cs              # Localisation management
├── LocalMessageBox.cs              # Message boxes in the direction of the language
├── Settings.settings               # Sort column and direction of the call list
│
├── Data/
│   ├── DatabaseManager.cs          # SQLite operations, schema management
│   └── DefaultPricing.cs           # The installed prices and their version
│
├── Proxy/
│   ├── CallingProgram.cs           # Finds the program that made a connection
│   └── TradosProxyServer.cs        # HTTP proxy server, SSL interception
│
├── Services/
│   ├── AnthropicUsage.cs           # Reads the usage of Anthropic's own format
│   ├── ResponsesUsage.cs           # Reads the usage of OpenAI's Responses
│   ├── ChatCompletion.cs           # Reads the model, text and usage of a call
│   ├── ExcelExporter.cs            # Excel export
│   ├── GeminiModel.cs              # Finds the Gemini model that answered a call
│   ├── HeartbeatService.cs         # Watchdog heartbeat updates
│   ├── KeyProtection.cs            # Encrypts the API keys
│   ├── LogonCleanup.cs             # Registers ProxyCleanup for the next logon
│   ├── Logmanager.cs               # NLog wrapper
│   ├── LogText.cs                  # Takes the user's own details out of text for the log
│   ├── MessageText.cs              # Character sets and JSON formatting
│   ├── MonitorCertificate.cs       # The application's own certificate, one for each user
│   ├── CallExplainer.cs            # Asks the chosen AI to explain a call
│   ├── ExplainPrompt.cs            # The prompt of Explain, and filling it in
│   ├── CallFacts.cs                # Thinking tokens, request parts and caching rule for Explain
│   ├── PriceBook.cs                # The price list and the user's own prices, and which one a model has
│   ├── PriceList.cs                # Downloads and reads the public price list
│   ├── PriceRows.cs                # The models that the Prices page lists
│   ├── PriceText.cs                # Shows and reads a price
│   ├── PricingManager.cs           # Token cost calculations
│   ├── TierText.cs                 # The names of the service tiers, as shown
│   ├── TokenRates.cs               # What tokens cost, the rates of a tier, and the cost of a call
│   ├── Provider.cs                 # The AI services whose calls are recorded
│   ├── ProxySnapshot.cs            # Proxy state capture/restore
│   ├── Refusal.cs                  # Reads why a provider refused a call
│   ├── TrustedCertificates.cs      # Asks Windows to trust it, and removes earlier ones
│   ├── UninstallCleanup.cs         # What the application does when it is uninstalled
│   ├── WindowPlacement.cs          # Size and position of the windows when they open
│   └── WinHttpCleanup.cs           # Clears a WinHTTP proxy left by an earlier version
│
├── Resources/
│   ├── Strings.resx                # English (base)
│   ├── Strings.ar.resx             # Arabic (RTL)
│   ├── Strings.de.resx             # German
│   ├── Strings.es.resx             # Spanish
│   ├── Strings.fr.resx             # French
│   ├── Strings.he.resx             # Hebrew (RTL)
│   ├── Strings.it.resx             # Italian
│   ├── Strings.ja.resx             # Japanese
│   ├── Strings.ko.resx             # Korean
│   ├── Strings.pt.resx             # Portuguese
│   ├── Strings.uk.resx             # Ukrainian
│   ├── Strings.zh-CN.resx          # Chinese Simplified
│   └── Strings.Designer.cs         # Auto-generated resource accessor
│
├── icon.ico                        # Application icon
├── multifarious.png                # Company branding
├── TradosAIMonitor.png             # Product logo
├── app.manifest                    # Windows manifest (DPI awareness)
├── NLog.config                     # Logging configuration
└── TradosAIMonitor.iss             # Inno Setup installer script
```

### Watchdog Application (Watchdog.csproj)

```
Watchdog/
├── Program.cs                      # Console application, registry access
├── ProxyRules.cs                   # Decides whether to restore, clear or leave the proxy
├── HeartbeatWatch.cs               # Counts late heartbeats
├── ProxyState.cs                   # The snapshot file format
└── Watchdog.csproj                 # .NET 10 console project
```

**Purpose:** Background process that monitors the main application and restores proxy settings if the main application crashes or is terminated abnormally.

### ProxyCleanup Application (ProxyCleanup.csproj)

```
ProxyCleanup/
├── Program.cs                      # Console application
└── ProxyCleanup.csproj             # .NET 10 console project
```

**Purpose:** Emergency cleanup registered via the Windows RunOnce registry key while monitoring is on. Executes on next user logon if monitoring never ended cleanly.

### Tests (TradosAIMonitor.Tests.csproj)

`tests/TradosAIMonitor.Tests/` holds the xUnit tests. `CLAUDE.md` lists what they cover. `NoLogging.cs` keeps them from writing to the user's log, and `TemporaryDatabase.cs` gives each test a database of its own.

---

## Core Components

### 1. App.xaml.cs - Application Lifecycle

**Responsibilities:**
- Orphaned proxy cleanup on startup
- Proxy protection system initialisation
- Language manager initialisation
- Deleting the licence key saved by versions up to 1.3.2
- Comprehensive shutdown handling
- Cleaning up when the uninstaller starts it with `--uninstall`

**Key Methods:**
- `Application_Startup()` - Entry point, initialises protection before UI
- `InitialiseProxyProtection()` - Creates snapshot, starts heartbeat, launches watchdog
- `CleanupOrphanedProxy()` - Clears 127.0.0.1:8888 from previous crashes
- `CleanupProxyProtection()` - Restores proxy, stops heartbeat, cleans temp files
- `OnProcessExit()` - Catches Task Manager kills, shutdown events

**Shutdown Handlers:**
- `Application_Exit` - Normal shutdown
- `OnUnhandledException` - Unhandled exceptions (logs and tells the user, watchdog handles recovery)
- `OnDispatcherUnhandledException` - UI thread exceptions (logs, tells the user and carries on)
- `OnProcessExit` - Process termination (Task Manager, shutdown)

**Uninstalling:** With `--uninstall` it runs `UninstallCleanup` and ends. That comes before everything below, so it takes no proxy snapshot and starts no watchdog. See Uninstalling.

**Critical Sequence:**
1. Clear orphaned proxy FIRST (from previous crash)
2. Take proxy snapshot
3. Start heartbeat service
4. Launch watchdog
5. Initialise language
6. Delete a saved `license.key`, which contains the user's email address
7. Clear a WinHTTP proxy left by an earlier version
8. Show UI

### 2. TradosProxyServer.cs - HTTP Proxy

**Technology:** Titanium.Web.Proxy

**Address:** 127.0.0.1:8888 (hardcoded). The proxy listens on this address only, so other devices on the network cannot connect to it.

**Port already in use:** If another program holds 127.0.0.1:8888, `Start()` shuts the proxy server down and throws, and the window says that the port is in use. The Windows proxy has not been changed at that point. The library is started with `changeSystemProxySettings: false`, because by default it first removes a Windows proxy that points at its own port, and that setting may belong to the other program.

**SSL Interception Strategy:**
```csharp
OnBeforeTunnelConnect():
    if (Provider.ForHost(hostname) != null)  // the whole name must match
        // Decrypt only if the program is Trados Studio
        e.DecryptSsl = CallingProgram.IsTradosStudio(CallingProgram.NameFor(e))
    else
        e.DecryptSsl = false   // Pass through without decryption
```

**Why Selective SSL:** Prevents certificate issues with other applications (TMS, web browsers, etc.). Only Trados Studio's traffic to an AI provider requires inspection.

**Calling Program:** Other programs on the computer can call the same services. `CallingProgram.cs` takes the process ID that the library finds from the connection's port, and compares the name of that process with `SDLTradosStudio`. The program is looked up only for a provider's host. A connection from another program passes through without decryption, and the log names that program once. When the program can't be found, the connection also passes through and the log has a warning. The application's own Explain calls are not Studio's, so they pass through too, and Explain records them itself.

**Providers:** `Provider.cs` has one definition for each AI service: its ID, its name, its host and the addresses of the calls that use tokens, each with the format of its calls. The proxy decrypts and records only what a definition covers, and only when Trados Studio makes the call. They are OpenAI, Anthropic and Google Gemini. OpenAI's calls come in two formats, chat completions (`/v1/chat/completions`) and Responses (`/v1/responses`). The longer addresses under `/v1/responses`, which read, delete, cancel or compact a response or count tokens, are not recorded. Anthropic's calls come in two formats, its own (`/v1/messages`) and OpenAI's (`/v1/chat/completions`), on the same host. Its other addresses, such as `/v1/messages/count_tokens`, are not recorded. Gemini's calls are recorded only from its OpenAI-compatible address (`/v1beta/openai/chat/completions`). The ID is stored with each call and each price, so it must never change.

**Processing Pipeline:**
1. `OnRequest()` - Captures request body, stores in `e.UserData`
2. `OnResponse()` - Retrieves request from `e.UserData`, captures response
3. Finds the format of the call from its address (`Provider.FormatOf`), and skips an address that has none
4. `ProcessCall()` - Reads the call with `ReadCall`, which uses `ChatCompletion.Read` and calculates the cost
5. `DatabaseManager.LogApiCall()` - Persists to SQLite
6. `ApiCallLogged` event - Updates UI

**Character Set:** `MessageText.Decode` reads the bytes as UTF-8 unless the message names another character set. The library's own `GetRequestBodyAsString()` and `GetResponseBodyAsString()` assume ISO-8859-1 when none is named, which stored "ü" as "Ã¼". The messages passed on are not changed.

**Token Extraction:**
```json
{
  "service_tier": "default",
  "usage": {
    "prompt_tokens": 150,
    "completion_tokens": 75,
    "total_tokens": 225,
    "prompt_tokens_details": {
      "cached_tokens": 50,
      "cache_write_tokens": 70
    }
  }
}
```

**Token Extraction, Anthropic's Messages:** `AnthropicUsage.cs` reads them.
```json
{
  "usage": {
    "input_tokens": 100,
    "cache_read_input_tokens": 2000,
    "cache_creation_input_tokens": 300,
    "cache_creation": { "ephemeral_5m_input_tokens": 300, "ephemeral_1h_input_tokens": 0 },
    "output_tokens": 50,
    "service_tier": "standard",
    "speed": "standard",
    "inference_geo": "global"
  }
}
```
- `input_tokens` leaves out the tokens read from the cache and written to it. The prompt tokens that are stored are the sum of all three, 2,400 here, so they mean the same for every provider
- Whatever changes the price is stored as the service tier: `priority`, `batch`, `fast-mode`, `us-only`, `1h-cache`, `web-search`, or several joined with `+`. The application has no rates for these, so the call has no price
- A streamed response has the input in `message_start` and the final counts in the last `message_delta`, which can leave out what has not changed. A stream with no `message_delta` ended early and is not recorded
- In OpenAI's format Anthropic reports no cached tokens and no tier. A workspace that is set to process in the US only can't be recognised there, and its calls are priced at the global rates

**Token Extraction, OpenAI's Responses:** `ResponsesUsage.cs` reads them.
```json
{
  "status": "completed",
  "service_tier": "default",
  "output": [ { "type": "message" } ],
  "usage": {
    "input_tokens": 2000,
    "input_tokens_details": { "cached_tokens": 1200, "cache_write_tokens": 300 },
    "output_tokens": 90,
    "output_tokens_details": { "reasoning_tokens": 64 },
    "total_tokens": 2090
  }
}
```
- A streamed response has all of this in its last event, `response.completed`, `response.incomplete` or `response.failed`. A stream without one ended early and is not recorded
- OpenAI charges for its own tools beyond the tokens. A call that used one has it in the service tier: `web-search`, `file-search`, `code-interpreter`, `image-generation` or `shell`. Cache writes that are kept for 12 hours cost more than the others, and are there as `12h-cache`. The application has no rates for these, so the call has no price
- A call that runs in the background is answered before the work is done, without its usage. It is not recorded, and the log has a warning
- The summary is the instructions, or the input when there are none

**Token Extraction, Gemini:** The format is OpenAI's, with these differences.
- The model that is stored is the one in the response (`GeminiModel.cs`), because Google answers a call to a retired model with another one and charges for that. From 1 December 2026 `gemini-2.5-pro` goes to `gemini-3.8-flash`. The `models/` in front of a name is removed
- Thinking tokens are charged as output. The completion tokens leave them out, so they are the difference between the total and the prompt tokens. A call from Trados Studio reported 611 prompt, 64 completion and 2,225 total tokens, so 1,550 were thinking tokens. This is done for every provider that uses the format, and changes nothing where the numbers add up
- An error comes in a list, not in an object

**Streamed Chat Completions:** The usage is read from the last part that has it. OpenAI sends it only when the request sets `stream_options.include_usage`. Without it the call is not recorded, and the log names the model, because it would show as costing nothing.

**Refused Calls:** A response with an HTTP status of 400 or above is a refusal, such as 429 (over the limit), 404 (no such model) or 401 (wrong key). It used nothing and cost nothing. Only its request is read (`ChatCompletion.ReadRefused`), because the response can be empty or a web page.
- `ApiCalls` stores that the call was refused, and the status. `Refusal.ReasonIn` reads the provider's reason from the stored response when it is shown. OpenAI and Anthropic put the error in an object, Google in a list
- The reason never goes in the log. A message about a wrong key can hold part of the key
- The list, the details and the Excel export show "Refused (429)" in place of the cost. The details and the export also show the reason
- Refused calls count in the number of calls. The average leaves them out, and a line under the totals says how many there were
- They do not count on the Prices page, so a model whose calls were all refused is not listed as needing a price
- Explain does not send them to the AI. It says that there is nothing to explain
- An error that comes partway through a streamed response has the status 200. It is not treated as a refusal, except for the Responses API
- A call to the Responses API can fail after it was accepted. Its status is 200, and the response has an error and no usage (`Refusal.HasFailed`). It is shown as refused, without the status. One that used tokens before it failed keeps them and their cost

**Proxy Lifecycle:**
- `Start()` - Takes snapshot → Checks that Windows accepts the certificate → Configures proxy → Sets Windows proxy → Waits 2s for propagation
- `Stop()` - Restores original proxy state → Detaches handlers → Disposes server. Returns false if the state could not be restored, and the window tells the user

### 3. DatabaseManager.cs - Data Persistence

**Technology:** SQLite (Microsoft.Data.Sqlite)

**Database Location:** `%APPDATA%\TradosAIMonitor\tradosai.db`

**Schema:**

```sql
CREATE TABLE ApiCalls (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Timestamp TEXT NOT NULL,
    Model TEXT NOT NULL,
    PromptTokens INTEGER NOT NULL,
    CachedTokens INTEGER NOT NULL DEFAULT 0,
    CompletionTokens INTEGER NOT NULL,
    TotalTokens INTEGER NOT NULL,
    Cost REAL NOT NULL,
    RequestSummary TEXT,
    FullRequest TEXT,        -- Complete JSON request
    FullResponse TEXT,       -- Complete JSON response
    Reference1 TEXT,
    Reference2 TEXT,
    PriceMissing INTEGER NOT NULL DEFAULT 0, -- 1 when the model, or the tier of the call, had no price
    Provider TEXT NOT NULL DEFAULT 'openai', -- Provider.Id
    CacheWriteTokens INTEGER NOT NULL DEFAULT 0,
    ServiceTier TEXT,        -- From the response. Empty when it did not say
    IsExplanation INTEGER NOT NULL DEFAULT 0, -- 1 when Explain made the call
    IsRefused INTEGER NOT NULL DEFAULT 0, -- 1 when the provider refused the call
    StatusCode INTEGER       -- The HTTP status. Empty when it is not known
);

CREATE INDEX idx_timestamp ON ApiCalls(Timestamp);
CREATE INDEX idx_model ON ApiCalls(Model);

-- The price list: installed and fetched prices, per million tokens
CREATE TABLE PriceList (
    Provider TEXT NOT NULL,             -- Provider.Id
    ApiModelId TEXT NOT NULL,
    InputPrice REAL NOT NULL,
    CachedInputPrice REAL,              -- Empty: cached tokens cost the input price
    CacheWritePrice REAL,               -- Empty: tokens written to the cache cost the input price
    OutputPrice REAL NOT NULL,
    Date TEXT NOT NULL,                 -- When the price was checked or fetched
    Source TEXT,                        -- The public list a fetched price came from. Empty: installed
    PRIMARY KEY (Provider, ApiModelId)
);

-- The rates of the other tiers and of long prompts, for the prices in the list
CREATE TABLE ExtraRates (
    Provider TEXT NOT NULL,
    ApiModelId TEXT NOT NULL,
    Tier TEXT NOT NULL,                 -- default, priority or flex
    AbovePromptTokens INTEGER NOT NULL, -- 0: short prompts
    InputPrice REAL NOT NULL,
    CachedInputPrice REAL,
    CacheWritePrice REAL,
    OutputPrice REAL NOT NULL,
    PRIMARY KEY (Provider, ApiModelId, Tier, AbovePromptTokens)
);

-- The prices the user entered
CREATE TABLE OwnPrices (
    Provider TEXT NOT NULL,
    ApiModelId TEXT NOT NULL,
    InputPrice REAL NOT NULL,
    CachedInputPrice REAL,
    OutputPrice REAL NOT NULL,
    Date TEXT NOT NULL,                 -- When the user entered the price
    PRIMARY KEY (Provider, ApiModelId)
);

CREATE TABLE AppSettings (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    ExplainProvider TEXT,               -- The provider whose AI explains
    ExplanationPrompt TEXT,
    DefaultPricingVersion TEXT,         -- The version of the installed prices last added to the price list
    ProxyBypassList TEXT,
    CheckForUpdates INTEGER NOT NULL DEFAULT 1 -- 1 when the application looks for a newer version at each start
);

CREATE TABLE ExplainAccounts (
    Provider TEXT PRIMARY KEY,
    ProtectedKey TEXT NOT NULL,         -- Encrypted for the user's Windows account
    Model TEXT NOT NULL
);
```

**Database Version:** `PRAGMA user_version`. 1 means that calls stored by version 1.3.2 and earlier have had their characters corrected (`RepairMisreadCalls`). It runs once, in one transaction, when the database is opened. 2 means that what earlier versions left in the file has been removed (`RemoveLeftovers`): keys in plain text and the texts of cleared calls. If that fails, the application starts all the same and tries again the next time. Missing columns are added separately, by `MigrateDatabase`.

**Moving the Old Prices:** Earlier versions stored no provider, and kept every price in one table, `ModelPricing`. `MigrateDatabase` marks the calls as OpenAI's, the only provider recorded until then. `MoveOldPrices` moves the prices the user entered to `OwnPrices` and removes the table, in one transaction. A price of zero, a row that still has the placeholder ID of a new model, and a row where only the name was changed are not kept.

**Moving the OpenAI Key:** Earlier versions could explain only with OpenAI, and kept its key and model in `AppSettings`. `MoveOpenAIAccount` moves them to `ExplainAccounts`, leaves OpenAI chosen, and removes the two columns, in one transaction. It replaces the saved prompt with the new default only if it is the earlier default, unedited.

**Protecting the Keys:** `KeyProtection.cs` encrypts the API keys with Windows' data protection (DPAPI) for the user's account. A key that can't be decrypted, as in a database from another computer or account, counts as not entered. A key that can't be encrypted is not saved. Earlier versions stored them as plain text in the column `ApiKey`. `ProtectKeys` encrypts them and renames the column, in one transaction.

**Deleted Text:** SQLite keeps deleted text in the file until something else needs the space. `ClearAllData` overwrites the calls (`secure_delete`) and then rebuilds the file (`VACUUM`), which also makes it smaller. The calls that are still stored are not encrypted, because any program that runs in the user's account could read them all the same.

**Marking Earlier Refused Calls:** Earlier versions stored a refused call as one that used nothing. When `MigrateDatabase` adds the `IsRefused` and `StatusCode` columns, `MarkRefusedCalls` marks the calls that have no tokens and an error in the response, in the same transaction. Only Google's errors name the status, so the others show "Refused" without a number.

**Installed Prices:** `DefaultPricing.cs` holds the prices the application is installed with, and their version, which is the date they were checked, with a letter when they changed again on the same day. At startup a newer version is added to `PriceList` without asking. It leaves a price alone if that was fetched after the installed ones were checked. The user's own prices and the recorded costs do not change. When `MigrateDatabase` adds the `CacheWritePrice` column to an earlier database, it clears the stored version, so the installed prices are added again with their extra rates.

**Finding a Price:** A price belongs to a provider and a model, because two providers can charge differently for the same model. `PriceBook.Find()` looks for the exact model name of that provider, then for the name without a trailing date (`gpt-5.5-2026-04-23`, then `gpt-5.5`). Anthropic writes the date without hyphens (`claude-haiku-4-5-20251001`). For each name the user's own price comes before the list. A price of zero means that the model is free.

**Prices Page:** The first page of Settings lists the models the user has called or entered a price for. Those with no price come first, then the most called. A search looks through every model in the price list as well (`PriceRows.cs`). Selecting a model shows its price below the table, where the user can enter their own or remove it. "Extra Rates" there opens a table of the rates of each tier and prompt length, which cannot be changed. A model that is not in the list gets a price by typing its ID in the search box. Its provider is the one chosen in the filter. When all are shown, a name that starts with `claude` is Anthropic's, one that starts with `gemini` is Google's, and any other is OpenAI's.

**Fetching Prices:** "Fetch Prices" on that page downloads the LiteLLM price list from GitHub (`PriceList.cs`), and only when it is clicked. The request carries nothing about the user.
- Only the chat models of the providers in `Provider.cs` are read, because only their calls are recorded. Models with audio prices are left out, except Gemini's, whose text models have a price for audio input. Gemini models past their retirement date are left out too, and so is a dated name with the same rates as the name without the date
- The extra rates are read from the names that end in `_above_NNNk_tokens`, `_priority` and `_flex`. One without an input and an output price is left out
- If one of those prices cannot be used, nothing is changed. The list has to hold numbers from 0 to 10,000 dollars per million tokens
- `PriceChangesWindow` shows each rate that would change, for the models the user has called. The user accepts or cancels all of it. With no such change, the list is updated without asking
- A model that the fetched list leaves out keeps the price it has
- The user's own prices never change

**Rates of a Call:** `ModelPrice.RatesFor()` picks the rates and `TokenRates.CostOf()` works out the cost.
- The tier is the one in the response, because OpenAI can process a priority request as standard. "fast" is another name for priority. A response that names no tier has the standard rates
- A prompt over the model's threshold (272,000 tokens for OpenAI, 100,000 for `claude-haiku-5-5`, 200,000 for `gemini-3.1-pro-preview`, cached ones included) has the rates of long prompts for all its tokens
- Each prompt token is charged once: at the cached price if it was read from the cache, at the cache write price if it was written to it, and at the input price otherwise
- A tier or a length with no rates of its own gives no price. For example, OpenAI has no priority rate for long prompts to `gpt-5.5`
- The user's own price is used as entered for every call, with no extra rates
- Batch jobs, OpenAI's 12-hour cache and its surcharge for regional processing are not covered
- Anthropic's priority and batch tiers, fast mode, processing in the US only, the one-hour cache and web searches have no rates here, so those calls have no price
- A Gemini call on the free tier shows the paid price. The user can enter a price of 0
- The installed prices do not change by themselves. Those of `gemini-3.8-flash` and `gemini-3.6-flash` double on 1 January 2027, and from 12 January 2027 writing to the cache of a Gemini 4 model costs 1.25 times the input price. After that the prices have to be fetched or a new version installed

**To confirm:** that OpenAI counts the tokens written to the cache as part of the prompt tokens. No such call has been recorded yet. Of OpenAI's Responses: that the output tokens include the thinking tokens, and whether a response that stopped early or failed reports its usage. Calls from Trados Studio to Anthropic were read correctly in both formats on 22 December 2026, but none of them was streamed or used the cache. Of Gemini's calls: how the response reports cached tokens and a tier other than standard. The ones recorded so far named no tier.

**Calls Without a Price:** The cost is null in the application and `PriceMissing` is 1 in the database, where `Cost` holds 0. The list, the details and the Excel export show "No price", and the total and the average leave the call out. `PricingManager.PriceRecordedCalls()` gives these calls a cost once their model has a price. It runs at startup and as soon as a price is saved, removed or fetched. A call that already has a cost is never changed.

**Key Operations:**
- `LogApiCall()` - Inserts API call record with full JSON
- `GetRecentCalls()` - The latest 100 calls, for the list
- `GetAllCalls()` - Every call, for the export
- `GetStatistics()` - Totals over every call
- `GetExplanationStatistics()` - The part of the totals that is Explain's own calls
- `UpdateReference()` - Saves the references the user types
- `GetPrices()` - The price list and the user's own prices, as a `PriceBook`
- `SaveOwnPrice()`, `DeleteOwnPrice()` - The user's own price of a model
- `UpdatePriceList()` - Saves a fetched price list, all or none
- `GetCalledModels()` - The models called, with the number of calls that were not refused
- `ClearAllData()` - Reset: deletes every call, also from the file, and keeps the prices and settings

### 4. ProxySnapshot.cs - State Management

**Purpose:** Captures and restores Windows proxy configuration to preserve corporate proxy settings.

**What's Captured:**
- WinINet registry settings:
  - `ProxyEnable` (0 or 1)
  - `ProxyServer` (e.g., "proxy.company.com:8080")
  - `ProxyOverride` (bypass list)
  - `AutoConfigURL` (PAC file URL)

**Methods:**
- `TakeSnapshot()` - Reads the registry
- `SaveSnapshot()` - Serialises to JSON in temp directory
- `RestoreState()` - Writes the registry. Returns false if it could not, and the application tells the user
- `BroadcastProxyChanges()` - Calls `InternetSetOption` to notify Windows

**Orphaned Proxy Detection:**
```csharp
if (state.ProxyServer.Contains("127.0.0.1:8888"))
{
    // Our proxy from previous crash - clear it
    state.ProxyServer = string.Empty;
    state.ProxyEnable = 0;
}
```

**Windows Registry Path:**
```
HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings
```

### 5. HeartbeatService.cs - Crash Detection

**Mechanism:** Writes current timestamp to a file every 2 seconds.

**File Location:** `%TEMP%\TradosProxy_Heartbeat_{sessionId}.txt`

**Purpose:** Allows watchdog to detect if main application is frozen or terminated.

**Implementation:**
```csharp
public void Start()
{
    UpdateHeartbeat();                            // writes the time to the file
    _heartbeatTimer.Change(0, _updateIntervalMs);
}
```

**Watchdog Detection:**
```csharp
var lastWriteTime = File.GetLastWriteTimeUtc(heartbeatPath);
var age = DateTime.UtcNow - lastWriteTime;

return age.TotalMilliseconds <= timeoutMs;  // Default 8000ms
```

The watchdog acts only after five late checks in a row, one a second. A computer waking from sleep gives a late reading before the application has had time to write again.

### 6. Watchdog.exe - Crash Recovery

**Arguments:**
```
--parent <PID>
--snapshot <path>
--heartbeat <path>
--timeout <ms>  (default: 8000)
```

**Monitoring Loop:**
```csharp
while (true)
{
    if (!IsProcessRunning(parentPid))
        RestoreProxyAndExit("Parent process died");

    if (heartbeat.IsLost(IsHeartbeatFresh()))
        RestoreProxyAndExit("Heartbeat timeout");

    Thread.Sleep(1000);
}
```

**Recovery Actions** (`ProxyRules.Decide`):

| Current proxy | Snapshot | Action |
|---|---|---|
| Not `127.0.0.1:8888` | Any | Change nothing |
| `127.0.0.1:8888` | Usable | Restore the user's settings |
| `127.0.0.1:8888` | Missing, unreadable, or itself `127.0.0.1:8888` | Clear the proxy |

The first row is the normal exit: the application has already restored the settings and deleted the snapshot. After acting, the watchdog removes the RunOnce entry and exits.

**RunOnce Registry** (`LogonCleanup` in the application registers it when monitoring starts and removes it when the proxy is restored):
```
HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce
    TradosAIMonitor_ClearProxy = "C:\...\ProxyCleanup.exe"
```

### 7. ProxyCleanup.exe - Emergency Safety Net

**Trigger:** Windows RunOnce mechanism (executes on next user logon)

**Operation:**
```csharp
if (proxyServer.Contains("127.0.0.1:8888"))
{
    key.SetValue("ProxyEnable", 0);
    key.SetValue("ProxyServer", "");
    BroadcastProxyChanges();
}
else
{
    // Not our proxy - leave it alone
}
```

**Why It Exists:** A power cut or a forced shutdown ends the watchdog as well as the application. This clears the proxy at the next logon. It clears rather than restores, so a company proxy has to be set again in that case.

### 8. LanguageManager.cs - Localisation

**Supported Languages:**
- English (en) - Base
- German (de)
- French (fr)
- Spanish (es)
- Italian (it)
- Portuguese (pt)
- Chinese Simplified (zh-CN)
- Japanese (ja)
- Korean (ko)
- Arabic (ar) - RTL
- Hebrew (he) - RTL
- Ukrainian (uk)

**Implementation:**
```csharp
LanguageManager.Initialize();        // at startup: the saved language, or that of Windows
LanguageManager.SetLanguage("de");   // sets the culture and saves it
```

**Saved In:** `%APPDATA%\TradosAIMonitor\language.txt`

**Chinese:** `CodeOf()` gives `zh-CN` for every form of Chinese, because Simplified is the only translation. The other languages use their two-letter code.

**Resource Files:** All in `Resources/` directory with pattern `Strings.{culture}.resx`

**Critical Detail:** Empty `<value />` tags in localised .resx files cause fallback to English. These must be removed.

**FlowDirection:** `LanguageManager.FlowDirection` is right to left for Arabic and Hebrew. See RTL Languages under Localisation.

### Excel Export

`ExcelExporter.Export` writes all the recorded calls with ClosedXML. A cell in Excel holds 32,767 characters. A longer text is cut and ends with a note that says so, because the library refuses it and would stop the whole export.

**Token Columns:** Prompt, completion, total, cached and cache-write tokens. The cached and the cache-write tokens are part of the prompt tokens and have prices of their own. To work out a cost from the file, take both away from the prompt tokens before using the input price.

### About Window

**Links:** Both open in the browser.
- **Help**, how to install and use the application: `https://multifarious.filkin.com/docs/trados-ai-monitor/overview/`
- **Support**, to report a problem or ask a question: `https://github.com/paulfilkin/multifarious-support`

**Height:** Follows the text, which has a different length in each language. The text scrolls only when the screen is too small for it.

### 9. WindowPlacement.cs - Size and Position

**Operation:** `MainWindow` calls `OpenOnPointerMonitor` in its constructor, which reads the size in the XAML. The rest happens when the window has a handle and is not shown yet.
1. Find the monitor with the mouse pointer, its working area and its scaling
2. `Fit` works out the size and position in pixels, centred in the working area
3. Where the monitor is too small, the window shrinks to fit, below its minimum size if it has to
4. Move the window to the monitor, so it takes that scaling, then set its size and position

**Why It Exists:** WPF works out the first size at the main monitor's scaling and keeps those pixels on the monitor it opens on. With the main monitor at 225%, the window was larger than a 1920 x 1080 monitor at 100% and its title bar was off the screen.

**Windows with an owner:** `SettingsWindow`, `UpdateWindow`, `PriceChangesWindow` and `ExplanationWindow` call `OpenOverOwner`. It works the same way with the owner's monitor. `FitOver` centres the window over its owner and moves it as far as it takes to stay inside the working area. `AboutWindow` does not use it, because its height follows its text.

### 10. WinHttpCleanup.cs - Leftover WinHTTP Proxy

**Purpose:** Version 1.3.2 and earlier set the WinHTTP proxy and did not restore it. This clears it at startup.

**Operation:**
1. Read `netsh winhttp show proxy`
2. If it does not contain `127.0.0.1:8888`, change nothing: the setting is the user's own
3. Otherwise run `netsh winhttp reset proxy`, which shows a UAC prompt, and read the setting again
4. If the prompt is refused or the setting is still there, log it and tell the user

Only the address is looked for, because `netsh` prints in the language of Windows.

---

## Network Traffic Management

### Windows Proxy Configuration

**The Windows proxy (WinINet)** is the only one the application sets:
- Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings`
- Values: `ProxyEnable`, `ProxyServer`, `ProxyOverride`, `AutoConfigURL`
- It belongs to the user, so it needs no elevation

**The WinHTTP proxy** is separate, belongs to the computer and needs elevation. Windows Update and some services use it. Trados Studio's calls do not, so the application leaves it alone, apart from clearing one left by an earlier version (`WinHttpCleanup`).

**Proxy Setting Sequence:**
```csharp
1. key.SetValue("ProxyEnable", 1)
2. key.SetValue("ProxyServer", "127.0.0.1:8888")
3. InternetSetOption(INTERNET_OPTION_SETTINGS_CHANGED)
4. InternetSetOption(INTERNET_OPTION_REFRESH)
5. Thread.Sleep(2000)  // Wait for Windows to propagate
```

If the settings cannot be written, `Start()` restores the user's own, stops the proxy server and throws, so the window shows an error and not "Monitoring started".

**Why 2-second Wait:** Windows applications cache proxy settings at startup. Changes don't affect running processes immediately.

### SSL Certificate Management

**Certificate:** Each user has one root certificate, named "Trados AI Monitor" (`MonitorCertificate`). It signs what the proxy shows Trados Studio. Every copy of the application on the computer uses the same one.

**File:** `%APPDATA%\TradosAIMonitor\certificate.dat` holds the certificate and its private key, encrypted with Windows' data protection (DPAPI) for the user's account. The key is loaded into memory only. A file that can't be read, as from another computer, is replaced by a new certificate.

**Limited to the providers:** A name constraint names the hosts in `Provider.cs`, so Windows refuses anything the certificate signs for another site. `DisableWildCardCertificates` is on, because the library would otherwise sign for `*.openai.com`, which is outside the limit. A new provider needs a new certificate, which `LoadOrCreate` makes by itself, and Windows then asks every user again.

**The name is written as UTF-8:** The library writes names that way, and Windows compares them byte by byte. .NET writes this name as a `PrintableString`, and Windows then trusts nothing that the certificate signs.

**Lifetime:** Two years. It is renewed when less than 30 days are left.

**Trust:** Only the public part goes into the user's trusted certificates (`CurrentUser\Root`, not machine-wide). Windows asks the user first, and the application explains the question before that (`MainWindow.AskToTrust`). The library is created with `userTrustRootCertificate: false`, so it adds nothing itself.

**Check before every start:** `IsAccepted` has the library sign for each provider's host and asks Windows whether it accepts the result. If not, `Start()` throws before the proxy settings are changed. Without this, Trados Studio's calls would fail when the user refuses the certificate, or when an organisation doesn't allow users to trust their own.

**Earlier certificates:** Up to version 1.3.2 the library made a certificate for each program folder, in `rootCert.pfx`, and stored it with its key in `CurrentUser\My` as well. `TrustedCertificates.RemoveEarlier` runs once monitoring has started. It deletes the key, the copy in `My`, the file, and then the trusted certificate, for which Windows asks the user. If the user refuses, the certificate stays without a key, and the application doesn't ask again. It removes only the certificate in its own folder's file, because other programs use the same library and the same name. Certificates that `MonitorCertificate` has replaced are removed as well.

**Selective SSL Decryption:**
```csharp
OnBeforeTunnelConnect:
    - Trados Studio to the hosts in Provider.cs → Decrypt (inspect JSON)
    - All other programs and domains → Pass through (no decryption)
```

**Why:** Prevents certificate trust issues with corporate TMS systems, browsers, etc.

### Critical Limitation: Windows Proxy Caching

**Problem:** Applications cache proxy configuration at process startup.

**Impact:** Trados Studio must be restarted after starting the monitor for reliable interception.

**Evidence:** This limitation affects all proxy tools (Fiddler, Charles, etc.)

**Solution Attempted:** Broadcasting `INTERNET_OPTION_SETTINGS_CHANGED` helps but doesn't force running apps to reload.

**User Documentation:** The application does not tell the user.

---

## Data Storage

### SQLite Database

**Location:** `%APPDATA%\TradosAIMonitor\tradosai.db`

**Connection String:** `Data Source={path}`

**Schema Version:** see Database Version under DatabaseManager.cs

### Logging

**Technology:** NLog

**Location:** `%APPDATA%\TradosAIMonitor\logs\`

**Files:**
- `TradosAIMonitor-{shortdate}.log`, one for each day

**Rotation:** Daily. Logs older than 7 days are deleted when the application writes to the log (`maxArchiveDays`)

**Log Levels:**
- Info - Normal operations
- Warn - Orphaned proxies, missing watchdog
- Error - Exceptions
- Fatal - Critical startup failures

**What stays out of the log:** No text from a request, a response, an explanation or a reference is written, because users send their logs when they ask for support.

**The User's Own Details:** Users send their logs when they ask for support, so these are left out as well.
- Only requests to an AI provider are logged. The proxy also sees the unencrypted requests of other programs, and their addresses are not written
- Of the proxy settings the log says only whether a server, exceptions and a configuration script are set (`LogText.Of`). Their addresses can name a company's own servers
- `LogManager` replaces the user's folder in every message and exception (`LogText.WithoutUserName`), because its name is usually the user's

**API key:** The log says only whether a key is entered. No part of the key and not its length is written, because users send their logs when they ask for support.

**Layout:**
```
2025-11-18 14:23:45.1234|INFO|TradosAIMonitor.App|Application starting
```

### Temporary Files

**Session Files:**
- `%TEMP%\TradosProxy_Snapshot_{sessionId}.json` - Proxy state
- `%TEMP%\TradosProxy_Heartbeat_{sessionId}.txt` - Watchdog heartbeat

**Cleanup:** Deleted on normal shutdown; watchdog handles crash scenarios

---

## Localisation

### Resource File Structure

**Base Language:** `Strings.resx` (English)

**Translations:** `Strings.{culture}.resx` (e.g., `Strings.de.resx`)

**Generator:** PublicResXFileCodeGenerator (only on base file)

**Output:** `Strings.Designer.cs` (strongly-typed accessor)

### XAML Binding

```xml
<TextBlock Text="{x:Static res:Strings.Main_CallDetails}" />
<Button Content="{x:Static res:Strings.Main_Export}" />
```

### C# Usage

```csharp
using TradosAIMonitor.Resources;

LocalMessageBox.Show(
    string.Format(Strings.Export_Error, ex.Message),
    Strings.Common_Error,
    MessageBoxButton.OK,
    MessageBoxImage.Error);
```

### Language Switching

```csharp
LanguageManager.SetLanguage("de");
// The application has to restart, and offers to
```

### RTL Languages

WPF does not take the direction from the language, so the application sets it:
- Every window sets `FlowDirection = LanguageManager.FlowDirection` in its constructor, and everything inside inherits it. A new window has to do the same
- Message boxes go through `LocalMessageBox.Show`, which adds the right-to-left options and opens them on the same screen as the application
- A number with a word after it, such as the token counts, follows the language
- JSON, model names, dates, numbers, prices and addresses stay left to right. Text uses the `LeftToRightText` and `LeftToRightCell` styles in `App.xaml`, which keep it beside its label, and text boxes set `FlowDirection="LeftToRight"`

**Testing Required For:**
- UI alignment
- Text truncation
- Icon positions

### Common Localisation Pitfalls

1. **Duplicate Null References:**
   - Problem: `<value />` in translated .resx files
   - Effect: Falls back to English even when translation exists
   - Fix: Remove `<value />` entries entirely

2. **Missing Translations:**
   - Problem: Key exists in English but not in translation
   - Effect: Falls back to English
   - `LanguageTests.cs` fails when a translation lacks a text, or has different placeholders

3. **Plurals:**
   - Languages form them differently, so a count is written after a colon: "Calls exported: 5"

4. **Retrofit Complexity:**
   - Always use resource strings from day one
   - Retrofitting hardcoded strings is error-prone

---

## Build and Deployment

### Build Configuration

**Framework:** net10.0-windows

**Target:** win-x64 (64-bit Windows)

**Output Type:** WinExe (Windows application, no console)

**Self-Contained:** The installer is made from a self-contained publish, so its users need no .NET runtime.

### Helper Programs

The application's project references `Watchdog.csproj` and `ProxyCleanup.csproj`. A build or a publish then puts each helper beside the application with the `.dll` and `.runtimeconfig.json` it needs to start.

### Publishing

**Command:**
```bash
dotnet publish -c Release -r win-x64 --self-contained true
```

**Output:** `bin\Release\net10.0-windows\win-x64\publish\`

**Contents:**
- TradosAIMonitor.exe
- Watchdog.exe and ProxyCleanup.exe, each with its `.dll` and `.runtimeconfig.json`
- All dependencies (.dll files)
- NLog.config
- LICENSE
- All localised resource DLLs

### Inno Setup Installer

**Script:** `TradosAIMonitor.iss`

**GUID:** `{E5355187-3764-43F6-ACD8-39E3A00686A1}`

**Features:**
- 64-bit only
- Per-user installation (no admin required)
- Start Menu shortcut
- Optional desktop icon
- Modern wizard UI
- LZMA2 compression

**Output:** `Releases\TradosAIMonitorSetup-<version>.exe`

**Registry:**
- Uninstall entry in user registry
- No system-wide changes

**While it runs:** The application holds the mutex `TradosAIMonitor_Running` (`AppMutex` in the script). Setup and Uninstall then ask the user to close it.

**Updating:** Setup installs over the earlier version. It doesn't run the uninstaller, so everything is kept and nothing is asked.

### Uninstalling

Before it deletes the program's files, the uninstaller runs:
1. `ProxyCleanup.exe`, which clears a Windows proxy that still points at the monitor, and the entry that would run it at the next logon
2. `TradosAIMonitor.exe --uninstall`, which runs `UninstallCleanup`. The application asks the questions, because it has every language and the installer is only in English

`UninstallCleanup`:
- Asks whether to delete the recorded calls, prices, settings, keys and logs. No is the default
- Removes the certificate and its key, whatever the answer. Windows asks the user before it deletes a trusted certificate, and a message explains that first
- Deletes only the files that the application and its earlier versions wrote (`DeleteData`), and a folder only when it is empty. It says so when a file could not be deleted
- Shuts the log down before it deletes the logs, because a later line would write a new one

**Silent uninstall:** The uninstaller adds `--silent`. Nothing is asked and the data is kept. The certificate's key is deleted, but the certificate stays in Windows' list, because Windows would ask the user before deleting it.

### Automatic Updates

**Where they come from:** `UpdateConfig` has the address on multifarious.filkin.com, the name of the product and the public keys. Releases are published there with multifariousRelease.

**The check:** `UpdateClient.FindNewerAsync` asks for the newest stable release. It runs at each start, unless the user turned it off, and when the user clicks Check now on the Updates page. A failed check at startup is only logged.

**Privacy:** The request has the name and the version of the application. It has nothing about the user or their work. As with any request, the website also sees the IP address.

**The offer:** A newer version is shown in an amber bar across the top of the main window. Clicking it opens `UpdateWindow` with the release notes, which are in English, and Download and install.

**Verifying:** The installer is downloaded to `%TEMP%\TradosAIMonitor\Updates`. It is kept only when all of these are right:
1. The size
2. The SHA-256 checksum
3. The ECDSA P-256 signature of a text with the product, the version, the channel, the checksum and the size, made with a key that the application knows

The key for signing is never on the website, so somebody who takes over the website still can't give users another installer. The download must be on the same website as the answer. The folder is emptied at the next start.

**Installing:** The order protects the user's proxy settings:
1. Another running copy has to be closed first. The installer would otherwise stop without a word, because of the mutex
2. Monitoring stops. When the user's own proxy can't be restored, nothing is installed
3. The main window closes, and the usual clean-up runs
4. The watchdog is ended, because it has nothing left to do and its file has to be replaced
5. The installer starts without questions and with `/RELAUNCH=yes`, which makes it start the application again. Another silent installation doesn't start it

**A new key:** It has to be in the application, and with the users, before a release is signed with it.

**Not updated this way:** Version 1.3.2 and earlier have no updates, so their users install the next version by hand.

### Version Management

**Version:** On five lines: `<Version>` in `TradosAIMonitor.csproj`, and `AppVersion`, `AppVerName`, `VersionInfoVersion` and `OutputBaseFilename` in `TradosAIMonitor.iss`. multifariousRelease sets them

**Release:** Releases are made with multifariousRelease. It sets the version, dates the changelog heading, builds and signs the installer, publishes it to multifarious.filkin.com and GitHub, and tags the commit.
- Changes for the next version go in `Docs/CHANGELOG_TradosAIMonitor.md` under a heading `## <version> - unreleased`. The release notes are made from that section, without its Internal part
- No workflow runs on a version tag. `releaseWorkflow` is off in `.github/designated-driver.json`, because the workflow and multifariousRelease would both make the GitHub release

**Logged at Startup:**
```
=== APPLICATION STARTING ===
Version: <version>
OS: <Windows version>
.NET: <runtime version>
```

---

## Dependencies

### NuGet Packages

The versions are in `TradosAIMonitor.csproj`.

| Package | Purpose |
|---------|---------|
| **ClosedXML** | Excel export |
| **NLog** | Logging |
| **Titanium.Web.Proxy** | HTTP/HTTPS proxy |
| **Microsoft.Data.Sqlite** | SQLite database |

### Windows APIs (P/Invoke)

**wininet.dll:**
```csharp
[DllImport("wininet.dll", SetLastError = true)]
bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);
```
- `INTERNET_OPTION_SETTINGS_CHANGED` (39)
- `INTERNET_OPTION_REFRESH` (37)

**netsh.exe:** (Process execution, not P/Invoke; `WinHttpCleanup` only)
- `netsh winhttp reset proxy`
- `netsh winhttp show proxy`

### External Dependencies

**The AI That Explains:**
- `https://api.openai.com/v1/chat/completions`
- `https://api.anthropic.com/v1/chat/completions`
- `https://generativelanguage.googleapis.com/v1beta/openai/chat/completions`
- Used for "Explain" feature, only the one the user chooses
- Requires user-provided API key
- Not required for core functionality

**LiteLLM Price List:**
- Address: `https://raw.githubusercontent.com/BerriAI/litellm/main/model_prices_and_context_window.json` (MIT licence)
- Downloaded only when the user clicks "Fetch Prices" in Settings
- Not required for core functionality

---

## Configuration

### Application Settings (SQLite)

**Table:** `ExplainAccounts`, with the encrypted API key and the model of each provider for the Explain feature

**Table:** `AppSettings`

**Fields:**
- `ExplainProvider` - The provider whose AI explains
- `ExplanationPrompt` - Customisable prompt template
- `DefaultPricingVersion` - The version of the installed prices last added to the price list
- `ProxyBypassList` - Hosts that do not go through the proxy
- `CheckForUpdates` - Whether the application looks for a newer version at each start

### User Preferences

**Language:** `%APPDATA%\TradosAIMonitor\language.txt`

**Sort order of the call list:** .NET settings (`Settings.settings`)

### NLog Configuration

**File:** `NLog.config`

**Variables:**
```xml
<variable name="logDirectory" value="${specialfolder:folder=ApplicationData}/TradosAIMonitor/logs"/>
```

**Targets:**
- File: One for each day, deleted after 7 days
- Console: Debug output (development only)

**Rules:**
- File: Info and above
- Console: Debug and above

### Proxy Server Configuration

**Hardcoded Values:**
- Port: 8888
- Host: 127.0.0.1
- SSL: Only for Trados Studio's calls to the hosts in `Provider.cs`, which are api.openai.com, api.anthropic.com and generativelanguage.googleapis.com

**Not Configurable:** Port and host are fixed to avoid configuration complexity and potential conflicts.

---

## Critical Design Decisions

### 1. Proxy Snapshot/Restore Pattern

**Decision:** Always snapshot proxy state before setting our proxy, restore on exit.

**Rationale:** Corporate environments often have existing proxy configurations (PAC files, proxy servers, bypass lists). Clearing these would break internet connectivity.

**Alternative Rejected:** Simply clearing proxy on exit (Fiddler's original approach).

**Implementation:** `ProxySnapshot.cs` captures the WinINet registry settings, the only ones the application changes.

### 2. Three-Process Architecture

**Decision:** Split into main app + watchdog + cleanup processes.

**Rationale:**
- Main app can crash without orphaning proxy
- Watchdog runs independently to detect crashes/freezes
- Cleanup provides final safety net via RunOnce

**Alternative Rejected:** Single-process with atexit handlers (doesn't survive Task Manager kills).

### 3. Selective SSL Decryption

**Decision:** Only decrypt Trados Studio's calls to the hosts in `Provider.cs`, which are api.openai.com, api.anthropic.com and generativelanguage.googleapis.com, pass through all other traffic.

**Rationale:**
- Avoids certificate trust issues with corporate systems
- Keeps the calls of other programs to the same services out of the database and the costs
- Reduces performance overhead
- Minimises security concerns

**Alternative Rejected:** Decrypt all HTTPS (Fiddler's approach).

### 4. Windows Proxy Caching Limitation

**Decision:** Document requirement to restart Trados Studio rather than attempting runtime proxy injection.

**Rationale:**
- Runtime injection requires hooking WinHTTP/WinINet APIs (complex, fragile)
- Same limitation affects Fiddler, Charles, Burp Suite
- Clear user documentation is simpler than unreliable workarounds

**User Impact:** Studio may have to be restarted after monitoring starts. The application does not say so.

### 5. Heartbeat-Based Crash Detection

**Decision:** 2-second heartbeat file updates, 8-second watchdog timeout.

**Rationale:**
- File system operations are reliable across Windows versions
- No complex IPC required
- Survives application freezes (not just crashes)

**Alternative Rejected:** Named pipes/mutex (more complex, same effectiveness).

### 6. SQLite for Storage

**Decision:** Local SQLite database over cloud storage or text files.

**Rationale:**
- No server infrastructure required
- Fast queries for large datasets
- ACID compliance
- Offline operation
- Excel export for analysis

**Alternative Rejected:** Cloud database (complexity, privacy, costs), CSV files (poor query performance).

### 7. One List of Calls

**Decision:** Calls are kept in one list and are not grouped by project or by run of the application.

**Rationale:** The user marks calls with Reference 1 and Reference 2, and groups them in Excel after exporting.

### 8. 12-Language Localisation from Start

**Decision:** Build complete localisation framework before feature additions.

**Rationale:**
- Retrofitting localisation is 10x more work
- Market includes non-English translation agencies
- Professional appearance requirement

**Languages Chosen:** Major European languages + Asian markets + RTL (Arabic, Hebrew) for comprehensive coverage.

### 9. Explain Feature with the User's Choice of AI

**Decision:** Optional AI-powered explanation of token usage and costs.

**Rationale:**
- Helps users understand why certain calls cost more
- Educational value (prompt engineering insights)
- Optional (doesn't require API key for core functionality)

**The AI:** The user chooses the provider on the Explain page. It is not tied to the provider of the call. Each provider keeps its own key and model. All of them are called through their OpenAI-compatible addresses, so there is one request and one way to read the answer. Anthropic describes its address as intended for tests, but keeps it working. The model suggested at first is a cheaper one (`Provider.ExplainModel`).

**The Prompt:** `ExplainPrompt.cs` has the default and fills in the user's template. The application supplies what an AI would otherwise guess:
- `{provider}` - The provider of the call
- `{thinkingTokens}` - The part of the completion tokens that went on thinking, or "not reported". Anthropic's OpenAI-compatible format does not report it
- `{cost}` - The recorded cost
- `{requestParts}` - The length of each part of the request, in characters
- `{cachingRule}` - How the provider caches prompts. It has no numbers, because the shortest prompt that is cached depends on the model, changes, and is not published for every model. For Anthropic it says whether the request asked for caching
- `{language}` - The language the application is shown in

A button on the Explain page puts the default prompt back.

**Implementation:** User provides own API key, customisable prompt template, uses same token calculation logic. `ExplainTokenUsageAsync` records its own call with `IsExplanation` set, whether or not monitoring is on. The totals include these calls, and the main window shows their number and cost on a line of their own. The list and the details show the model as "Explain: " and its name, and the Excel export has a column for it. An explanation that fails is not recorded. Calls that Explain made in an earlier version are not marked, because they can't be told from Trados Studio's. The template gets the rates the call was charged at. When the call wrote to the cache or used another tier, `ExplainPrompt.Build` adds a sentence that says so.

---

## Appendices

### A. File Paths Summary

| Item | Path |
|------|------|
| Database | `%APPDATA%\TradosAIMonitor\tradosai.db` |
| Logs | `%APPDATA%\TradosAIMonitor\logs\` |
| Language | `%APPDATA%\TradosAIMonitor\language.txt` |
| Certificate | `%APPDATA%\TradosAIMonitor\certificate.dat` |
| Snapshot | `%TEMP%\TradosProxy_Snapshot_{session}.json` |
| Heartbeat | `%TEMP%\TradosProxy_Heartbeat_{session}.txt` |

### B. Registry Keys

**Internet Settings:**
```
HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings
    ProxyEnable (DWORD)
    ProxyServer (STRING)
    ProxyOverride (STRING)
    AutoConfigURL (STRING)
```

**RunOnce (Cleanup):**
```
HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce
    TradosAIMonitor_ClearProxy = "C:\...\ProxyCleanup.exe"
```

### C. Network Ports

| Port | Protocol | Usage |
|------|----------|-------|
| 8888 | HTTP/HTTPS | Local proxy server |

### D. Known Limitations

1. **Proxy Caching:** Requires Trados Studio restart after starting monitor
2. **Certificate Trust:** Monitoring doesn't start until the user lets Windows trust the certificate
3. **UAC Elevation:** Asked for only when a WinHTTP proxy left by version 1.3.2 or earlier has to be cleared
4. **Single Instance:** Only one monitor instance can run at a time (port 8888 conflict)
5. **Three Providers:** Only calls to OpenAI, Anthropic and Google Gemini are recorded

### E. Future Considerations

1. **More Providers:** Azure OpenAI, custom endpoints
2. **Cost Alerts:** Configurable thresholds and notifications
3. **Batch Export:** PDF reports, CSV exports
4. **Usage Analytics:** Trends, models comparison, cost forecasting

---

## Document History

| Version | Date | Author | Changes |
|---------|------|--------|---------|
| 1.0 | 2025-11-18 | multifarious | First version. Later changes are in the Git history |

---

**End of Technical Design Document**
