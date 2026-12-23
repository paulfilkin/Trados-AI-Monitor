# Trados AI Monitor - project instructions

A Windows desktop application (WPF, .NET 10) that shows what Trados Studio's AI calls cost.  It runs a local HTTPS proxy, reads the token usage from each response of OpenAI, Anthropic or Google Gemini, works out the cost and stores the call in SQLite.  It exports to Excel.

Read `Docs/Design/TDD_TradosAIMonitor.md` before changing anything structural.  A `CLAUDE.local.md` beside this file, where there is one, adds instructions for this computer.

## Constraints

- The user's own proxy settings must be back in place however the application ends.  A mistake here cuts the user off from the internet.
- Decrypt only Trados Studio's connections to the AI providers' hosts.  Everything else passes through the proxy untouched.
- The database holds the user's prompts and translations.  They stay on the user's computer.

## Repository layout

```
TradosAIMonitor.sln
TradosAIMonitor/        the application
  App.xaml.cs           startup, proxy snapshot, watchdog launch, clean-up on exit
  MainWindow            the call list, statistics, export
  SettingsWindow        the Prices, Explain, Proxy and Updates pages
  UpdateWindow          offers a newer version
  Updates/              UpdateClient: finds, downloads and verifies a newer version
  Data/                 DatabaseManager: SQLite schema, migrations, default prices
  Proxy/                TradosProxyServer: interception and usage parsing
  Services/             proxy snapshot, heartbeat, pricing, Explain, logging
  Resources/            Strings.resx (English) and its translations
  TradosAIMonitor.iss   Inno Setup installer, written to Releases/
Watchdog/               restores the proxy settings if the application dies; the decisions are in ProxyRules
ProxyCleanup/           clears a leftover proxy at the next logon
tests/                  xUnit tests
Docs/Design/            the technical design document
Docs/Help/              the help on multifarious.filkin.com, as the package the site imports
```

`Releases/`, `_to_delete/`, `Docs/Research/`, `Docs/Build_Progress/` and `Docs/help_documentation/` are local only.

## Build

```
dotnet build "TradosAIMonitor.sln" -warnaserror
dotnet test "TradosAIMonitor.sln"
```

- The tests cover the watchdog's decisions, the windows' size and position, recognising a leftover WinHTTP proxy, the address the proxy listens on, the hosts it decrypts, finding the program that made a connection, storing the provider of calls and prices, reading the text and the usage of a call in each of the providers' formats, recording and marking the calls that a provider refused, repairing calls stored with the wrong characters, prices and the calls that have none, the rates of each tier and prompt length, the text Explain sends and the facts it reads from a call, the provider Explain calls and its keys and models, encrypting the keys, removing cleared calls from the file, keeping personal details out of the log, deleting old logs, making, renewing and limiting the certificate, recognising an earlier one, deleting the data on uninstall, finding a newer version and verifying its installer, recording and marking Explain's own calls, the user's own prices and moving the earlier ones, the models the Prices page lists, reading and comparing a fetched price list, the Excel export, the direction and the completeness of each language, and the text of the About window.  Nothing else has tests yet.
- The application's project references `Watchdog` and `ProxyCleanup`, so a build or a publish puts both beside it.
- The version is `<Version>` in `TradosAIMonitor/TradosAIMonitor.csproj` and four lines of `TradosAIMonitor/TradosAIMonitor.iss`.

## Releases

- Releases are made with multifariousRelease, start to finish: it writes the version and the changelog heading, makes and merges the release pull request, builds, signs, publishes to WordPress and GitHub, and tags.  Do none of these by hand.
- New changelog entries go in `Docs/CHANGELOG_TradosAIMonitor.md` under a heading such as `## <next version> - unreleased`.
- Updates are signed with the key `tam-2026-1`.  The public key is in `TradosAIMonitor/Updates/UpdateConfig.cs`.
- An installer for trying out only, which goes in `Releases/`:

```
dotnet publish "TradosAIMonitor/TradosAIMonitor.csproj" -c Release -r win-x64 --self-contained true
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "TradosAIMonitor\TradosAIMonitor.iss"
```

## Working rules for this project

- Text the user sees goes in `Resources/Strings.resx` and every translation.

## Things that will catch you out

- A new window sets `FlowDirection = LanguageManager.FlowDirection` in its constructor, and a message uses `LocalMessageBox.Show`.  Without them Arabic and Hebrew are laid out left to right.
- Starting the application takes a proxy snapshot, and exiting writes it back to the registry.  Start in the window sets the Windows proxy to `127.0.0.1:8888`, which needs no elevation.
- The WinHTTP proxy is a separate setting that Trados Studio's calls do not use.  The application never sets it, and clears it at startup only when an earlier version left it at `127.0.0.1:8888`.
- Windows compares certificate names byte by byte.  A root certificate made with .NET's own `X500DistinguishedName("CN=...")` makes Trados Studio's calls fail, because the proxy library writes the name differently.
- Adding a provider changes the certificate, so Windows asks every user to trust a new one.
- `TradosAIMonitor.iss` repeats the mutex name and the `/RELAUNCH` switch in `App.xaml.cs`, and the switches in `UninstallCleanup.cs`.
- The form of the signed text in `UpdateRelease.cs` and the product name in `UpdateConfig.cs` belong to the publishing tool. A change here alone makes every update fail.
- The application's data is in `%APPDATA%\TradosAIMonitor`, shared by a development build and an installed copy.
- A helper that is not a single file needs its `.dll` and `.runtimeconfig.json` beside its `.exe`.  Without them it fails to start and nothing in the application says so.
- The watchdog keeps running for a moment after a normal exit, when the snapshot file has gone.  It must change nothing then: the proxy it sees is the user's own.
- The proxy address `127.0.0.1:8888` is written separately in several places in the application, `Watchdog/ProxyRules.cs` and `ProxyCleanup/Program.cs`.
- `Resources/Strings.Designer.cs` is generated by Visual Studio.  `dotnet build` does not update it.
