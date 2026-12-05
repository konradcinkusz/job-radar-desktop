# Portal adapter validation (owner, manual)

> **Important: lawyer first.** Portal terms and database rights must be reviewed by a lawyer before the browser search feature ships (see `docs/legal/PORTAL-TERMS-REVIEW.md`). This guide only covers checking the adapters on pages **you** saved. It does not decide whether any portal may be used.
>
> **The tool never fetches anything.** `kariera-portal-probe` reads HTML files from one folder on your disk. It makes no network calls, opens no browser, and sends nothing anywhere. You are the only one who visits the portals and saves pages.

## What it is for

The browser search adapters (`src/Kariera.Offers/Search`) parse portal result pages. Portals change their markup, so the adapters are provisional until they are checked on real pages (`docs/HUMAN-TODO.md`, section C). This tool runs the same adapters over a few pages you saved and reports:

- how many pages were parsed and how many offers each portal gave,
- how often each field (title, employer, location, pay, link, description) was filled,
- which pages gave zero offers,
- a verdict per portal: does the markup still look like the synthetic fixtures?

It does not store page content, offer text or links in its report.

## Step by step

### 1. Save a few result pages, by hand

For each portal you want to check:

1. In your own browser, sign in only if the portal shows results without signing in. Do not work around captchas, blocks or login walls: if the portal shows one, stop for that portal and note it.
2. Run one ordinary search, for example a common job title in one city, and wait until the result list is fully shown.
3. Save the page: in the browser choose *Save as* and pick **"Webpage, HTML only"** (or the equivalent in your browser). Do not save with extensions or other tools.
4. Name the file **`<portalId>-<anything>.html`**, using one of these portal ids:

   | Portal id | Portal |
   |---|---|
   | `pracuj` | pracuj.pl |
   | `olx` | olx.pl (jobs) |
   | `indeed` | pl.indeed.com |
   | `nofluffjobs` | nofluffjobs.com |
   | `justjoin` | justjoin.it |
   | `gowork` | gowork.pl |

   Examples: `pracuj-1.html`, `pracuj-2.html`, `olx-1.html`. Two or three pages per portal are enough. Use a second page of results if you can (the pagination is part of the test).
5. Put all the files in **one folder** on your computer, for example `Documents\kariera-pages`. Files with any other name are reported as "unknown" and are not judged.

**Before you go on, look at one saved page.** Result pages can show your name, your account, a profile picture or an email address in the header. The tool does not send anything, but you should not share the pages. Keep them on your computer, and delete them when you are done.

### 2. Run the tool

The tool is in `tools/Kariera.PortalProbe`. Build it once (Windows, .NET 10 SDK):

```
dotnet build tools\Kariera.PortalProbe -c Release
```

Run it on your folder (replace `<folder>` with your folder path):

```
dotnet run --project tools\Kariera.PortalProbe -c Release -- "<folder>"
```

For the machine-readable report add `--json`. To add a SHA-256 hash of each page (so you can say which page you mean without sending it) add `--hash`:

```
dotnet run --project tools\Kariera.PortalProbe -c Release -- "<folder>" --json --hash
```

### 3. Read the table

Example output (the numbers are invented, not from a real portal):

```
portal        pages  offers  zero    title     employer     location          pay          url  description  verdict
pracuj            2      18     0      100%         100%         100%          60%         100%          90%  ok
olx               1       0     1        0%           0%           0%           0%           0%           0%  no-offers
```

| Column | Meaning |
|---|---|
| `pages` | saved pages read for this portal |
| `offers` | offers the adapter found on those pages |
| `zero` | pages that gave no offers at all |
| field columns | share of offers where the field was filled |
| `verdict` | `ok`, `drift`, `low-yield` or `no-offers` (below) |

Under the table you get **Reasons** (one line per problem), **Not tested** (portals with no saved page) and **Notes** (file names of unknown and zero-offer pages, for your eyes only: they are not in `--json`).

### 4. Verdicts and thresholds

These thresholds are fixed in code (`tools/Kariera.PortalProbe/ProbeModel.cs`) so that a verdict means the same everywhere. They are **provisional**: they are set from the synthetic fixtures and will be tuned after the first real pages.

| Check | Threshold | Verdict if it fails |
|---|---|---|
| Title and link present | 100 % of offers | `drift` |
| Employer and location present | at least 50 % of offers, only for fields the synthetic fixture of that portal fills | `drift` |
| Pay and description present | at least 10 % of offers, only for fields the fixture fills (pay is often hidden on real portals) | `drift` |
| Pages with zero offers | at most 20 % of saved pages | `low-yield` |
| No offers on any page | — | `no-offers` |

A field counts as expected for a portal only if the synthetic fixture for that portal fills it. So a portal whose real pages never show a field the fixture does not show is not marked for it.

**Exit codes** (useful if you script the check):

| Code | Meaning |
|---|---|
| `0` | every portal you saved pages for is `ok` |
| `1` | at least one portal is not `ok`: read the reasons |
| `2` | usage problem: missing folder, bad arguments, or no `<portalId>-*.html` file |

Unknown names and unreadable files (over 15 MB) do not change the exit code, but they are counted and listed.

### 5. Report back so the adapters can be fixed

Send back, for each portal that is not `ok`:

1. The portal id and the date you saved the pages.
2. The **table** and the **Reasons** lines (copy the text).
3. The `--json` report, if you can. It contains counts, field names, verdicts and hashes only. Check it before sending: it should not contain text from the portal.
4. Anything you saw in the browser: a captcha, a login request, an error page, "no results", a cookie wall, or a page layout that looks different from the portal's normal results page.

**Do not send the saved HTML pages.** They can contain portal content and personal data. Describe the change in words, and say which field moved (for example: "the location is now shown in a second line under the title").

If a portal shows a captcha or blocks the browser (HTTP 403 or 429), stop. Do not try again to get past it. Note it in your report: that portal is not a candidate for automated search.

### 6. What the tool does not tell you

- It does not prove that a portal allows search by a program. That is the lawyer's question.
- Two or three pages per portal are a small sample. `ok` means "the markup still looks like the fixture", not "the adapter is correct on every page".
- Results depend on the search you ran and on the day. Repeat the check after a portal redesign.

## Reference

- Tool: `tools/Kariera.PortalProbe` (tests: `tests/Kariera.PortalProbe.Tests`).
- Adapters being checked: `src/Kariera.Offers/Search/PortalAdapters.cs`.
- Synthetic fixtures used as the baseline: `tests/Kariera.Offers.Tests/Search/Fixtures`. No real portal HTML is stored in the repository.
- Open owner item: `docs/HUMAN-TODO.md`, section C.
