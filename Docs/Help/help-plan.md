# Help plan: Trados AI Monitor 2.0.0

The plan for the help on multifarious.filkin.com, for issue 100.  Agreed on 23 December 2026.  The articles were imported and published on the same day.

- **Documented build:** 2.0.0, commit `0fd930c`.
- **Starting point:** the export of 23 December 2026, 13:15 UTC.  9 articles, 3 pictures, no sections.
- **Application slug:** `trados-ai-monitor`.  It doesn't change.

## 1. Review of the articles

| Article | Verdict | Why, and what happens |
|---|---|---|
| `overview` | Rewrite | Covers OpenAI only, in sales wording.  Becomes the introduction, with the features linked to their articles. |
| `the-problem-it-solves` | Remove | Sales text.  It says that projects can be tracked, which the application doesn't do.  `overview` covers what is left. |
| `how-it-works` | Rewrite | Covers OpenAI only.  Nothing about the certificate, which programs are recorded, or how the proxy settings are restored. |
| `key-features` | Remove | Lists a system tray mode, project analytics and automatic pricing updates, which don't exist.  `overview` covers the real features. |
| `technical-details` | Remove | Describes licensing, a purchase, a ZIP, .NET 8.0 and .NET Framework.  `installing` replaces it. |
| `quick-start-guidance` | Rewrite | Says that monitoring needs administrator rights and sets WinHTTP.  Nothing about the certificate.  Its advice on restarting Trados Studio is decision 1 below. |
| `troubleshooting-diagnostics` | Rewrite | Describes files instead of problems.  The `archive` folder, the licence checks and WinHTTP in the snapshot are gone.  The files move to `data-locations`. |
| `session-id` | Remove | Internal detail that a reader can't act on.  It also suggests running several copies, which can't both monitor. |
| `automatic-cleanup` | Remove | `how-it-works` covers what happens after a crash, and `data-locations` the files. |

The changed articles are older HTML, so each is converted to blocks.  None of the nine has an excerpt.

**Deleted by hand on the site after the import:** `the-problem-it-solves`, `key-features`, `technical-details`, `session-id`, `automatic-cleanup`.

## 2. Review of the pictures

| Picture | Verdict | Why |
|---|---|---|
| `tradosAImonitor_main-scaled.png` | Remove | The window of 1.3.x: OpenAI in the subtitle, no cache write or service tier.  It shows a real request and response. |
| `tradosAImonitor_settings-scaled.png` | Remove | A settings window that no longer exists. |
| `tradosAImonitor_explain.png` | Remove | The answer of the old prompt, with Markdown signs in it. |

All three are on `key-features`, which is removed.  Their alt text is broken: quotation marks inside it ended it early.  The new pictures get new names (section 4).

## 3. The articles

Ten articles and no sections, in sidebar order.

| Order | Title | Slug | Excerpt | Pictures |
|---|---|---|---|---|
| 1 | What Trados AI Monitor is | `overview` | What it records, which AI providers it covers, and what it needs. | `overview-01` |
| 2 | Installing and updating | `installing` (new) | Requirements, installing, moving from version 1.3.2, automatic updates, and uninstalling. | None |
| 3 | Monitoring your first calls | `quick-start-guidance` | Starting to monitor, the certificate that Windows asks about, and checking that calls are recorded. | None |
| 4 | A tour of the window | `the-window` (new) | The totals, the list of calls, the call details, references, and the language. | `the-window-01` |
| 5 | Prices and costs | `prices` (new) | How a cost is worked out, calls with no price, fetching prices, and entering your own. | `prices-01`, `prices-02` |
| 6 | Explaining a call | `explain` (new) | Choosing the AI that explains, its key and prompt, what is sent, and what it costs. | `explain-01`, `explain-02` |
| 7 | Exporting and clearing calls | `export-and-clear` (new) | The columns of the Excel file, and deleting every recorded call. | None |
| 8 | How it works | `how-it-works` | The proxy, the certificate, which calls are recorded, and how your proxy settings are restored. | None |
| 9 | Where your data is kept | `data-locations` (new) | The database, keys, certificate and logs, and what leaves your computer. | None |
| 10 | Common problems | `troubleshooting-diagnostics` | Calls that don't appear, missing prices, refused calls, a port in use, and proxy problems. | None |

Each file is `articles/<slug>.html`.

### What each article covers

1. **What Trados AI Monitor is.**  Tokens and costs of Trados Studio's calls to OpenAI, Anthropic and Google Gemini.  The features, each linked.  Free, under the MIT licence.  12 languages.
2. **Installing and updating.**  The SmartScreen warning, because the installer isn't signed.  No administrator rights.  What people who come from 1.3.2 must know: the two certificate questions, the database that an earlier version can't open, the new Excel columns, and one possible request for administrator rights to clear an old WinHTTP proxy.  The Updates page.  What uninstalling asks and removes.
3. **Monitoring your first calls.**  **Start Monitoring**, the certificate question, translating a segment, reading the result, **Stop Monitoring**.
4. **A tour of the window.**  The totals and the three lines that can appear under them.  The list shows the latest 100 calls; the totals and the export cover all of them.  Editing **Ref 1** and **Ref 2**.  Sorting and the full-screen button.  The call details.
5. **Prices and costs.**  Input, cached input, cache write and output.  Service tiers and long prompts.  **No price**.  The Prices page, **Fetch Prices** and its source, your own price and what it leaves out.  Costs already recorded don't change.
6. **Explaining a call.**  Each provider has its own key and model.  The first 500 characters of the request and the response are sent.  The placeholders.  An explanation is recorded as a call and costs money.
7. **Exporting and clearing calls.**  A table of the 15 columns.  Long texts are cut.  **Reset** can't be undone.
8. **How it works.**  Only Trados Studio's connections to three addresses are decrypted.  What isn't recorded.  The certificate's limits.  The watchdog and the clean-up at the next logon, which clears a company proxy instead of restoring it.  The Proxy page.  The limits of the application.
9. **Where your data is kept.**  A table of files.  Keys encrypted for the Windows account.  Logs deleted after 7 days, and what they leave out.  What is sent, to whom and when.
10. **Common problems.**  One heading for each problem, as the reader would describe it.

No article quotes a price, because prices change.

## 4. The shot list

Names start with `trados-ai-monitor-`.  Every picture uses a database made for the purpose, with invented calls.

| File | Article | State | Crop | Alt text |
|---|---|---|---|---|
| `overview-01.png` | `overview` | Main window, monitoring on, 8 calls to all three providers, one selected | Whole window | The main window with monitoring running.  The totals are at the top, the list of calls is on the left, and the details of the selected call are on the right. |
| `the-window-01.png` | `the-window` | A refused call, selected, an explanation and a call with no price | Everything below the monitoring controls | The totals, with lines below them for the calls that Explain made, calls with no price and refused calls.  In the list below, a refused call is selected, and its details show the reason. |
| `prices-01.png` | `prices` | Prices page, a model selected, **Extra Rates** open | Whole window | The Prices page with a model selected.  Below the list are its input, cached input and output prices, and a table of its extra rates. |
| `prices-02.png` | `prices` | **Price Changes** with two invented models | Whole window | The Price Changes window.  Each row has a model, a rate, its current prices and its new prices. |
| `explain-01.png` | `explain` | Explain page, no key entered, the default prompt | Whole window | The Explain page, with the AI provider, the API key, the explanation model and the prompt template. |
| `explain-02.png` | `explain` | An invented explanation in the form the default prompt asks for | Whole window | An explanation under four headings: what the call did, where the tokens went, what it cost, and what would lower the cost.  The tokens and the cost of the explanation are at the top. |

- **How they are made:** a small program draws the windows without starting the application, so no proxy setting is touched.  The pictures have no Windows title bar.
- **Size:** each window at its default width, 1000 for the main one, drawn at twice the resolution.  Three have another height, to show all of the content or leave out empty space.  That is easier to read in a 700-pixel column than the 1280 x 800 in the guide.
- **Look:** English, light.
- `prices-01` and `prices-02` show prices.  The article says that they are examples.
- The questions that Windows asks about the certificate are described in words, not shown.

## 5. Addresses that must not change

| Where | Opens |
|---|---|
| The About window | `/docs/trados-ai-monitor/overview/` |

It has no heading anchor.  The application has no other links into the help.

## 6. Decisions

Agreed on 23 December 2026, and recorded on issue 100.

1. **Restarting Trados Studio.**  The help says to restart it only if its calls don't appear.  Still to test: whether monitoring works when it starts after Studio has already made an AI call.  If it does, `quick-start-guidance` and `troubleshooting-diagnostics` need a small change, and so does the design document.
2. **The removed articles** are deleted on the site, and their addresses stop working.
3. **The pictures** have no title bar.

## 7. Not checked

- In real use: a refused call, an explanation by Gemini, an automatic update, a call in another service tier, and the questions Windows asks when someone moves from 1.3.2.  The articles follow the code and the changelog.
- Monitoring on a network with a company proxy.  The code doesn't pass connections on to one, and `how-it-works` says so.
- The answers about Trados Studio in `troubleshooting-diagnostics` (more calls than segments, **Enable LookAhead**, tokens of a short segment) come from the project's own notes of 22 December 2026.  They weren't tested again.
- The oldest versions of Windows and Trados Studio that work.  The help names none, only 64-bit Windows.

## 8. Also in this branch

- `CLAUDE.md`: `Docs/Help/` in the repository layout, and `Docs/help_documentation/` in the local-only folders.
