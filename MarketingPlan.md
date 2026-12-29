# Marketing plan: giving Columnwright away

Revised 24 December 2026. Budget: $0. The dates and targets are proposals, not forecasts.

## The short version

Lead with two things: **pull data into a table from a file or web address**, and **get help from the AI you already use, with no API key**. Spreadsheet-style formulas support that story. First try Grist, to confirm the difference is worth shipping.

## 0. Decide whether to launch: try Grist

[Grist](https://github.com/gristlabs/grist-core) is free, open source and much more mature: column formulas in Python, documents saved as SQLite, and a [desktop app](https://github.com/gristlabs/grist-desktop/releases). Spend an hour on one real task in each:

1. Pull data from a web address, reshape it, then pull it again tomorrow.
2. Ask an AI for a change across several tables, without an API key.
3. Write a running total for each group.

**Go on** if Columnwright is clearly easier at 1 and 2. **Stop** if Grist does them comfortably: use it instead.

What has been read about Grist, not tried: it can [import from a URL](https://support.getgrist.com/imports/) and update matching rows, but no saved, repeatable source was found. Its hosted [AI Assistant](https://support.getgrist.com/assistant/) has a limited credit allowance; self-hosted installs need a key or your own model. AI in the desktop app was not checked, and no copy-and-paste round trip was searched for.

## 1. Who it is for

**People who regularly fetch or re-import data and want it tidy in a table**, without writing a script or setting up an API key. For example: small-business owners, bookkeepers, analysts and hobbyists working with bank or shop exports and public data.

They already have access to ChatGPT, Claude, Gemini or Copilot in a browser.

Not for: editing an existing application's database, Mac or Linux users, teams editing together, or people who need elaborate charts (there are column, bar, line and scatter) or `.xlsx` round-trips (it reads `.xlsx`, but writes CSV). Say so on the download page.

## 2. Message

**One line:** Pull your data into a table, and let the AI you already use do the fiddly part.

**Three proofs**, each a short animated clip:

1. **Pull it in.** Give a file or web address, then pull again whenever you like. Rows update by key, and your own columns stay. A pull that would newly break a validation changes nothing.
2. **Use your own AI.** Copy Prompt, paste into any assistant, paste the reply back. For workbook changes, review before applying. No API key.
3. **Formulas that read like sentences.** `=Qty * [Unit price]`, `=RUNNING_SUM(Amount BY Region)`.

**Supporting points:** free, no account, a native Windows app, data in a SQLite file, and a built-in free AI for quick requests.

**Say plainly on the page:**

- Pulls happen when you ask. There is no schedule.
- What you paste goes to your assistant, and a workbook prompt includes your data.
- Large workbooks may be too big for some assistants.
- The built-in AI service may log what you send, so don't use it for personal or confidential data. It may change or stop.
- Columnwright is not a database editor.

## 3. Fix these before anyone sees it

| Item | Why it matters | What to do |
|---|---|---|
| **The name** | The old name, "Exceler", read as "Excel-er", and Microsoft's [trademark guidelines](https://www.microsoft.com/legal/intellectualproperty/trademarks) say not to use its brand in product names. | Decided on 26 December 2026: **Columnwright**. No identical name was found that day in the USPTO search, in the Microsoft Store or on GitHub. No domain: the budget is $0, and GitHub Pages is free. Search for similar names before a public launch. |
| **Deleted tables come back** | New users will read it as a bug. | Drop removed tables on Save. |
| **No licence file** | Without one nobody may legally reuse the code, and free open-source signing is closed to you. | Add `LICENSE`. MIT is the simple choice if you don't mind commercial reuse. |
| **Built-in AI terms** | It ships as the default, and a launch adds many users at once. | Confirm [Kilo's terms](https://kilo.ai/terms) allow this, including the age requirement. Publish a one-page privacy policy. |
| **Copy Prompt round trip** | It is now the headline, so it has to work. | Test it in ChatGPT, Claude, Gemini and Copilot, on free plans, with small and large workbooks. |
| **Pull examples** | An example that needs a key brings back the friction. | Ship two or three that need none, such as the BLS CPI source in the User Guide, a bank CSV and a public JSON feed. Check each still works. |

Already done: Columnwright warns when it opens a database it did not create and offers "Save a Copy".

## 4. Where to publish it

| Channel | Notes (all free) |
|---|---|
| **Microsoft Store (MSIX)** | Do this first. Microsoft [signs Store MSIX packages](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options), which avoids the "unknown publisher" warning. |
| **GitHub Releases** | A single self-contained `.exe`, so nobody installs .NET. Unsigned at first: say so and publish a checksum. |
| **winget** | Submitted as a [pull request](https://learn.microsoft.com/windows/package-manager/package/repository). |
| **SignPath Foundation** | Signs the GitHub build. [Conditions](https://signpath.org/terms) include an open-source licence, an existing release and some verifiable reputation. Apply after launch. |
| **GitHub Pages** | One page: the line, three clips, download buttons, user guide, privacy policy. |

## 5. Launch

**January 2027: decide and prepare.** Try Grist. If going on, clear section 3, package, write the page and record the clips.

**Early February: quiet release.** Watch 5 to 10 people try to pull their own data with their own AI. Note where they stop.

**Late February: public launch**, one channel every few days so you can answer replies:

1. **Show HN** ([rules](https://news.ycombinator.com/showhn.html)). No signup, and don't ask for upvotes.
2. **Reddit:** r/excel, r/software, r/dotnet. Check each one's self-promotion rule first.
3. **Listings:** AlternativeTo (list it as an alternative to Grist too), Softpedia, MajorGeeks.

**Draft Show HN post**

> **Show HN: Columnwright – pull data into tables and use any AI to reshape it, no API key (Windows)**
>
> Columnwright is a free Windows app where each table can remember a file or web address to pull from. To turn JSON or XML into rows you need a query: it writes a prompt, you paste it into whatever assistant you use, and paste the answer back. There is also a built-in free model service, which may log requests. Tables are saved in a SQLite file and have spreadsheet-style formulas. Its charts are basic, and it has no scheduled pulls. I'd like to hear where it confuses you.

Add a first sentence with your own real reason for building it.

## 6. After launch

One useful post every two weeks, each ending in a sample file:

- Keeping a CPI table up to date
- A household budget from bank CSVs
- Turning a JSON feed into a table with your own AI
- Stock tracking with validations

Answer every issue within a few days for the first three months.

## 7. Measuring it

No telemetry. Use Store installs, GitHub download counts and stars, and issues.

| By end of May 2027 | Target (a guess) |
|---|---|
| Downloads and installs | 1,000 |
| GitHub stars | 100 |
| Issues or comments from strangers | 20 |

The third matters most. If people mention pulls or Copy Prompt, the message is right. If it stays near zero, talk to a few users before promoting further.

## Not checked

- Grist has not been run.
- Columnwright's pull and AI features are described from its User Guide, not tested for this plan.
- Only identical names have been searched for, not similar-sounding ones.
- This is not legal advice.
