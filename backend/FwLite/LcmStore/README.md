# LcmStore

Lets liblcm keep a FieldWorks project in an FW Lite (CRDT) database instead of a `.fwdata` file. liblcm and FW Lite then work on the same project, and its changes sync the way FW Lite's do.

It's a working prototype: nothing ships with it, and it isn't in a solution or in CI, because it needs a liblcm with `IObjectStore` that isn't released.

```mermaid
flowchart LR
    LCM[liblcm<br/>LcmCache] -->|IObjectStore| Store[CrdtObjectStore]
    Store -->|SaveLcmObjectChange| DB[(CRDT database)]
    Store -->|SenseStore: CreateGrammaticalInfoChange,<br/>EditFieldsChange| DB
    Store -->|MiniLcmBridge:<br/>CreateSenseChange, JsonPatchChange, ...| DB
    DB -->|on open| LCM
    Lite[FW Lite] <-->|MiniLcm| DB
    DB <-->|Harmony sync| Others[Other devices]
```

## What a save writes

One transaction, with three kinds of data:

1. **`LcmObject`**, one for each FLEx object that isn't a sense or the grammatical info (MSA) of an entry, with everything liblcm stores for it. A `SaveLcmObjectChange` only has what changed, down to one writing system of a text or one item of a list. This is what liblcm loads, so nothing is lost that MiniLcm has no place for.
2. **MiniLcm's own changes** for the entries and lists that were touched. `MiniLcmBridge` reads them from liblcm with `FwDataMiniLcmApi` and writes the difference with the sync helpers, which is also how a `.fwdata` file syncs. FW Lite needs to know nothing about liblcm to see and merge these.
3. **The rest of the senses and grammatical info.** These are only stored once. A `Sense` has what FW Lite shows, plus `Details` with the other fields of a LexSense. `GrammaticalInfo` is an MSA with the feature structures it owns. `LcmFieldMapper` maps the properties with `[LcmField]`, and an edit is an `EditFieldsChange` with only what changed. The MSAs of compound rules aren't an entry's, so they are `LcmObject`s.

Before the transaction ends, `SenseStore.Verify` reads the senses and grammatical info back and fails the save if anything differs from what liblcm saved. So a field that a new LCM model adds to them needs a property here first.

This is a trial of storing everything that way instead of as `LcmObject`s.

If any of it fails, all of it is rolled back, and liblcm keeps the changes as unsaved.

## What opening does

1. liblcm loads the `LcmObject`s, and `SenseStore` makes its objects for the senses and grammatical info. After a merge the data can disagree with itself. `LcmObjectReader` leaves out what doesn't fit, and `SenseStore` repairs what it can, the same on every device:
   - Subsenses of a deleted sense move up to the nearest parent that is left. FW Lite doesn't know about subsenses, so it deletes a sense without them.
   - Senses that became each other's parent are separated.
   - Grammatical info moves along if all its senses moved to another entry. A sense that nobody moved keeps the grammatical info of another entry, which older FLEx projects have.
   - A sense whose part of speech was changed in FW Lite gets grammatical info that fits.
2. What changed in MiniLcm since the last time is applied to liblcm's objects and saved, so a change made in FW Lite ends up in the `LcmObject`s too. A marker in the local (not synced) state tells which commits are new. Without a usable marker all of MiniLcm's data is compared.
3. What only liblcm has is written to MiniLcm.

## Why it depends on LcmCrdt and not only on the MiniLcm API

`IMiniLcmApi` has no place for most of what liblcm stores (texts, analyses, grammar, notebooks and so on), so a store on top of it would lose data. Extending it until it has everything means a second copy of the whole LCM model that has to follow every change to the first. Generic objects need one entity and two changes, and a change to the LCM model needs no code here. Senses and grammatical info do need code for each field, and in return aren't stored twice and merge field by field with FW Lite's edits. MiniLcm's API and sync helpers are used for the part both know, so there is one mapping between liblcm and MiniLcm.

The cost is that the other data FW Lite knows is stored twice, and that it has to be kept the same (`WholeProjectTests` checks that).

## Rules

- **Close the project to sync.** liblcm can't take in changes while it's open. A save fails, without writing anything, if something else wrote to the database since it was opened. Only one program can have the project open with liblcm (`<database>.lcm-lock`).
- **`Import` is the only way in.** A project that only FW Lite has worked on has no LCM data, so liblcm can't open it.
- **Use one route for a project.** FwHeadless syncs a `.fwdata` file with MiniLcm's data only. If that runs for a project that is also opened here, the rest of the `.fwdata` file and the `LcmObject`s drift apart.
- Objects that liblcm makes for a change from FW Lite get predictable ids (`FwDataMiniLcmApi.PredictableIds`), because every device with liblcm makes them.

## Not covered

- Writing systems (LDML), project settings, dictionary configurations and linked files are files next to the project, outside of liblcm's storage layer. `Import` copies them, but they don't sync. On another device liblcm makes the writing systems from what MiniLcm has of them, without keyboards, fonts and the like.
- A new LCM model version: the first device to migrate changes many objects at once. Older versions can't open the project afterwards, and changes they made before getting the migration aren't migrated.
- `FieldWorksData`, what FW Lite shows an entry like FLEx with, is only updated by `LcmProject.UpdateFieldWorksData()`.
- FLEx itself is a .NET Framework program and can't load this assembly.
- Media ids depend on the absolute path of the file, so pictures and audio aren't recognized in a project that was moved.
- Two people changing the same text in the same writing system: the later one wins, as everywhere in FW Lite.

## Building and testing

Pack liblcm from its branch `feature/object-store-backend`, and make `backend/Directory.Build.props.user` (ignored by git):

```xml
<Project>
  <PropertyGroup>
    <LiblcmVersion>the version you packed</LiblcmVersion>
    <RestoreAdditionalProjectSources>$(RestoreAdditionalProjectSources);the folder with the packages</RestoreAdditionalProjectSources>
  </PropertyGroup>
</Project>
```

`dotnet test LcmStore.Tests/LcmStore.Tests.csproj` takes a few minutes. `WholeProjectTests` is skipped unless `LCM_STORE_PROJECTS` is set to a folder with copies of projects. It imports each, opens it, syncs it to a second device and compares every object with the original.
