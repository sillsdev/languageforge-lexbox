# FwLite round-trip harness (local only)

Checks that FLEx data survives FwData → CRDT → FwData. For each FLEx project on this machine it:

1. Copies the project folder (skipping `.hg`, backups, `Temp`) into the work folder.
2. Imports the copy into a new CRDT project with `MiniLcmImport`, the production import.
3. Creates a blank FwData project from the liblcm template with the same writing systems, as FwHeadless does.
4. Fills it from CRDT using the same sync helpers, in the same order, as the FwData side of `CrdtFwdataProjectSyncService`.
5. Compares the two `.fwdata` files object by object (matched by guid) and field by field, then writes a report.

That is `RoundTripPreservesData`: what the product's import and sync keep today. It fails for projects with data MiniLcm
doesn't model, such as variants, subsenses or affixes.

`FieldWorksDataSurvivesCrdt` also goes through CRDT. After step 2 it copies the FieldWorks subclasses' data into the CRDT
project with `FieldWorksDataService`, which the product doesn't call yet, and closes the original. After step 4
`FieldWorksWriter` writes that data from CRDT. It uses the stricter `roundtrip-blacklist-fieldworks.json`.

A third route, `FieldWorksModelsPreserveData`, leaves CRDT out: it checks that the
FieldWorks subclasses (`MiniLcm/Models/FieldWorks`) carry a FLEx lexicon whole. It reads the copy through
`FwDataMiniLcmApi`, fills the blank project with the same sync helpers and then with `FieldWorksWriter`, test code that
writes only what those classes hold. It calls the FwData API without the validators, which reject some data FLEx lets
people save. Its blacklist is `roundtrip-blacklist-fieldworks.json`. Passing this route says nothing about CRDT.

It reads real project data, so it never runs in CI: the theory is skipped unless `LCM_ROUNDTRIP=1`. The
comparer's own tests (`FwDataComparerTests`) run normally.

## Running

```bash
# from backend/FwLite
dotnet build FwLiteRoundTrip.Tests/FwLiteRoundTrip.Tests.csproj
LCM_ROUNDTRIP=1 LCM_ROUNDTRIP_PROJECTS="sena-3*" \
  dotnet test FwLiteRoundTrip.Tests/FwLiteRoundTrip.Tests.csproj --no-build --filter "Category=LocalRoundTrip" \
  --logger "console;verbosity=detailed"
```

Add `&FullyQualifiedName~FieldWorksDataSurvives` (or `~FieldWorksModels`, `~RoundTripPreserves`) to the filter to run one route.

PowerShell: `$env:LCM_ROUNDTRIP=1; $env:LCM_ROUNDTRIP_PROJECTS="sena-3*"; dotnet test ...`. From the IDE, set the
variables in the test runner's environment.

| Variable | Default | Meaning |
|---|---|---|
| `LCM_ROUNDTRIP` | unset (skip) | `1` to run |
| `LCM_ROUNDTRIP_PROJECTS` | `*` | Comma-separated project-name globs, case-insensitive |
| `LCM_ROUNDTRIP_SOURCE` | FieldWorks projects folder from the registry | Where projects are read from (never written) |
| `LCM_ROUNDTRIP_WORKDIR` | `%TEMP%\lcm-roundtrip` | Copies, CRDT dbs, round-tripped projects, reports |
| `LCM_ROUNDTRIP_KEEP` | unset | `1` keeps work files after a pass (they're always kept after a failure) |

Almost all the time goes into the FwData → CRDT import: about 2 min for 12k entries, 50 min for a 105k-entry
project, and some projects are far slower than their size suggests. All local projects take several hours, so run
them in batches with `LCM_ROUNDTRIP_PROJECTS`. The runner throws if EF or linq2db SQL logging is enabled, since that
slows the import a lot. A Release build isn't measurably faster. Plan on a few GB of free space in the work folder.

## Reading results

- `<workdir>/summary.md`: every project's last result, plus failing keys across projects.
- `<workdir>/reports/<project>-<route>.md` (and `.json`): failing keys, example diffs (object guid, owning entry
  guid, original vs round-tripped value), keys the blacklist ignored, and blacklist entries that may be stale.
- `<workdir>/projects/<project>-<route>/original` and `roundtrip`: the two FwData projects, openable in FLEx to inspect
  an object by guid.

Diff keys are `Class.Field` with the concrete class, plus pseudo fields: `(missing)` (object not in the
round-trip), `(extra)` (only in the round-trip), `(owner)` (different owner or owning field), and `(class)`. `CustomField.x` is an attribute
of a custom field's definition, `Class.custom:Name` a custom field's value.

## The blacklist

`roundtrip-blacklist.json` and `roundtrip-blacklist-fieldworks.json` list what isn't supported yet, each with a reason. Syntax is in `Compare/Blacklist.cs`:
`Class.Field` (matches subclasses), bare `Class`, `*` globs, and the pseudo fields above. Ignoring an owning
field also skips every object it owns.

To add support for a field: remove its entry, rerun the projects that have data for it, and the field's diffs
show up as failures until the mapping is right. When a field-level entry matches fields with data but sees no
diffs, the report lists it under "Blacklist entries with no diffs here" so it can be removed.

## What it doesn't cover

- Only the *create* paths of the FwData bridge: the round-trip project starts blank, so update and delete
  paths of a normal sync aren't exercised.
- Scope is `LexDb`, `PartsOfSpeech`, `SemanticDomainList` and `Pictures` under the LangProject, plus the lists lexicon
  custom fields pick from. A file no object refers to is skipped. Writing system
  definitions (LDML files) and everything outside the lexicon aren't compared.
- Objects are matched by guid. Containers on the atomic owning path from LangProject (LexDb, the
  possibility lists) are paired by position, because older projects don't share the template's guids.
