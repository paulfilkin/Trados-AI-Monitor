<p align="center">
  <img src="TradosAIMonitor/TradosAIMonitor.png" width="256" alt="The Trados AI Monitor icon: a green pulse line across a blue clock face">
</p>

<h1 align="center">Trados AI Monitor</h1>

<p align="center">
  <strong>See what Trados Studio's AI calls cost.</strong>
</p>

<p align="center">
  A free Windows desktop app that records Trados Studio's calls to OpenAI, Anthropic and Google Gemini,<br>
  with the tokens, the cost, and the full request and response of each.
</p>

<p align="center">
  <a href="https://github.com/paulfilkin/Trados-AI-Monitor/releases/latest">Download</a> ·
  <a href="https://multifarious.filkin.com/docs/trados-ai-monitor/overview/">Help</a> ·
  <a href="Docs/CHANGELOG_TradosAIMonitor.md">Changelog</a> ·
  <a href="Docs/Design/TDD_TradosAIMonitor.md">Design</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

## Why

When you translate with AI in Trados Studio and your own API key, the provider charges you for every call.  A call carries more than your segment: the instructions to the model go with it each time, and many models also charge for thinking that you never see.

Trados AI Monitor shows each call as it happens, with what was sent, what came back and what it cost.  You keep working in Trados Studio as usual, and can add up the cost of a job afterwards.

<p align="center">
  <img src="Docs/Help/images/trados-ai-monitor-overview-01.png" alt="The main window with monitoring running. The totals are at the top, the list of calls is on the left, and the details of the selected call are on the right.">
</p>

*The calls in the pictures are invented, and the prices are examples.*

## What it does

- **Cost of each call.**  The list and the totals update as you translate.  Each call shows its prompt, cached, cache write and completion tokens, and its service tier.
- **Full request and response.**  See exactly what was sent, including the instructions around your segment, and what came back.
- **Prices.**  Prices for the providers' current models are included.  Fetch newer ones with a click, or enter your own.  Service tiers, long prompts and cached tokens have their own rates.
- **Refused calls.**  A call that the provider turned down is marked, with the reason.
- **References.**  Two columns for a job number, a client or anything else.
- **Excel export.**  All recorded calls, with their references, so you can add up the cost of a job.
- **Explain.**  An AI of your choice explains why a call used the tokens it did, and what would lower the cost.  This uses your own API key, and the provider charges you for it.
- **12 languages.**  Arabic, Chinese (simplified), English, French, German, Hebrew, Italian, Japanese, Korean, Portuguese, Spanish and Ukrainian.

<p align="center">
  <img src="Docs/Help/images/trados-ai-monitor-prices-01.png" alt="The Prices page with a model selected. Below the list are its input, cached input and output prices, and a table of its extra rates.">
</p>

## How it works

While monitoring is on, the program runs a proxy on your computer at `127.0.0.1:8888` and points the Windows proxy setting at it.  It decrypts only Trados Studio's connections to these addresses:

| Provider | Address |
|---|---|
| OpenAI | `api.openai.com` |
| Anthropic | `api.anthropic.com` |
| Google Gemini | `generativelanguage.googleapis.com`, through its OpenAI-compatible interface |

Everything else passes through untouched, including calls that other programs make to the same providers.

- **The certificate.**  To read encrypted calls, the program makes a certificate, and Windows asks you to accept it.  It belongs to your Windows account and works only for the three addresses.
- **Your proxy settings.**  They are put back when you stop monitoring or close the program.  If it crashes, a second small program puts them back.  After a power cut, the leftover setting is cleared the next time you sign in.

Calls to other services, such as Azure OpenAI or a model on your own computer, aren't recorded.  [How it works](https://multifarious.filkin.com/docs/trados-ai-monitor/how-it-works/) in the help has the details and the limitations.

## Privacy

- The recorded calls contain your prompts and translations.  They are stored in a database on your computer.
- The program sends part of a call to a provider only when you ask for an explanation of it: the figures, and the first 500 characters of the request and of the response.
- Your API keys for Explain are encrypted for your Windows account.  The program doesn't need the key that Trados Studio uses.
- The update check sends the program's name and version, and nothing about you or your work.  You can turn it off.

[Where your data is kept](https://multifarious.filkin.com/docs/trados-ai-monitor/data-locations/) lists every file and everything that is sent.

## Download

1. Open the [latest release](https://github.com/paulfilkin/Trados-AI-Monitor/releases/latest).
2. Under **Assets**, download `TradosAIMonitorSetup-<version>.exe`.
3. Run it.  It installs for your Windows account, without administrator rights, and includes everything it needs.
4. Start Trados AI Monitor, choose **Start Monitoring**, and accept the certificate.

The installer isn't code-signed, so Windows may show a SmartScreen warning.  Choose **More info**, then **Run anyway**.

After that, the program tells you when there is a newer version.  It checks the publisher's signature before it installs one.  [Monitoring your first calls](https://multifarious.filkin.com/docs/trados-ai-monitor/quick-start-guidance/) takes you through the first use.

## Requirements

- 64-bit Windows.
- Trados Studio, set up to translate with OpenAI, Anthropic or Google Gemini.
- To build: the [.NET 10 SDK](https://dotnet.microsoft.com/download).

## Building from source

```
git clone https://github.com/paulfilkin/Trados-AI-Monitor.git
cd Trados-AI-Monitor
dotnet build TradosAIMonitor.sln
dotnet test TradosAIMonitor.sln
dotnet run --project TradosAIMonitor
```

A development build uses the same data folder as an installed copy, `%APPDATA%\TradosAIMonitor`, and changes the same Windows proxy setting.

To build the installer, publish a self-contained build and compile it with [Inno Setup 6](https://jrsoftware.org/isinfo.php).  It's written to `Releases\`.

```
dotnet publish TradosAIMonitor/TradosAIMonitor.csproj -c Release -r win-x64 --self-contained true
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" TradosAIMonitor\TradosAIMonitor.iss
```

## Documentation

- [Help](https://multifarious.filkin.com/docs/trados-ai-monitor/overview/): how to use the program, from installing to common problems.
- [Design document](Docs/Design/TDD_TradosAIMonitor.md): how it's built, and why.
- [Changelog](Docs/CHANGELOG_TradosAIMonitor.md).

## Contributing

Bug reports, ideas and pull requests are welcome.  [CONTRIBUTING.md](CONTRIBUTING.md) says how the project works.  Leave prompts, translations and API keys out of issues and screenshots.

## Licence

Released under the [MIT licence](LICENSE).  Copyright © 2026 multifarious.

Trados AI Monitor isn't an RWS product.  Trados Studio, OpenAI, Anthropic and Google Gemini are trademarks of their owners.
