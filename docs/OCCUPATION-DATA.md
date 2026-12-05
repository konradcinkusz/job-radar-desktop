# Occupation data: importing real packs

Kariera ships a **synthetic** occupation pack (`src/Kariera.Profile/Resources/directions.occupations.json`, source tagged `synthetic`). It is for development and demos only. This document describes how the owner replaces it with a **real pack built on the owner's computer**, from data the owner is allowed to use.

**Nothing licensed is in this repository.** No ESCO, KZiS, Barometr or BUR data is bundled, copied or fixtured. The converters read files the owner downloads. Built packs are kept outside the repository (see "Rules" below).

> **TO-VERIFY: every licence statement below is an open question for the owner and the lawyer.** This document does not say what any licence allows. Check each source's terms yourself and write what you verified into `--licence-note`. Until then, record `TO-VERIFY` there. Plan item C-00.09 and `docs/HUMAN-TODO.md` section E block real use.

## 1. Where the data comes from (owner to check)

| Source | What it gives | Licence terms |
|---|---|---|
| ESCO (European Commission) downloads: occupations, skills, occupation-skill relations, Polish labels | Occupation and skill vocabulary, essential skills per occupation | TO-VERIFY: read the ESCO download page and its reuse conditions |
| KZiS (Klasyfikacja zawodów i specjalności, GUS/Ministry) | Polish occupation classification, codes and names | TO-VERIFY: check the publisher's terms for reuse |
| Barometr zawodów (Ministry of Family, Labour and Social Policy, public employment service) | Demand and outlook per occupation (the demand note) | TO-VERIFY: check the publication's terms and attribution |
| BUR (Baza Usług Rozwojowych) | Training offers, for the training list | TO-VERIFY: check the register's terms; offers change, so `retrievedOn` matters |
| Urzędy pracy (public employment service) | Support items and their legal basis (`provisionRef`) | TO-VERIFY: cite the legal act exactly once checked |

Do not treat a row in this table as a licence grant. Each `source` string you write must name the real publication, and each `licence` note must say what you verified and when.

## 2. Build a pack

The tool is `tools/Kariera.OccupationTool` (`kariera-occupations`). It refuses to run without `--licence-note`, because that note is stored in **every entry** of the pack. It never touches the network.

```bash
dotnet run --project tools/Kariera.OccupationTool -- build \
  --esco-dir  /path/to/esco-csv \
  --demand    /path/to/demand.csv \
  --permits   /path/to/permits.csv \
  --trainings /path/to/trainings.csv \
  --support   /path/to/support.csv \
  --licence-note "ESCO: <licence you verified>; Barometr: <...>; TO-VERIFY where unchecked" \
  --retrieved-on 2026-12-01 \
  --source "Local build: ESCO pl export, Barometr extract, BUR extract" \
  --version "2026-12-local-1" \
  --out /path/to/pack-folder
```

Only `--esco-dir`, `--licence-note`, `--retrieved-on` and `--out` are required. The optional tables can be left out (occupations then get the no-data note, and no permits or training or support items are offered).

Check a pack folder at any time:

```bash
dotnet run --project tools/Kariera.OccupationTool -- validate --pack /path/to/pack-folder
```

Exit codes: `0` done, `1` refused (bad input, or an invalid pack; nothing is written), `2` usage error.

## 3. Install a pack

1. Keep the pack folder outside the repository and outside any shared folder, for example `C:\Users\<you>\Kariera\pack`.
2. Set the configuration key `Kariera:Occupations:PackPath` to that folder (the folder that contains `pack.json`). The key is read at app start; see `docs/RUNNING.md` for where the host reads its configuration.

   **Status:** the selector (`OccupationCatalogSelector`) is ready and tested. Wiring it into the host composition root is an integration step for the director; until that is merged, the app keeps using the embedded pack.
3. Start the app. If the pack is accepted, nothing else is shown. If it is rejected, the app logs one line per issue, beginning with a stable code (section 5), and **uses the embedded synthetic pack instead**. The app never starts without occupation data.

An empty `PackPath` means the embedded synthetic pack, as before.

## 4. Pack schema (version 1)

The file is `pack.json`, UTF-8, at most 8 MB. Property names are camelCase. Every entry carries its own provenance:

- `source` - the publication the entry came from (text).
- `licence` - the licence note stored by the tool (text; `TO-VERIFY` where unchecked).
- `retrievedOn` - the date the data was taken, `yyyy-MM-dd`.
- `provisionRef` - support entries only: the legal reference, or a `TO-VERIFY` marker. Mandatory for support entries.

```json
{
  "schemaVersion": 1,
  "version": "2026-12-local-1",
  "source": "Local build: ...",
  "licence": "ESCO: ...; TO-VERIFY where unchecked",
  "retrievedOn": "2026-12-01",
  "skills":   [ { "id": "esco_...", "name": "...", "synonyms": ["..."], "source": "...", "licence": "...", "retrievedOn": "..." } ],
  "permits":  [ { "id": "...", "name": "...", "synonyms": ["..."], "source": "...", "licence": "...", "retrievedOn": "..." } ],
  "occupations": [
    {
      "id": "esco_...", "title": "...",
      "skills": ["esco_..."],
      "permits": ["..."],
      "related": ["esco_..."],
      "demand": { "note": "...", "source": "...", "licence": "...", "retrievedOn": "..." },
      "source": "...", "licence": "...", "retrievedOn": "..."
    }
  ],
  "trainings": [ { "id": "...", "name": "...", "covers": ["skill or permit id"], "source": "...", "licence": "...", "retrievedOn": "..." } ],
  "support":   [ { "id": "...", "name": "...", "description": "...", "provisionRef": "...", "source": "...", "licence": "...", "retrievedOn": "..." } ]
}
```

Rules the validator enforces (section 5):

- ids use letters, digits, `_` and `-` (1-100 characters) and are unique across skills, permits, occupations, trainings and support;
- every reference (`skills`, `permits`, `related`, `covers`) names an id in the pack;
- an occupation has at least one skill and a `demand` block with a note, a source, a licence and a date;
- every entry has `source`, `licence` and `retrievedOn`; support entries also have `provisionRef`;
- `schemaVersion` must be `1`.

Occupations without a demand row get a marked no-data note, the Polish text in `directions.import.pl.json` (source: "brak danych"). That is deliberate: the app shows that no demand data exists instead of inventing one.

## 5. Validation codes

The first word of every refusal is a stable code. The app logs it; the tool prints it.

| Code | Meaning |
|---|---|
| `OCC-001` | `pack.json` not found in the folder |
| `OCC-002` | unreadable, larger than 8 MB, or not JSON |
| `OCC-003` | unsupported `schemaVersion` |
| `OCC-004` | required field missing or malformed (id, name, title, note, date) |
| `OCC-005` | duplicate id |
| `OCC-006` | dangling reference (skill, permit, related occupation, covered id) |
| `OCC-007` | `source`, `licence` or `retrievedOn` missing |
| `OCC-008` | support entry without `provisionRef` |
| `OCC-009` | no skills or no occupations, or an occupation without skills |
| `OCC-010` | occupation without a `demand` block |

Converter refusals (the tool stops, nothing is written) use `IMP-001` to `IMP-009`: header and column problems, row shape, unclosed quotes, unknown references in a table, duplicate rows, empty required values, a missing licence note, and a bad date.

## 6. Input tables

All inputs are UTF-8 (a byte-order mark is accepted). The delimiter is a comma or a semicolon, detected from the header line. Quoted fields may contain commas and line breaks. Lists inside one cell are separated by `|` (a line break also works in `altLabels`). Blank rows are skipped; rows with the wrong number of fields are refused.

### 6.1 ESCO exports (TO-VERIFY against the current download)

The converter assumes these file names and columns. **They are assumptions; check them against the ESCO download you actually have before you rely on the output.**

| File (assumed name) | Columns used | Notes |
|---|---|---|
| `occupations_pl.csv` | `conceptUri`, `preferredLabel` | Polish labels; ids are derived from the URI |
| `skills_pl.csv` | `conceptUri`, `preferredLabel`, `altLabels` | `altLabels` become synonyms, together with the preferred label |
| `occupationSkillRelations.csv` | `occupationUri`, `relationType`, `skillUri` | Only `relationType` = `essential` counts as a required skill |

Ids: `esco_` plus the last segment of the ESCO URI. Occupations with no essential skill are skipped with a warning. Relations that point at a missing occupation or skill are skipped with a warning. Skills are exported only if an exported occupation uses them.

### 6.2 `demand.csv` (Barometr zawodów style)

| Column | Meaning |
|---|---|
| `occupation_id` | an occupation id from the ESCO files, for example `esco_<uuid>` (the owner maps Barometr rows to these ids) |
| `note` | the demand note, Polish text in the data file (for example: "high demand, Barometr 2026 extract"; write it in Polish) |
| `source_ref` | where the row comes from (publication and table), required |

One row per occupation. A second row for the same occupation, or an unknown occupation, refuses the build.

### 6.3 `permits.csv` (permits and licences, for example UDT)

| Column | Meaning |
|---|---|
| `id` | permit id, unique across the pack |
| `name` | name shown as a gap |
| `synonyms` | `|`-separated phrases matched against facts |
| `occupation_ids` | `|`-separated occupation ids that typically need this permit |
| `source_ref` | where the requirement is stated, required |

### 6.4 `trainings.csv`

| Column | Meaning |
|---|---|
| `id`, `name` | identity and display name |
| `covers` | `|`-separated skill or permit ids the training addresses |
| `source_ref` | the register entry and the date checked, required (TO-VERIFY BUR terms first) |

### 6.5 `support.csv`

| Column | Meaning |
|---|---|
| `id`, `name`, `description` | identity, display name, short Polish text |
| `provision_ref` | the legal basis, required (use `TO-VERIFY: ...` until checked) |
| `source_ref` | where the item is described, required |

## 7. Rules

- **Never commit a real pack or a real download.** Packs built from licensed data stay on the owner's computer. Test fixtures are invented.
- The tool and the app never fetch data. The owner downloads, then builds.
- Scoring stays about the offer, not the person. A pack changes which occupations and facts are matched, never what the app says about the person.
- Each `licence` note is the owner's statement of what was checked. The code does not decide licence questions.
- When the source changes (a new ESCO release, a new Barometr year), build a new pack with a new `--version` and a new `--retrieved-on`. Keep the old folder until the new one validates.

## 8. Owner checklist

See `docs/HUMAN-TODO.md`, section E, item "Occupation data pack: licence check and first real build". It blocks use of real data, not development.
