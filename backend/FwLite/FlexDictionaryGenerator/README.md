# FlexDictionaryGenerator (test-only, vendored)

FLEx's own dictionary HTML generator, run on a project opened with liblcm. The parity tests
(`MiniLcm.DictionaryRendering.Parity.Tests`) use it as the reference that MiniLcm's dictionary renderer must
match. Nothing that ships may reference this project.

- `Vendored/` is copied unchanged from FieldWorks commit `bd0608da7` by `vendor.sh` (whole files, plus line-range
  excerpts of classes that also hold FLEx UI code). FieldWorks is LGPL 2.1 or later; the files keep their headers.
  Never edit them by hand: re-run `vendor.sh <FieldWorks checkout>` and put any change in `Shims/`.
- `Shims/` stands in for the FLEx application types the vendored code names (property table, directory finder,
  picture credits without Windows Forms). Taken from the Webonary prototype that first ran this code outside FLEx.
- `FlexDictionary.cs` plays the part of FLEx's export: it picks the publication, loads the configuration, orders
  the entries and calls the generator once per entry, on one thread so numbered class names are stable.
- FLEx's shipped default configurations are not copied again: the build places the ones FwDataMiniLcmBridge embeds
  (`DictionaryConfigurations/ShippedDefaults`) beside the assembly, where the generator looks for them.

When FieldWorks moves the generator into a package (draft PR 1259), replace `Vendored/` and `Shims/` with that
package reference.
