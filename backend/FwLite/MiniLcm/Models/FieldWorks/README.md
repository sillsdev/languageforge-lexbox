# FieldWorks extended models

`FwDataMiniLcmApi` returns these subclasses wherever it would return the base MiniLcm type. They carry the
FLEx data that a FLEx Dictionary Configuration can show but that MiniLcm does not model yet, for the dictionary
renderer.

- `IMiniLcmApi` declares the base types, so every other caller (sync, the CRDT import, the viewer) reads a
  plain `Entry`, `Sense`, ... and never sees the extra properties.
- `FwDataMiniLcmApi` creates these types, and so does `FieldWorksCrdtReadApi` from what CRDT stores (see below). No
  product code writes them to a FLEx project. Whether a property later moves into the base type is decided per property.
- `Copy()` on a base type returns the base type and drops the extra properties.
- Records (`FwEntry`, `FwComplexFormType`, `FwWritingSystem`, `FwWritingSystems`) never equal a base instance
  with the same values, because record equality compares the runtime type.
- `FwWritingSystems` is returned by `GetWritingSystems`. Its `Vernacular` and `Analysis` stay the current writing
  systems; the added lists hold FLEx's full and pronunciation lists. `ProjectSnapshot` declares the base type, so
  the snapshot JSON doesn't change.
- Values that have no MiniLcm type are small records here: `FwPossibility` (an item of a FLEx list MiniLcm doesn't
  model), `FwGrammaticalInfo` (a sense's MSA), `FwEtymology`, `FwAllomorph`, `FwEntryRef` (what an entry is a complex
  form or variant of), `FwPronunciation`, `FwExtendedNote`, `FwLexicalRelation`. They are read-only snapshots for the
  renderer, not entities: no API reads or writes them on their own.
- `Entry.Senses` still lists every sense flat, subsenses included; `FwSense.ParentSenseId` gives the nesting. Lists are
  flat too, with `ParentId` (and `Index` where the API sorts them by something else).
- `IFieldWorksReadApi` reads the lists `IMiniLcmApi` has no method for: variant types, lexical relations, custom field
  definitions and plain possibility lists. It is separate so that `IMiniLcmApi` stays unchanged.
- Custom fields are in `CustomFields` on each type, keyed by `CustomFieldId`, with a union (`CustomFieldValue`) for the
  value, after issues #1965 and #1966. A field with several paragraphs has a definition but no value yet.
- `FwLiteRoundTrip.Tests` checks these types against whole projects: it rebuilds a project from them and compares.
- Every reader of `GetEntries` pays for mapping these, sync included. Keep each addition to what a dictionary
  configuration can show.

## CRDT storage

`FieldWorksDataService.CopyFrom` (in `LcmCrdt/FieldWorks`) stores these types in a CRDT project, and
`FieldWorksDataService.OpenReader` reads them back as the same classes. The import (`MiniLcmImport.Import`) and the sync
(`CrdtFwdataProjectSyncService`) call `CopyFrom` last, so it includes what the sync just wrote to FLEx. A project synced
before this existed gets all of its data as new changes on its next sync. A dry run leaves it out, and `SyncResult`
doesn't count it.

- Each FLEx object with extra data is one `FieldWorksData` entity, in a table of its own. `Entry`, `Sense` and the other
  entities, and their changes, are the same as before.
- Its `Data` is JSON with only what the Fw class adds to its base type. Default values are left out. Publications and
  list items are stored as ids.
- An edit holds only the properties that changed, so edits to two properties of one object are both kept. Two edits of
  the same property (all of an entry's etymologies, for example) aren't merged: the later one wins.
- Deleting an entity deletes its data, and removes its id from other objects' data.

Limits:

- Some data is stored twice and nothing keeps the copies the same when it is edited in FW Lite: `FwEntry.EntryRefs` and
  `Entry.Components`, `LexemeFormAllomorph.Form` and `Entry.LexemeForm`, `FwGrammaticalInfo` and `Sense.PartOfSpeech`.
  They match again after the next sync with FLEx.
- `CopyFrom` goes one way. Writing the data back to an existing FLEx project needs a diff, like the sync helpers do for
  MiniLcm. The only writer is `FieldWorksWriter` in `FwLiteRoundTrip.Tests`, which fills a new project.
- An id that refers to an object another client deleted at the same time can stay in the data.
- `FwWritingSystem` and `FwWritingSystems` aren't stored.
