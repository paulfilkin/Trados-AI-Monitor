# Trados AI Monitor changelog

## 2.0.0 - 23 December 2026

### Before you update from 1.3.2

- Install this version by hand.  Later versions update from inside the application.
- The first time you start monitoring, Windows asks two questions.  Choose Yes to both.
  1. Whether to install a certificate named "Trados AI Monitor".  Monitoring doesn't start without it.
  2. Whether to delete "Titanium Root Certificate Authority", the certificate of the earlier version.  Windows shows a
     warning sign here and No as the default.  After No, monitoring still works.
- The first start updates the database.  Your recorded calls, prices and key are kept, but an earlier version can't open
  the database afterwards.  A price of zero that you entered is not kept.
- The Excel export has new columns, so a spreadsheet that refers to its columns by letter needs adjusting.

### Providers

- Calls to Anthropic's Claude models are recorded, in Anthropic's own format and in its OpenAI-compatible one.
- Calls to Google Gemini are recorded, through its OpenAI-compatible address.
- Calls to OpenAI's Responses API are recorded, as well as chat completions.
- Streamed responses are recorded when they report their usage, and so are calls whose content is in parts.
- Only Trados Studio's calls are recorded.  The connections of other programs pass through untouched, even to the same
  providers.
- A call that the provider refused, or failed to answer, is shown as refused with the provider's reason.  It was shown as
  a free call and lowered the average cost.

### Prices and costs

- A call is priced at the rates for its service tier, the length of its prompt and the tokens written to the cache.  It
  was always priced at the standard rate for short prompts.
- A call whose price isn't known shows "No price" instead of $0.0000.  It gets its cost when you enter a price.
- Prices are installed for the current models of OpenAI, Anthropic and Google.
- Fetch Prices downloads a current price list when you click it, and shows what would change before you accept it.
- The Prices page lists the models you use, those without a price first, and a search finds the rest.
- Your own prices are kept apart from the price list.  They win over it, and an update doesn't change them.

### Explain

- You choose the AI that explains: OpenAI, Anthropic or Google Gemini.  Each has its own key and model.
- An explanation is recorded with its tokens and cost, and the totals show what explaining has cost.
- The default prompt is new.  It uses the facts of the call and the caching rules of its provider, and asks for the answer
  in the language of the application.  A prompt that you edited is kept, and a button restores the default.
- Explain waits up to 120 seconds for an answer instead of 60.

### Updates

- The application looks for a newer version when it starts, shows what is new, and installs it when you choose to.  The
  Updates page in Settings turns this off or checks at once.
- An update is installed only when its signature shows that it is genuine.
- The check sends the name and the version of the application, and nothing about you or your work.

### Privacy and security

- The keys for Explain are encrypted for your Windows account.
- Clearing the calls removes their texts from the file.  They stayed in it before.
- The certificate is yours alone, is encrypted, and works only for the addresses of the AI providers.  Windows refuses
  anything it signs for another site.
- The proxy accepts connections from this computer only.
- Only the exact addresses of the AI providers are decrypted.
- The log no longer has parts of keys, the texts of calls, references, the addresses of other sites or the name of your
  user folder.  Logs older than seven days are deleted.

### Proxy settings

- If the application stops unexpectedly, your own proxy settings are restored.  The program that does this didn't start
  before.
- Monitoring no longer changes the WinHTTP proxy, so it needs no administrator rights.  A setting that an earlier version
  left behind is cleared.
- When port 8888 is in use, or your proxy settings can't be set or restored, a message says so.
- Monitoring starts only when Windows accepts the certificate, so Trados Studio's calls don't fail.

### The window and the export

- The main window opens whole on the monitor with the mouse pointer, and shows the cost column.
- Settings opens at its normal size on a monitor with less scaling than the main one.  It was far too large there.
- After a restart the list shows the latest 100 calls instead of the first 100.
- Accented and other special characters are shown correctly.  Calls already recorded are repaired.
- The Excel export has the service tier, the cached and cache-write tokens, a mark for explanations and the reason for a
  refusal.
- A request or response that is too long for an Excel cell is cut, with a note.  It stopped the export before.
- The About window links to the help and to support.

### Languages

- Arabic and Hebrew are laid out from right to left.
- The text that was still in English is translated into every language.
- Chinese is recognised as the language of the computer, and is shown as the current language.

### Licence and installation

- The application is free, under the MIT licence.  It needs no key, and a saved one is deleted.
- Uninstalling asks whether to delete your calls, prices, settings, keys and logs, and removes the certificate.  It also
  clears a proxy setting that was left behind.
- The installer and the uninstaller ask you to close the application if it is running.

### Internal

- The application, the watchdog and the clean-up program run on .NET 10.
- The source is on GitHub in the standard layout, with a build, tests and code scanning for each change.
- ClosedXML, Microsoft.Data.Sqlite, NLog and Titanium.Web.Proxy are updated.  Sodium.Core, System.Text.Json,
  Hardcodet.NotifyIcon.Wpf and NLog.Extensions.Logging are removed.
- Unused code and texts are removed.
- The design document describes the application as it is.
