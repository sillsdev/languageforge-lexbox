# LcmStore

Lets liblcm keep a FieldWorks project in an FW Lite (CRDT) database instead of a `.fwdata` file. liblcm and FW Lite then work on the same project, and its changes sync the way FW Lite's do.

It's a working prototype: nothing ships with it, and it isn't in a solution or in CI, because it needs a liblcm with `IObjectStore` that isn't released.

```mermaid
flowchart LR
    LCM[liblcm<br/>LcmCache] -->|IObjectStore| Store[CrdtObjectStore]
    Store -->|SaveLcmObjectChange| DB[(CRDT database)]
    Store -->|EntityStore: CreateLcmEntityChange,<br/>EditFieldsChange| DB
    Store -->|MiniLcmBridge:<br/>CreateSenseChange, JsonPatchChange, ...| DB
    DB -->|on open| LCM
    Lite[FW Lite] <-->|MiniLcm| DB
    DB <-->|Harmony sync| Others[Other devices]
```

## What a save writes

One transaction, with three kinds of data:

1. **MiniLcm's own changes** for the entries and lists that were touched. `MiniLcmBridge` reads them from liblcm with `FwDataMiniLcmApi` and writes the difference with the sync helpers, which is also how a `.fwdata` file syncs. FW Lite needs to know nothing about liblcm to see and merge these.
2. **Entities** for the dictionary, with a property for each field. An edit is an `EditFieldsChange` with only what changed, down to one writing system of a text or one item of a list. `EntityKinds` has the list of them. There are two sorts:
   - FW Lite's own `Entry`, `Sense`, `ExampleSentence`, `Translation` and `Picture` have a `Details` with the other fields of the FLEx object.
   - Classes that FW Lite has no entity for have one that is only passed on (`ILcmEntity`): allomorphs, entry references, etymologies, pronunciations, extended notes, grammatical info (MSAs), lists and their items, lexical relations, reversal indexes, linked files and the notebook.
3. **`LcmObject`**, one for each other FLEx object: texts and their analyses, parts of speech and the rest of the grammar, phonology, Scripture, discourse charts and project settings. A `SaveLcmObjectChange` only has what changed too, but its fields are the XML that liblcm writes.

### A value is stored once

`Details` covers all fields of a FLEx object, also those FW Lite has (`[InFwLite]`). As long as both have the same value, only FW Lite's is stored and the property in `Details` is null. They can differ where FW Lite keeps less or something else, such as an audio file as a media URI. Then `Details` has FLEx's value, or lists the property in `EmptyFields` if FLEx has none.

`Details` is null for what FW Lite created and liblcm hasn't seen yet. liblcm doesn't load that, but gets it through `MiniLcmBridge`, which makes the objects FLEx needs around it.

`EntityStore.Verify` reads all entities of a save back before the transaction ends, and fails the save if anything differs from what liblcm saved. So a field that a new LCM model adds to one of these classes needs a property here first.

If any of it fails, all of it is rolled back, and liblcm keeps the changes as unsaved.

## What opening does

1. liblcm loads the `LcmObject`s, and the objects that `EntityStore` makes of the entities. So a change to a field of an entity that both know, such as a gloss, is there without any further work. After a merge the data can disagree with itself. `LcmObjectReader` leaves out what doesn't fit, and `EntityStore` repairs what it can, the same on every device:
   - Subsenses of a deleted sense move up to the nearest parent that is left. FW Lite doesn't know about subsenses, so it deletes a sense without them.
   - Senses that became each other's parent are separated.
   - Grammatical info moves along if all its senses moved to another entry. A sense that nobody moved keeps the grammatical info of another entry, which older FLEx projects have.
   - An entry or sense that was deleted in FW Lite is loaded once more if something still belongs or refers to it, and then deleted by liblcm. Only that knows, for example, that a relation of a pair goes when one of the two does.
2. What else changed in MiniLcm since the last time is applied to liblcm's objects: anything new, moved or deleted, lists, components and parts of speech. A sense whose part of speech was changed in FW Lite gets grammatical info that fits. Changed entries get their modification date and homograph numbers. A marker in the local (not synced) state tells which commits are new. Without a usable marker all of MiniLcm's data is compared.
3. What only liblcm has is written to MiniLcm. Nothing is written before this, also not what liblcm itself changes when it opens a project.

## Why it depends on LcmCrdt and not only on the MiniLcm API

`IMiniLcmApi` only has what FW Lite shows. The entities here also hold what FW Lite just passes on, which needs no API methods. For what both know, MiniLcm's API and sync helpers are used, so there is one mapping between liblcm and MiniLcm.

The classes that are still `LcmObject`s need no code here when the LCM model changes, but two changes to the same field don't merge as well, and parts of speech are stored twice: for FW Lite and as `LcmObject`s (`WholeProjectTests` checks that they stay the same). They can become entities one at a time: add an `ILcmEntity` with its `Details`, register it in `LcmCrdtKernel` and add it to `EntityKinds`. `LcmStoreTests.EveryFieldOfEveryEntityComesBack` then fails until every field is covered.

## Rules

- **Close the project to sync.** liblcm can't take in changes while it's open. A save fails, without writing anything, if something else wrote to the database since it was opened. Only one program can have the project open with liblcm (`<database>.lcm-lock`).
- **`Import` is the only way in.** A project that only FW Lite has worked on has no LCM data, so liblcm can't open it.
- **Use one route for a project.** FwHeadless syncs a `.fwdata` file with MiniLcm's data only. If that runs for a project that is also opened here, the rest of the `.fwdata` file and what is stored here drift apart.
- Objects that liblcm makes for a change from FW Lite get predictable ids (`FwDataMiniLcmApi.PredictableIds`), because every device with liblcm makes them.

## Not covered

- Writing systems (LDML), project settings, dictionary configurations and linked files are files next to the project, outside of liblcm's storage layer. `Import` copies them, but they don't sync. On another device liblcm makes the writing systems from what MiniLcm has of them, such as the name and the sort order, without keyboards and the like. A change to a writing system in liblcm only goes to MiniLcm when the project's lists of them are saved too.
- A new LCM model version: the first device to migrate changes many objects at once. Older versions can't open the project afterwards, and changes they made before getting the migration aren't migrated.
- `FieldWorksData`, what FW Lite shows an entry like FLEx with, is only updated by `LcmProject.UpdateFieldWorksData()`.
- FLEx itself is a .NET Framework program and can't load this assembly.
- Media ids of files from FLEx depend on the absolute path, so pictures and audio aren't recognized in a project that was moved. A file that isn't there keeps the uri that MiniLcm has. Files from FW Lite don't have this problem: `FwLiteMediaAdapter` puts the id in the name of the linked file.
- A file from FW Lite that this device hasn't downloaded is missing in liblcm until it's downloaded and the project is opened again.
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

`dotnet test LcmStore.Tests/LcmStore.Tests.csproj` takes about 17 minutes. `WholeProjectTests` is skipped unless `LCM_STORE_PROJECTS` is set to a folder with copies of projects. It imports each, opens it, syncs it to a second device and compares every object with the original.
