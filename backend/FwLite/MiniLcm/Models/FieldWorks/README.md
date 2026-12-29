# FieldWorks extended models

`FwDataMiniLcmApi` returns these subclasses wherever it would return the base MiniLcm type. They carry the
FLEx data that MiniLcm does not model yet: what a FLEx Dictionary Configuration can show, for the dictionary renderer,
and the rest of the lexicon's data, so that a project can go through CRDT whole.

- `IMiniLcmApi` declares the base types, so every other caller (sync, the CRDT import, the viewer) reads a
  plain `Entry`, `Sense`, ... and never sees the extra properties.
- JSON of an `IObjectWithId` has the base type's name and properties (`FallBackToNearestAncestor`).
- `FwDataMiniLcmApi` creates these types, and so does `FieldWorksCrdtReadApi` from what CRDT stores (see below). No
  product code writes them to a FLEx project. Whether a property later moves into the base type is decided per property.
- `Copy()` on a base type returns the base type and drops the extra properties.
- Records (`FwEntry`, `FwComplexFormType`, `FwWritingSystem`) never equal a base instance
  with the same values, because record equality compares the runtime type.
- `GetFwWritingSystems` has FLEx's full and pronunciation lists. It is separate from `GetWritingSystems`, which every sync
  needs, because these lists can name writing systems without a definition.
- Values that have no MiniLcm type are small records here: `FwPossibility` (an item of a FLEx list MiniLcm doesn't
  model), `FwGrammaticalInfo` (a sense's MSA), `FwEtymology`, `FwAllomorph`, `FwEntryRef` (what an entry is a complex
  form or variant of), `FwPronunciation`, `FwExtendedNote`, `FwLexicalRelation`. They are read-only snapshots for the
  renderer, not entities: no API reads or writes them on their own.
- `Entry.Senses` still lists every sense flat, subsenses included; `FwSense.ParentSenseId` gives the nesting. Lists are
  flat too, with `ParentId` (and `Index` where the API sorts them by something else).
- `IFieldWorksReadApi` reads what `IMiniLcmApi` has no method for: variant types, lexical relations, custom field
  definitions, plain possibility lists, and everything the renderer doesn't need (list settings, item descriptions and
  domain questions, inflection classes and affix templates, features, environments, reversal indexes, media files). It is
  separate so that `IMiniLcmApi` stays unchanged.
- liblcm's unordered collections are read sorted by id, so a different order doesn't look like an edit.
- Custom fields are in `CustomFields` on each type, keyed by `CustomFieldId`, with a union (`CustomFieldValue`) for the
  value, after issues #1965 and #1966. A field with several paragraphs has a definition but no value yet.
- `FwLiteRoundTrip.Tests` checks these types against whole projects: it rebuilds a project from them and compares.
- Every reader of `GetEntries` pays for mapping these, sync included. Put data the renderer doesn't need behind its own
  `IFieldWorksReadApi` method, unless it is a small field that only few objects have. That goes for list items and parts
  of speech too, which are read again with each object that refers to them: `FwPossibilityDetails` and
  `FwPartOfSpeechMorphology` hold the rest of their data.
- Not read yet: creation and modification dates; a list item's confidence, status, researchers and restrictions; a grammatical info's
  stratum, restrictions, slots and affix category; affix processes; rules of referral; an environment's
  phonological contexts; a pronunciation's location and media; translations and analyses of a list discussion's sentences.

## CRDT storage

`FieldWorksDataService.CopyFrom` (in `LcmCrdt/FieldWorks`) stores these types in a CRDT project, and
`FieldWorksDataService.OpenReader` reads them back as the same classes. Nothing is stored unless
`LcmCrdtConfig.StoreFieldWorksData` is on. It is off by default, because FW Lite up to v2026-10-28 can't sync a project with
a change type it doesn't know. The import (`MiniLcmImport.Import`) reads the data first and stores it last. After a sync,
`CrdtFwdataProjectSyncService.CopyFieldWorksData` runs once the snapshot is regenerated, so it includes what the sync just
wrote to FLEx. The first sync after it is turned on writes all of the data as new changes. A dry run leaves it out, and
`SyncResult` doesn't count it. The activity list leaves out commits that have nothing else, unless someone filters for them.

- Each FLEx object with extra data is one `FieldWorksData` entity, in a table of its own. `Entry`, `Sense` and the other
  entities, and their changes, are the same as before.
- Its `Data` is JSON with only what the Fw class adds to its base type. Default values are left out. Publications and
  list items are stored as ids.
- An edit holds only the properties that changed, so edits to two properties of one object are both kept. Two edits of
  the same property (all of an entry's etymologies, for example) aren't merged: the later one wins.
- Deleting an entity deletes its data, and removes its id from other objects' data.
- `FieldWorksData.Type` is a string, so that a device can sync data of a type that only a later version has.
- `FieldWorksDataType` and `FwPossibilityListKind` values are part of stored ids: append new ones, never rename or
  reorder.

Limits:

- Some data is stored twice and nothing keeps the copies the same when it is edited in FW Lite: `FwEntry.EntryRefs` and
  `Entry.Components`, `LexemeFormAllomorph.Form` and `Entry.LexemeForm`, `FwGrammaticalInfo` and `Sense.PartOfSpeech`.
  They match again after the next sync with FLEx.
- `CopyFrom` goes one way. Writing the data back to an existing FLEx project needs a diff, like the sync helpers do for
  MiniLcm. The only writer is `FieldWorksWriter` in `FwLiteRoundTrip.Tests`, which fills a new project.
- An id that refers to an object another client deleted at the same time can stay in the data.
- `FwWritingSystem` and `FwWritingSystems` aren't stored.
