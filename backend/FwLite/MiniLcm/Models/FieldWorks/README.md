# FieldWorks extended models

`FwDataMiniLcmApi` returns these subclasses wherever it would return the base MiniLcm type. They carry the
FLEx data that a FLEx Dictionary Configuration can show but that MiniLcm does not model yet, for the dictionary
renderer.

- `IMiniLcmApi` declares the base types, so every other caller (sync, the CRDT import, the viewer) reads a
  plain `Entry`, `Sense`, ... and never sees the extra properties.
- Only `FwDataMiniLcmApi` creates these types. Nothing writes them, and the CRDT backend does not store them.
  Whether a property later moves into the base type (and so into CRDT) is decided per property, after the
  renderer matches FLEx.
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
  definitions and plain possibility lists. Only `FwDataMiniLcmApi` implements it, so `IMiniLcmApi` stays unchanged.
- Custom fields are in `CustomFields` on each type, keyed by `CustomFieldId`, with a union (`CustomFieldValue`) for the
  value, after issues #1965 and #1966. A field with several paragraphs has a definition but no value yet.
- `FwLiteRoundTrip.Tests` checks these types against whole projects: it rebuilds a project from them and compares.
- Every reader of `GetEntries` pays for mapping these, sync included. Keep each addition to what a dictionary
  configuration can show.
