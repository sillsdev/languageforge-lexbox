# Proposal: search definitions, example sentences and translations in FW Lite

Status: proposal with a measured prototype. Nothing here is merged.
Prototype: worktree `lexbox-search-proto`, branch `search-more-fields-prototype` (uncommitted changes).

## Recommendation

1. **Do it, on request, from the result list.** A search shows today's results, exactly as today. Below them the list offers one action, with a count where the backend can give one cheaply: "14 more in definitions and examples". Using it adds a second section under the first, "In definitions and examples", with the entries that match only in a sense definition, an example sentence or an example translation. The same action appears in the "No words found" state. There is no switch in the Filters popup.
2. **The second section is a second query.** The core query is not changed by it, so the first section loads as fast as today and never moves. The second section loads on its own, and gives way to the core query (point 9).
3. **Only for searches of 3 or more letters.** For shorter searches the action is not offered.
4. **Each section keeps the chosen sort.** In Best match order the second section lists definition matches before example and translation matches. In Headword order each section is alphabetical. The sections are never interleaved.
5. **A capped count runs in the background; the section itself does not.** After the core query returns, FW Lite projects (LcmCrdt) ask the index how many entries the second section would hold, stopping at 101. That costs 3 to 8 ms at 50k entries whatever the query. The action row shows the number, and is not shown at all when it is 0. FieldWorks projects (FwData) skip the count, because there it is a scan of every example, and show the row without a number.
6. **Every result row can say why it matched.** When a row shows no match itself, it gets one extra line: field name, writing system, and the matching text. This applies to both sections and both list modes, including matches in writing systems or fields the current view hides. It is computed in the viewer from the entry it already has, and a fixture run against both the viewer's and the backend's matcher keeps the two in step.
7. **The expansion lasts for the search.** Editing the search text keeps the second section open; clearing the search box closes it. Nothing is stored per project.
8. **Ship two small performance fixes first**, each as its own PR. They pay for the new index and make today's search faster:
   - Restrict the FTS `MATCH` to the columns the search actually accepts. Today a search for a common analysis-language word is slow because the unused `Definition` column produces thousands of candidates that are then thrown away: "the" takes 293 ms on a 50k-entry project, 11 ms with the fix.
   - Stop finding an entry's search row by scanning the whole table. Every entry write pays for that scan today: 15 ms at 50k entries.
9. **The second section's queries can never hold up the core search.** They are background queries, and the backend enforces it per project: a background query starts only when no entry read is in flight, an entry read that arrives stops it, and it runs on a thread of its own, one at a time. The viewer asks again if it still wants the answer. Without this the core query does get slower beside them (measured: up to 0.8 s on one core at 50k entries); with it the core query takes what it takes on an idle project. [Decision 11](#11-the-second-sections-queries-never-delay-the-core-search) has the investigation, the mechanism and the numbers.

The first version of this proposal put a switch in the Filters popup and ran one query over all fields. The trigger and the query shape changed after review; [Decision 2](#2-trigger-an-action-at-the-end-of-the-results-not-a-switch) says why. The index, the migration and the two prerequisite fixes are unchanged.

The measurements behind each point are in [Measurements](#measurements). Screenshots of a viewer prototype are listed under [What the prototype contains](#what-the-prototype-contains).

## Background: how search works today

```mermaid
flowchart TD
    Q[query + options] --> L{3 or more letters?}
    L -- no --> SCAN[Scan every entry:<br/>headword, lexeme form, gloss<br/>Filtering.SearchFilter]
    L -- yes --> FTS[FTS5 trigram MATCH on EntrySearchRecord:<br/>Headword, LexemeForm, CitationForm, Definition, Gloss]
    FTS --> POST[Post-filter on the entry JSON:<br/>lexeme form, citation form, gloss, headword]
    POST --> SORT{sort}
    SCAN --> SORT
    SORT -- Best match --> RANK[headword matches first, the rest by rank]
    SORT -- Headword --> ALPHA[alphabetical]
```

- `EntrySearchRecord` is an FTS5 table with a trigram tokenizer. It is a local, derived table: `ExcludeFromMigrations`, created by raw SQL in a migration, filled by `UpdateEntrySearchTableInterceptor` after each projection write, rebuilt by `RegenerateIfMissing` when a project opens. It is not part of any commit, snapshot or model version, and FwHeadless does not maintain it (`AddLcmCrdtClientCore`). So nothing in this proposal touches CRDT data or sync.
- The FTS match is only a pre-filter. The post-filter decides, with the same ICU comparison FwData uses (`ContainsDiacriticMatch`). That is what keeps the two `IMiniLcmApi` implementations in agreement, and it is what makes "Match diacritics exactly" work.
- **On develop, definitions and examples have never been searched, in either backend.** FwData's predicate looks at the headword, lexeme form and glosses. In LcmCrdt the FTS index does store `Definition`, but the post-filter (the `contains` checks on lexeme form, citation form, gloss and headword) rejects every row whose only hit is there (`EntrySearchServiceTests.RanksResultsByColumn` asserts it). The column costs index space and query time and returns nothing. That is why prerequisite fix 1 is a speed-up with no change in results: it stops asking the index for hits that are always thrown away.
- Example sentences are not indexed, and the interceptor does not react to example changes.
- Queries under 3 letters cannot use the trigram index and scan every entry.
- FwData (`FwDataMiniLcmApi.EntrySearchPredicate`) and the viewer's demo API scan in memory.
- The entry list row shows the first sense's definition, or its gloss when there is no definition (`viewFirstDefOrGlossVal`). So the list can show text that search does not cover.

## Decisions

### 1. Which fields: definition, example sentence, example translation

- These are the three fields the request names, and the three places a dictionary holds running text about a word.
- Definition is included because the entry list already shows it, and because some projects keep the meaning in the definition and leave the gloss short or empty.
- Not included: note, literal meaning, semantic domains, example reference. Nobody asked, each one grows the index, and the field filter already reaches most of them. Adding one later is one more column and one more flag.
- Audio writing systems are skipped, as everywhere else in search. Every other writing system is searched, whatever its type.

### 2. Trigger: an action at the end of the results, not a switch

```mermaid
flowchart TD
    S[User types a search] --> C[Core query, as today]
    C --> R[Section 1: core results]
    R --> A{3 or more letters?}
    A -- no --> END[Nothing more is offered]
    A -- yes --> K{indexed backend?}
    K -- "yes (LcmCrdt)" --> N[Background: capped count, at most 101]
    N -- 0 --> END
    N -- "1 or more" --> B[Row after the results:<br/>14 more in definitions and examples]
    K -- "no (FwData)" --> B2[Row after the results:<br/>Search definitions and examples]
    B2 -- click --> X
    B -- click --> X[Second query: entries that match<br/>only in definition, example or translation]
    X --> M[Section 2: In definitions and examples, with count]
    M -- edit the search text --> C
    M -- Hide, or clear the search --> R
```

Why the action in the list, and not a switch in Filters:

- **It is offered at the moment of need.** A user who has looked through the results, or got none, and has not found the word is exactly the user who wants a wider search. The Filters popup is two taps away and holds settings most users never open.
- **It needs no explanation.** A switch needs a hint about what it adds, the 3-letter rule and why results grew. A row that says "Search definitions and examples" followed by a section headed "In definitions and examples" explains itself.
- **It removes the flooding problem.** With a switch and one query, Headword order mixed the new matches into the old ones: at 50k entries the one entry the user wanted sat among up to 19,655 others. With two sections the core results are always first and complete, in either sort.
- **It keeps the core search untouched.** The second section is its own query. The first section costs what it costs today (plus the 0.3 to 4 ms of the larger index, see the numbers), whether or not the second is open.
- **No stored state.** Nothing to persist, migrate or explain when it is "still on" next week.
- **Other callers are unaffected.** The entry and sense picker, the duplicate check and the plugin API keep core search because they never send the second query.

Why not both (the action and a switch): a switch would have to mean "always expanded". That is the state in which every keystroke also runs the second query, on every project, for good, and it is a second place to test and explain. The expansion that lasts for the search (below) covers a user who is working through examples. If users ask for "always", it is a viewer-only addition later; the API does not change.

**What runs in the background.** Three options were weighed against the measurements:

| Option | Cost per search at 50k entries (LcmCrdt) | Verdict |
|---|---|---|
| Load the whole second section automatically (count and first page) | 7 to 15 ms typical; 200 to 340 ms for a word that is in a third or more of the entries; on FwData a second scan of 2 to 3 s | No |
| Full count only | 3 to 7 ms typical; 130 to 210 ms for common words | No |
| **Capped count, at most 101** | **2.6 to 8.4 ms for every query measured**; 2.5 to 4.6 ms at 10k | **Yes, on LcmCrdt** |

- **The capped count removes the worst case.** A count is slow only when there are many matches, and with many matches SQLite reaches 101 after reading a few hundred rows. With no matches the index answers in under 3 ms. The cost no longer follows the result count.
- **It buys the two things a background load was wanted for.** The row can say "14 more" (or "More than 100"), and a search with nothing in the other fields shows no row, so the action never leads to an empty section.
- **The section is still not rendered automatically.** Rendering it means paying the sorted first page on every search (up to 340 ms at 50k, more on a phone) for a section most searches do not need, and it makes the list grow under the user after the results have appeared. A common word would again put thousands of rows under every search. One click on a row that already says how many there are is a small price.
- **Not even when the core results are few or none.** That rule would make the same search behave differently from one keystroke to the next (4 results: section appears; 6 results: it does not), and it is the case the count row serves best: "No words found" followed by "3 more in definitions and examples".
- **FwData gets no background query.** Its count is the same scan as its search. A capped count ends early only when matches are common; for a rare word or a misspelling, the case where the user most needs the answer, it reads every example of every entry (2 to 3 s at 50k) and the next keystroke's core query may wait behind it. FwData shows the action without a number and runs the second query only on a click.
- **Stale answers and typing.** The count is requested only after the core count for the same search has arrived, so it inherits the list's debounce and never delays the core results. The backend call cannot be cancelled; an answer for an earlier search text is dropped when it arrives. Because the count is capped, the most a stale call can cost is a few milliseconds.
- **Phones and battery.** One extra indexed query of a few milliseconds per search, after the results are shown. The cap bounds it on any project size. Not measured on a device; see [Could not measure](#could-not-measure).
- A plain existence check (stop at 1) was measured too: 2.6 to 7.2 ms. It saves about 1 ms over the capped count and loses the number, so the capped count wins.

**How long the expansion lasts:** for the search. Editing the text (typing on, correcting, replacing a word) keeps the second section open and re-runs both queries. Clearing the search box, or the "Hide" button on the section heading, closes it. Considered and rejected:

- *Per query text*: typing one more letter would collapse the section the user just opened.
- *Per session or per project*: that is the switch again, with its cost on every later search, and without a visible control that says it is on.

**Where the rows go.** In order: core results; the existing "Add to dictionary" row; then the action row, or the section heading and its results. "Add to dictionary" stays directly after the core results, where it is today, because it answers "no headword like this exists". It must not move below a section that can hold thousands of rows.

**No core results.** Today's centered "No words found" block gains the same action under the "Add to dictionary" row (on LcmCrdt only when the count is above 0). Once used, the block gives way to the list: a "No words found" line, the "Add to dictionary" row, then the section. If the second section is empty too, its heading reads "No matches in definitions or examples".

**Counts.** The count the list reports to its parent (`entryCount`, used by the task view for its empty state) stays the core count. The second section shows its own count in its heading. Selecting the next entry and scrolling to the selected entry run across both sections.

Suggested copy (plain ASCII, to be reviewed; each is one translatable string):

| Where | Text |
|---|---|
| Action row, count known | `{count} more in definitions and examples` (plural forms) |
| Action row, 101 or more | `More than 100 more in definitions and examples` |
| Action row, no count (FwData) | `Search definitions and examples` |
| Section heading | `In definitions and examples (12)` |
| Heading while loading | `Searching definitions and examples...` |
| Heading, nothing found | `No matches in definitions or examples` |
| Heading button | `Hide` |
| Empty state, search under 3 letters | `Type at least 3 letters to also search definitions and examples.` |
| Match line labels | the field names the entry editor already uses, no new strings |

Translations are searched too but are left out of the row and heading text to keep them short; the match line names the field. Counts go inside the translated string as a placeholder, so languages can place them and pick a plural form.

### 3. Extra fields need 3 or more letters

- A 1 or 2 letter query cannot use the trigram index, so it would be a scan of every example: the existing field filter does exactly that scan and takes 0.93 s at 50k entries for "ka", against 0.39 s for today's 2-letter search.
- It also matches most sentences: "th" is in the definition of 35,114 of 50,000 entries.
- The rule is the one `ValidSearchTerm` applies already (3 characters, combining marks not counted). It moves to MiniLcm (`SearchQuery.SupportsExtraFields` in the prototype) so FwData, the demo API and the viewer apply the same rule.
- In the UI: under 3 letters the action row is not shown. In the "No words found" state a one-line hint says why. If the section is open and the user deletes down to 2 letters, the section disappears and comes back when the third letter is typed.
- The API returns nothing for the second query when the search is under 3 letters, in every implementation, so a caller that asks anyway gets a consistent answer.
- Cost of this decision: in scripts where a word is 1 or 2 characters (Chinese, for one), example search needs a longer query. See [Risks](#risks).

### 4. Ranking

The user's three tiers map onto the two sections: tier 1 and 2 are the first section, unchanged. Tier 3 is the second section, split so that a definition match comes before an example match.

Section 1, core results: today's order, untouched.

Section 2, Best match order, sorts by these keys:

| # | Key | Notes |
|---|---|---|
| 1 | Definition match before example or translation match | an entry with both counts as a definition match |
| 2 | Headword length | shorter first, as in section 1 |
| 3 | Headword, in the sort writing system's collation | |
| 4 | Homograph number, id | |

- No bm25 score is used. A relevance score over trigrams of sentences means little, and FwData cannot reproduce it. The order is fully specified, so both implementations return the same order and a conformance test asserts it.
- Section 1 keeps its existing difference between implementations (bm25 in LcmCrdt, headword length in FwData for non-headword matches). That is today's behavior and out of scope.
- Descending order mirrors every key, as today.

Rejected for ranking: bm25 column weights instead of hard tiers. FwData and the demo API have no bm25, and a long example with three hits could outrank a gloss match.

### 5. Sort options

- **Best match**: section 1 as today, section 2 as above.
- **Headword (either direction)**: each section alphabetical. The sections are not merged. A merged alphabetical list was the flooding case, and the section heading already tells the user why the second group is separate.
- The sort menu does not change.
- `CountEntries` and `GetEntryIndex` accept the same option, so each section has a consistent count and jump-to-entry.

### 5a. API shape

One new option on `FilterQueryOptions`, an enum with two values:

| Value | Returns |
|---|---|
| `Core` (default) | today's search |
| `OtherFields` | entries that match the query in a definition, example sentence or translation and do **not** match a core field; nothing for a search under 3 letters |

- The viewer's second section is `SearchEntries(query, {scope: OtherFields, ...})` and `CountEntries` with the same options. Everything else about the call (sort, filters, paging, `MatchDiacritics`) is as for the first.
- "And not a core match" is part of the contract so that the two sections never share an entry and their counts add up. The conformance tests assert: core results followed by other-field results equals the union, with no duplicates.
- One more option, `CountLimit`, on `FilterQueryOptions`: `CountEntries` stops counting there and returns at most that number. LcmCrdt applies it as a `LIMIT` inside the count, FwData as a `Take`. It is general (it works for any count), which is why it is not tied to the scope.
- No "union" value and no per-field flags. Nothing would call them, and each is more to test in two implementations. They can be added when something needs them.
- The other-fields scope is a background query (Decision 11): the backend may stop it, and it then throws `OperationCanceledException`. Across JS interop that is "no answer": the viewer calls `CountOtherFields` and `SearchOtherFields`, which return null when stopped, rather than getting a rejected promise for something that is not an error.
- The prototype expresses the same thing with the flags it already had (`ExtraSearchFields.All | ExcludeCoreMatches`) and still contains the union query from the first design, which the benchmark compares against.

### 6. LcmCrdt implementation

```mermaid
flowchart TD
    Q[query, scope] --> L{3 or more letters?}
    L -- "no, Core" --> SCAN[Scan, core fields. Unchanged]
    L -- "no, OtherFields" --> NONE[Empty result]
    L -- yes --> X{scope}
    X -- Core --> CORE["MATCH {Headword LexemeForm CitationForm Gloss}<br/>+ today's post-filter"]
    X -- OtherFields --> ALL["MATCH {Definition Example Translation}"]
    ALL --> C2["ICU contains on the search record's<br/>Definition, Example, Translation columns"]
    C2 --> C1["drop rows that are core matches:<br/>core-column MATCH + today's JSON post-filter,<br/>run only for rows both MATCHes return"]
    C1 --> T2[definition matches, then example matches]
```

- **Two new FTS columns**, `Example` and `Translation`, in the same table. One row per entry, as now.
- **Column filters on every MATCH.** Core search asks only for the four core columns. Without this, indexing examples makes today's search slower: 4.7 ms becomes 271 ms for the most-used word at 50k entries, because every example hit becomes a candidate the post-filter rejects.
- **The second query never looks at the core columns.** Its MATCH names only `Definition`, `Example` and `Translation`.
- **Extra fields are post-filtered on the search record**, not on the entry JSON: `contains(searchRecord.Example, query, matchDiacritics)`. No join to `Sense` or `ExampleSentence`, no JSON parsing. The post-filter stays, so "Match diacritics exactly" works and the result is the ICU answer, same as FwData.
- **Values in those columns are joined with a newline**, not a space, so a query cannot match across two examples or two definitions. A search box cannot produce a newline. Checked: ICU treats newline as a real character (`"one\ntwo"` does not contain `"onetwo"`), while U+001F, the obvious alternative, is ignorable and would let matches span values.
- **Excluding core matches is cheap.** An entry can only be a core match if the index has the query in a core column, so the JSON checks of the core fields run only for rows that a core-column MATCH also returns. For the most-used word at 50k entries that is 1 row out of 19,655.
- **The interceptor also reacts to `ExampleSentence` changes** (create, update, delete): it maps the example's sense to its entry and re-indexes that entry. Both entry points need it (`OnProjectedEntitiesChanged` and the EF `SavingChanges` path).
- **Loading an entry with its examples must be a split query.** The first prototype used `.Include(Senses).ThenInclude(ExampleSentences)` as one query. EF turns that into a join on a `(Sense LEFT JOIN ExampleSentence)` subquery, which SQLite builds in full on every call. Every write, of any kind, went from 16 ms to 144 ms at 10k entries and from 50 ms to 856 ms at 50k. `AsSplitQuery()` fixes it. This is the regression to guard against in review and in tests.

### 7. FwData implementation

- `EntrySearchPredicate` gains the second scope behind the same 3-letter rule: the entry matches in `sense.Definition`, `example.Example` or `translation.Translation` (each through the existing `SearchValue`: ICU, skips audio) and does not match today's core predicate.
- `ApplyRoughBestMatchOrder` puts definition matches before example matches. Everything else in the sort is untouched.
- It stays a scan, like all FwData search. The second query reads every example of every entry through LCM: about 2 to 3 s at 50k entries, against 1.1 to 1.5 s for the core scan. It runs only after the click, and never beside a core query: it is a background query, and stops at the next entry when one arrives (Decision 11).

### 8. Viewer and demo API

- `EntriesList.svelte` owns the expansion state and a second `EntryLoaderService` for the second section. The loader already does counts, batches of 50, resets on entry events and index lookups; the second instance differs only in the scope it sends. The virtual list gets its rows from both: core rows, the "Add to dictionary" row, the action row or the section heading, then the second section's rows.
- The first loader is not touched by the expansion: no reset, no new keys, so the first section does not flicker or move and scroll position is kept.
- Scrolling to the selected entry and "select next entry" look in the first loader, then in the second with the row offset.
- The second loader and the background count talk to the API through `otherFieldsApi`, which asks again when the backend stopped a query for a core read (Decision 11). The viewer does not have to order its requests.
- The background count: after the first loader reports its count, and only for a `crdt` project (`projectContext.projectType`), one `CountEntries` call with the other-fields scope and `CountLimit: 101`.
- The match line: see Decision 8a.
- `in-memory-demo-api.ts` implements the scope, the 3-letter rule and the order, so UI tests see the real behavior.
- `SearchFilter.svelte`, `BrowseView.svelte` and project storage are not changed.
- Pickers and the duplicate check keep core search.

### 8a. The match line: one generic rule, in the viewer

A result row should show why it is a result. Today it often does not, in the core results too. The simple row shows one headword and the first sense's definition or gloss, but search also matches forms in other writing systems, glosses in other analysis languages and glosses of later senses. The preview row shows more, but only the writing systems and fields of the current view, and only the first translation of an example. In the demo project a search for "water" lists an entry whose row reads "pour"; the match is the second sense's gloss, "to water".

The rule, the same for every row, in both sections and both list modes:

1. **Trigger: the rendered row contains no match.** This is read off the row's rendered text with the function the highlighter already uses (`findSearchMatchRanges`). No highlight range in the row means the row does not show why it matched.
2. **Then** walk the fields the row's section searches, in a fixed order, and show the first value that matches as one line: field name, writing-system abbreviation, the text with the match highlighted.

**Why the trigger is the rendered text.** The first version of this decision computed "what the row shows" from the entry (headword plus sense preview) and left preview mode out, because that row's rendering rules are long. Reading the rendered text needs none of those rules, so one check covers:

- the simple row and the preview row;
- writing systems the current view hides;
- custom views that hide fields;
- anything a row stops or starts showing later (the second translation of an example, which the preview row does not render today, is caught without anyone listing it).

It is also the general answer to "search matched a field this view hides": the entry is listed, and its row says which field and writing system matched. The candidates in step 2 are every searched field in every non-audio writing system, whatever the view shows, because that is what search matches on.

| Detail | Decision |
|---|---|
| Where it is computed | In the viewer. The row has the whole `IEntry`, senses and examples included. No backend or API change, and FwData gets it for free |
| Trigger | `findSearchMatchRanges` over the row's content finds nothing. The match line itself sits outside the checked element, so it cannot switch itself off. In the real change the highlighter reports its range count for the row instead of the row walking its text a second time |
| What does not count as shown | text marked `data-no-search-highlight` (labels, writing-system abbreviations, and a definition preview in section 1, see Decision 10): the highlighter skips it, so the trigger does too |
| Matching | The shared `findTextMatches` helper with the highlighter's options (`matchDiacritics`), so the line and the highlight cannot disagree with each other |
| Fields, section 1 | lexeme form, citation form, gloss |
| Fields, section 2 | definition, example sentence, translation |
| Order | By field in the order above (the ranking order), then by sense, then by example, then by writing system in project order. The first match wins; one line per row, never more |
| Writing systems | Every non-audio vernacular writing system for forms and example sentences, every non-audio analysis writing system for glosses, definitions and translations |
| Lexeme form | matched with the query without morph tokens, as the backend does |
| Label | the field's existing label and the writing system's abbreviation, marked `data-no-search-highlight` |
| Layout | The label is inline and the text flows on from it, wrapping to the full width of the row. The whole line is clamped to 2 lines |
| Long values | Up to 80 characters: the whole value. Longer: a window that starts up to 24 characters before the match, moved to a word boundary, with an ellipsis at a cut start; the clamp cuts the end. 24 keeps the match inside the two visible lines on a narrow list. Cuts never fall inside a combining sequence or surrogate pair |
| Dictionary preview mode | Same rule. Most preview rows show their match and get no line |
| Rows without a search | nothing is computed |

Why this is not complicated: the trigger is one call to an existing function, and the walk is one pure function of (entry, query, field list, writing systems), about 60 lines in the prototype (`entry-match-line.ts`), with no state and no new data. A table of unit tests covers it. The cost is per rendered row, and the list is virtualized.

Limit: the trigger sees text that is in the page, not text the eye can see. If a row ever clamps or truncates its own content, a match in the cut part would count as shown. No row does that today (the match line is the only clamped element, and it is outside the check).

### 8b. Keeping the viewer's matching and the backend's in step

The backend decides which entries are results. The viewer decides, separately, what to highlight and what to put on the match line. They use different code: ICU comparison in C# (and an FTS pre-filter in LcmCrdt), string folding in TypeScript. This is already true of highlighting today; the match line leans on it more.

**What a disagreement looks like.**

| Case | What the user sees | Decision |
|---|---|---|
| The backend lists an entry; the viewer finds no match anywhere in it | The row as it is today: no highlight, no match line | Show nothing. A generic "matched in another field" line says nothing the list does not already say, cannot be acted on, and would appear exactly when our code is wrong. In development builds, log a warning with the entry id and query, so drift is noticed by us |
| The viewer highlights text the backend did not match on | A highlight on a real occurrence of the query in a field the section covers. The entry is still a correct result, for another reason | Accept. The field lists per section and `data-no-search-highlight` on text the section does not cover keep this to folding differences only |
| The viewer picks a different field from the one the backend matched | The match line shows a real match in a searched field, possibly not the one that ranked the entry | Accept. Both are matches |

In no case is an entry shown or hidden wrongly: the viewer never filters.

**A shared fixture found real differences.** The prototype has a fixture of (text, query, matchDiacritics, expected) cases, run by a C# test against `ContainsDiacriticMatch` and by a vitest test against `findTextMatches`. Of 32 cases the two agree on 24. The 8 where the viewer differs today:

| Text / query | Backend (ICU) | Viewer | Likely to meet in real data |
|---|---|---|---|
| đa / da, søt / sot, łan / lan | match (a stroke counts as a diacritic) | no match | yes: Vietnamese, Scandinavian and Polish orthographies, and languages that borrow those letters |
| straße / strasse | match | no match | in German glosses |
| ﬁsh (ligature) / fish | match | no match | pasted text |
| soft hyphen or zero-width joiner inside a word | match (ignored) | no match | pasted text, some scripts |
| the same combining marks in a different order, with "Match diacritics exactly" | no match | match | rare |

- These are all of the first kind above: the entry is listed and the row shows no highlight. They exist in today's highlighting.
- They are fixable in `text-match.ts` (fold stroke letters and sharp s, drop default-ignorable characters), and the fixture then proves it. That is a small separate change; this proposal does not change the highlighting code.
- Separately, LcmCrdt's FTS pre-filter does not fold đ, ø or ł either, so for a search of 3 or more letters LcmCrdt itself will not find "đa" by "da" where FwData does. That is a backend-to-backend difference that exists today, outside this proposal; the same fixture can pin it.

**Guards, in order of value for cost.**

1. **The shared matcher fixture** (prototyped): one JSON file in the viewer's source, read by a C# theory in `MiniLcm.Tests` and a vitest test. "matches" records the backend's answer. A case where the viewer is known to differ carries a reason, and the vitest test asserts that it still differs, so both closing a gap and opening one fail a test until the fixture is updated.
2. **A shared result fixture**: a small set of entries, queries and expected result ids per section, as JSON. The C# conformance test (`SearchExtraFieldsTestsBase`) loads it for its data and expectations; a vitest test runs `findEntryMatchLine` on every expected (entry, query) pair and asserts a match is found. That is the "every backend result has a client-side explanation" check, on data both sides share, covering which fields and writing systems are searched and the morph-token rule.
3. **A Playwright test on the demo project**: for a few searches, every listed row has a highlight or a match line. It checks the trigger and the wiring, not the real backends.
4. **The development-build warning** above.

**Should the backend return the matched field instead?**

| | Viewer finds it (recommended now) | Backend returns it |
|---|---|---|
| Folding drift on the match line | possible; guarded by the fixture | none |
| Folding drift on highlighting | possible | still possible: highlighting visible text stays in the viewer unless the backend also returns character offsets for every shown field |
| API | none | `SearchEntries` returns `Entry` today; needs a wrapper result or a side field, through `MiniLcmJsInvokable`, the REST routes, the typings, LfClassic and the demo API |
| LcmCrdt | none | Not in SQL: which sense, example and writing system matched is not something the FTS query can return cheaply. It would be a C# pass over each loaded page of 50 with the same ICU function, a few hundred string comparisons |
| FwData | none | the same C# pass |
| Demo API (TypeScript) | uses the shared helper | needs a TypeScript matcher anyway |
| "Does the row already show it?" | viewer | still the viewer: the backend does not know what a view renders |

Verdict: not now. It removes one of the two places the viewer matches text and none of the reasons the viewer needs a matcher, for an API change through six layers. It becomes worth it if the fixture shows differences that cannot be closed in TypeScript (script-specific ICU behavior). The design leaves room: the match line takes (field, writing system, text) from one function, and that function could later prefer a backend-supplied answer.

### 9. Always index examples, do not index on demand

The index is built for every project, whether or not the second section is ever opened.

- On-demand indexing needs a per-device "examples are indexed" state, a reindex when the action is first used, and an interceptor that behaves differently per state. That is more states and more ways for the index to be wrong.
- The price is storage: about 0.7 KB of database per example (trigram index plus stored text). The synthetic 50k-entry project, with 97k examples, grows from 137 MB to 206 MB. A project with few examples grows by little.
- If that proves too much on phones, the fallback is a word tokenizer for the two new columns in a second table. See [Alternatives](#alternatives-rejected).

### 10. Highlighting follows coverage

The UX review said to highlight only what search covers. With two sections, coverage is a property of the section a row is in:

| Row is in | Highlight |
|---|---|
| Section 1 (core results) | headword, lexeme form, citation form, gloss |
| Section 2 (definitions and examples) | definition, example sentence, translation, including the match line |

- The entry list row shows a definition before a gloss. In section 1 that preview should carry `data-no-search-highlight` when it is a definition: search did not match on it there. In section 2 it is highlighted. Today it is highlighted everywhere.
- A section 2 row never has a core match, so highlighting its headword or gloss cannot happen by construction.
- Only the lexeme form is matched without morph tokens. The extra fields use the query as typed.
- The match line (Decision 8a) is highlighted by the same highlighter; its label is not.

The highlighting code itself is not changed by this proposal. The viewer prototype reuses it as is, so its screenshots show today's rule in section 1.

### 11. The second section's queries never delay the core search

A hard requirement: the second section's page query and its counts (the capped background count included) must never block or delay the core query. This is a property of the backend, enforced per project. It does not depend on the viewer sending requests in a good order.

**What the code does today** (develop; line numbers are in `backend/FwLite` and `frontend/viewer/src` of the main checkout):

| Layer | Finding | Where |
|---|---|---|
| Viewer | A reset sends the count and the first page together (`Promise.all`). A change of the search text is debounced 300 ms. A stale answer is dropped by a generation check, but its request is never cancelled: nothing in the viewer can cancel a call. Calls are not queued or serialized in the viewer. | `lib/services/entry-loader-service.svelte.ts:51`, `:155`, `:160`; `lib/utils/time.ts:5` |
| Viewer to .NET | Every API call is `invokeMethodAsync` on a `DotNetObjectReference`. The call carries no cancellation handle. | `lib/services/service-provider-dotnet.ts:69` |
| JS interop | Each `[JSInvokable]` entry read returns `Task.Run(...)`: the work leaves the Blazor dispatcher at once and runs on the thread pool. So calls run in parallel; nothing queues them. Both hosts (MAUI `BlazorWebView`, FwLiteWeb's interactive server components) use these same methods. | `FwLiteShared/Services/MiniLcmJsInvokable.cs:119`, `:137`; `FwLiteMaui/MainPage.xaml:8`; `FwLiteWeb/FwLiteWebServer.cs:52` |
| REST host | `MiniLcmRoutes` calls the same API per request, also in parallel. The viewer does not use it. | `MiniLcmWeb/MiniLcmRoutes.cs:100`, `:108` |
| API | No read method of `IMiniLcmReadApi` takes a `CancellationToken`. | `MiniLcm/IMiniLcmReadApi.cs` |
| LcmCrdt | Every read creates its own repository and `DbContext`, so each call has its own pooled SQLite connection. No lock or semaphore surrounds reads. | `LcmCrdt/MiniLcmImp/CrdtEntryApi.cs:25`, `:36`, `:45`, `:51`; `LcmCrdt/LcmCrdtKernel.cs:74`, `:146`, `:171` |
| SQLite | Project databases are in WAL mode (checked on the benchmark's project file, which `CrdtProjectsService.CreateProject` made: `PRAGMA journal_mode` answers `wal`; EF Core creates SQLite databases that way). Readers do not block each other or a writer. The ICU `contains` function is registered per connection. | `LcmCrdt/Data/CustomSqliteFunctionInterceptor.cs:62` |
| SQLite driver | Microsoft.Data.Sqlite does its work synchronously, also behind the async methods. A running query holds its thread until it ends, and a `CancellationToken` given to EF or linq2db is only looked at between calls, so it cannot stop a statement that is running. | Microsoft.Data.Sqlite's documented behavior |
| FwData | `CountEntries` and `SearchEntries` scan LCM synchronously on the calling thread. No lock surrounds reads; `FwDataFactory` locks only when a project is opened or closed. | `FwDataMiniLcmBridge/Api/FwDataMiniLcmApi.cs:972`, `:1021`; `FwDataFactory.cs:71`, `:136`, `:155` |

So nothing blocks the core query outright: no lock, no queue, no shared connection. But nothing protects it either. What it shares with a heavy query is the CPU and the thread pool, and that turned out to matter:

- **CPU.** With one section-2 load running, the core query at 50k entries took 11 ms instead of 6.6 ms on four cores, and 24 ms instead of 18 ms on one core.
- **Stale requests pile up.** A request that the viewer has dropped keeps running. With four stale section-2 loads the core query took 23 to 54 ms on four cores. On one core its worst case was 1.3 s.
- **The thread pool.** Each running SQLite or LCM query holds a pool thread. With eight stale loads on four cores one core query took 0.87 s; the likely cause is that the pool had no thread free ([Measurements](#the-core-query-beside-the-second-sections-queries)).
- **FwData scans slow each other down** even with cores to spare: 1.06 s became 1.34 s beside one section-2 load and 3.4 s beside four. On one core 1.5 s became 3.0 s and 5.9 s.

**The mechanism.** One `BackgroundQueryGate` per open project. Entry reads are *foreground*: `CountEntries`, `SearchEntries`, `GetEntries`, `GetEntry`, `GetEntryIndex`. A read in the other-fields scope is *background*.

```mermaid
sequenceDiagram
    participant V as Viewer
    participant G as Gate (per project)
    participant B as Background thread
    participant P as Thread pool
    V->>G: other-fields page (background)
    G->>B: start, no foreground read in flight
    V->>G: core count + page (foreground)
    G-->>B: cancel
    G->>P: run at once, never waits
    B-->>V: stopped (null)
    V->>G: other-fields page again
    Note over G: held, no thread used,<br/>until the core read is done
    P-->>V: core results
    G->>B: start
    B-->>V: other-fields results
```

1. **A foreground read never waits.** Entering the gate takes a lock for a few instructions and cancels a token. It does not wait for the background query to stop.
2. **A foreground read stops every background query**, running or queued, that was requested before it.
   - LcmCrdt: the background read installs a SQLite progress handler on its own connection, which SQLite calls every 1,000 VM instructions from the query's own thread; it returns "stop" once the token is cancelled. A plain `sqlite3_interrupt` from another thread can be lost when it lands just before the statement starts; polling cannot. The connection is held open for the whole read and the handler is removed before it returns to the pool.
   - FwData: the predicate and the sort key check the token at every entry.
3. **A background query starts only when no foreground read is in flight.** It waits without holding a thread.
4. **Background queries run one at a time, on a thread of their own**, never on the thread pool. So background work can occupy at most one core and no pool thread, whatever any client sends.
5. **The caller asks again.** A stopped query throws `OperationCanceledException`. The JS-invokable layer turns that into "no answer", and the viewer asks again while the search text is still the one it asked for; a request for an older search text gives up. Asking again costs nothing while the core read runs (point 3).

What this guarantees, for every host and whatever the viewer does: **while a foreground read runs, no background query is running**, apart from the moment it takes one to stop. That moment is the limit of the guarantee. It measured under 2 ms (median; worst 12 ms), and on a single core it cost the core query 0.3 to 1.4 ms. On four cores no cost showed. An exact zero would need the background query never to be running when a keystroke arrives, and nobody can know that in advance.

**Measured** (50k entries; core query = count + first page, issued 10 or 50 ms after the load started; full tables under [Measurements](#the-core-query-beside-the-second-sections-queries)):

| Core query, median (max) in ms | Idle, same pause | Section 2 load running | 4 stale section 2 loads |
|---|---|---|---|
| LcmCrdt, 4 cores, before | 6.6 (12.9) | 11.3 (22.2) | 23.3 (46.3) |
| LcmCrdt, 4 cores, with the gate | 6.2 (11.1) | 6.4 (10.6) | 6.6 (8.4) |
| LcmCrdt, 1 core, before | 18.5 (22.1) | 23.6 (41.6) | 43.2 (76.2) |
| LcmCrdt, 1 core, with the gate | 8.2 (11.7) | 9.0 (10.7) | 8.9 (15.0) |
| FwData, 4 cores, before | 1,055 (1,087) | 1,337 (1,944) | 3,409 (3,720) |
| FwData, 4 cores, with the gate | 1,075 (1,108) | 1,061 (1,104) | 1,044 (1,121) |
| FwData, 1 core, before | 1,480 (1,713) | 2,994 (3,811) | 5,935 (9,239) |
| FwData, 1 core, with the gate | 1,479 (1,545) | 1,451 (1,590) | 1,479 (1,518) |

**Decisions that follow.**

- **The gate lives in the backend, not in the viewer.** A viewer rule ("send the heavy query only after the core query returned") cannot hold: the next keystroke's core query arrives while the previous heavy query still runs, and the viewer cannot cancel it. The prototype's two loaders in fact send both on the same debounce tick.
- **Stop, do not pause.** A paused query keeps its thread and its read transaction. Paused stale queries would pile up across keystrokes and all resume in the first idle moment.
- **No separate read connection or pool is needed.** LcmCrdt already gives each read its own connection, and WAL lets them run together. The contention was CPU and threads, which a second pool would not change.
- **No priority semaphore in front of the core query.** Anything the core query waits on is a way to delay it. The gate only ever makes background work wait.
- **Thread priority is not relied on.** Lowering the background thread's priority would shrink the stop moment's cost further, but .NET does not apply thread priorities on every platform FW Lite runs on. Not measured, not part of the guarantee.
- **FwData keeps the second section on request, under the same gate.** The scan stops at the next entry when a core read arrives, so the 2 to 3 s scan no longer delays the core scan (table above). There is still no background count on FwData (Decision 2); that is about wasted work, not about delay. One consequence to accept: on FwData the core query itself takes about 1 s at 50k entries, so while the user types with the section open, the second section fills only after typing pauses for longer than the debounce plus the core scan plus its own 2 to 3 s. If that proves annoying, the fallback is to close the section on edit for FwData projects; it is a viewer-only change.
- **Which calls are foreground is a judgement.** The prototype makes the five entry reads foreground. The feature PR should make every `IMiniLcmApi` call other than a background query foreground (writes too), in one wrapper, so that no later call can be forgotten. In WAL mode a background read does not block a write, so today this is about CPU only.
- **`GetEntryIndex` in the other-fields scope is background too** (it is the same heavy query). The prototype answers -1 ("not found") when it is stopped; the feature PR should give it the same "no answer" as the other two.

**What it costs the second section.** Its count and page now run one after the other instead of side by side: at worst about 540 ms (the two measured times added up, not measured together) instead of 390 ms for the most-used word at 50k entries, and unchanged (about 25 ms) for a typical one. A query that is stopped starts again from the beginning.

**Not covered.** Sync, entry writes, the first-open index rebuild and garbage collection can slow a core query today and still can. The gate is about the queries this proposal adds.

## Alternatives rejected

| Alternative | Why not |
|---|---|
| A switch in the Filters popup and one query over all fields (the first version of this proposal) | Hidden at the moment of need; needs a hint; floods Headword order; with the switch on every page of core results costs the union query (up to 520 ms at 50k where the core query costs 9 ms); stored state. Decision 2. |
| Both the list action and a switch | Two triggers and an "always on" state to test and explain, for a need the per-search expansion covers. Viewer-only to add later. |
| Load the second section in the background for every search | Up to 340 ms per search at 50k for common words, 2 to 3 s on FwData, and the list grows after the results have appeared. Decision 2. |
| Load it automatically only when the core results are few or none | The same search behaves differently from one keystroke to the next; the count row covers the case. |
| A full count in the background | 130 to 210 ms for common words at 50k, where the capped count costs 5 to 8 ms. |
| A background count on FwData too | A full scan whenever there are few or no matches, which is when the answer matters most. |
| A match line computed by the backend (FTS `snippet()`, or a field name in the result) | Decision 8b weighs it. Not now: an API change through six layers that still leaves the viewer needing its own matcher. FTS snippets follow FTS folding, not ICU. |
| Deciding "the row already shows it" from the entry and the view's writing systems | Repeats each row's rendering rules, and misses whatever they change later. Reading the rendered text covers both modes and custom views with one check. |
| A generic "matched in another field" line when the viewer finds no match | Appears only when our code is wrong, and tells the user nothing. |
| A match line for section 2 only | The core results have the same gap today; the generic version costs one parameter. |
| One query with core results ranked first, and a divider at the core count | One loader, but every page of core results then costs the union query, and the first section reloads when the user expands. |
| A separate action or scope for definitions without examples | Kept as one action for now. The section already lists definition matches before example and translation matches, and each row's match line says "Definition" or "Example", so a user who wants definitions finds them first and can tell them apart. Example noise mostly affects very common words. The scope enum can gain a narrower value later without breaking a caller. **Signal to watch for:** users reporting that example matches bury the definition matches they wanted. |
| Always on, all fields | Floods the list and the pickers; cost follows result count. |
| Definition always on in the core results, examples on request | Changes results and counts for every user and caller. "the" goes from 76 to 31,147 results. |
| Extra fields for 1 and 2 letter queries too | A scan of every example (0.93 s at 50k) that returns most of the dictionary. Decision 3. |
| Only extend the existing field filter (add Definition, Example, Translation to `FieldSelect`) | No index needed, and the backend maps exist already. But it scans: 0.18 to 1.05 s per page at 50k entries, even for a query with no match. No ranking, one field at a time. Fine as a separate small addition for precise filters ("example starts with"), not as the answer here. |
| A second FTS table for examples | Leaves core search exactly as it is (the single-table design costs it up to 0.6 ms, and 4 ms in the worst case measured). Costs a second table to keep in sync, a second "is it missing" check and a query over two FTS tables. Worth revisiting only if that 4 ms matters. |
| One FTS row per example | Would tell which example matched, but multiplies rows (97k more at 50k entries) and needs a join back to the entry for every hit. The viewer can find the matching example itself. |
| Post-filter extra fields on `Sense`/`ExampleSentence` JSON | Joins and JSON parsing per candidate. The search record already holds the plain text. |
| Trust the FTS match, no post-filter | FTS5's diacritic folding is not ICU's, and it cannot do "Match diacritics exactly". LcmCrdt and FwData would disagree. |
| Word tokenizer (`unicode61`) for the new columns | Index about a third the size, but matches whole words and prefixes, not substrings. Different rules from core search, from FwData and from highlighting. The fallback if index size becomes the problem. |
| Index examples only once the action is used | Decision 9. |
| bm25 weights for tiers | Decision 4. |

## Pre-Flight Check

Every component in the chain, in dependency order. 🔴 marks FwLite critical areas.

**Prerequisite PR A: column filter on the core MATCH**

| Component | Change |
|---|---|
| 🔴 `LcmCrdt/FullTextSearch/EntrySearchService.cs` | `FilterInternal` builds `{Headword LexemeForm CitationForm Gloss} : "query"` |
| `LcmCrdt.Tests/FullTextSearch/EntrySearchServiceTests.cs`, `MiniLcmTests/QueryEntryTests.cs` | existing tests must pass unchanged; add a test that a definition-only hit is not a candidate |

Behavior change to be aware of: today an entry whose FTS hit is in `Definition` only can still pass the post-filter through a field the index does not hold (a gloss in a writing system that is not registered as an analysis writing system). With the column filter it is no longer found by a 3-letter query. That is an accident of today's code, not a designed result, but call it out in the PR.

**Prerequisite PR B: find the search row without a scan**

| Component | Change |
|---|---|
| 🔴 `LcmCrdt/Migrations/` | new table `EntrySearchRowId(EntryId primary key, RowId)`, filled from the existing search table |
| 🔴 `EntrySearchService.cs` | `InsertOrUpdateEntrySearchRecord`, `RemoveSearchRecord`, bulk remove and `RegenerateEntrySearchTable` go through the mapping; delete by `rowid` |
| `LcmCrdtDbContext.cs`, model snapshot | the new table |
| Tests | `EntrySearchServiceTests`, `RegenerateHarmonySnapshotsTests`, `BulkCreateEntriesTest` |

**Feature PR**

| Layer | Component | Change |
|---|---|---|
| 🔴 MiniLcm | `IMiniLcmReadApi.cs` | `CountLimit`; the scope enum and its property on `FilterQueryOptions`, carried by `Normalized()` of all three option records; `SearchQuery.SupportsExtraFields` |
| MiniLcm | `Normalization/MiniLcmApiQueryNormalizationWrapper.cs` | nothing if `Normalized()` carries the property; verify |
| 🔴 LcmCrdt | `FullTextSearch/EntrySearchRecord.cs` | `Example`, `Translation` |
| 🔴 LcmCrdt | `Migrations/` | drop and recreate the FTS table with the two columns and the rank config; see [Migration](#migration-and-reindex-plan) |
| 🔴 LcmCrdt | `FullTextSearch/EntrySearchService.cs` | record building, newline separator, the other-fields query and its order, regenerate loads examples |
| 🔴 LcmCrdt | `FullTextSearch/UpdateEntrySearchTableInterceptor.cs` | example changes, split-query loads, both entry points |
| 🔴 LcmCrdt | `Data/MiniLcmRepository.cs` | `CountLimit` in `CountEntries`; pass the scope in `FilterEntries`; empty result for a short query in the other-fields scope; `GetEntryIndex` copies the scope into its `QueryOptions` |
| LcmCrdt | `Data/Filtering.cs`, `Data/Sorting.cs` | none: short queries never search extra fields. The other-fields query with Headword sort goes through the normal sort |
| 🔴 FwDataMiniLcmBridge | `Api/FwDataMiniLcmApi.cs`, `Api/Sorting.cs` | predicate and rank; `CountLimit` |
| LfClassicData | `LfClassicMiniLcmApi.cs` | none; it ignores the option, as it ignores `MatchDiacritics` |
| FwLiteProjectSync | none | sync does not search. Confirm no caller passes the new scope |
| FwLiteShared | `TypeGen/ReinforcedFwLiteTypingConfig.cs` | make the new property optional in TS like `MatchDiacritics`; rebuild to regenerate `generated-types/` |
| MiniLcm | new `BackgroundQueryGate.cs` | the gate of Decision 11; one per open project |
| 🔴 LcmCrdt | `MiniLcmImp/CrdtEntryApi.cs`, `Data/MiniLcmRepository.cs`, `LcmCrdtKernel.cs` | entry reads enter the gate; other-fields reads run through it on an interruptible connection (`Interruptible`); register the gate per project |
| 🔴 FwDataMiniLcmBridge | `Api/FwDataMiniLcmApi.cs` | the same, with the token checked per entry in the predicate and the sort key |
| FwLiteShared | `MiniLcmJsInvokable.cs` | two new methods, `CountOtherFields` and `SearchOtherFields`, that answer null when the query was stopped; `GetEntryIndex` likewise for the other-fields scope |
| MiniLcmWeb | `MiniLcmRoutes.cs` | no signature change (the option rides on the existing options object); verify binding. The REST host makes an API per request, so the gate must be resolved per project there, not per request |
| Viewer | new `project/browse/other-fields-api.ts` | the second section's view of the API: asks again when stopped, gives up when the search text has moved on |
| Viewer | `project/demo/in-memory-demo-api.ts` | same scope, rule and order |
| Viewer | `project/browse/EntriesList.svelte` | expansion state, background capped count, second loader, row model (action row, section heading, second-section rows), empty state, scroll-to-entry and select-next across sections |
| Viewer | `lib/services/entry-loader-service.svelte.ts` | optional scope in its query dependencies |
| Viewer | `project/browse/EntryRow.svelte` | the match line; `data-no-search-highlight` on a definition preview in section 1 |
| Viewer | new `project/browse/entry-match-line.ts` | the match-line function and its snippet helper |
| Viewer | `lib/utils/search-highlight.ts` | report the range count of a row to its caller (a small addition; the matching is unchanged) |
| Viewer + MiniLcm.Tests | new `lib/utils/text-match.fixture.json`, read by a vitest test and a C# test | the shared matcher fixture; later the shared result fixture |
| Viewer | `tests/pages/entries-list.component.ts` and other row locators | the list now has rows that are not entries; check locators that count rows |
| Viewer | `SearchFilter.svelte`, `BrowseView.svelte`, project storage | none |
| Viewer | locale catalogs | new strings (i18n extract) |
| Docs | `docs/site/fw-lite/` | user docs do not describe search fields today; add a short note where searching is described, per `docs/site/AGENTS.md` |
| Tests | see [Test plan](#test-plan) | |

No change to: CRDT change types, model versions, snapshots, Harmony, the lexbox server, FwHeadless.

## Migration and reindex plan

FTS5 tables cannot add a column, so the table is recreated.

1. One EF migration, raw SQL: `DROP TABLE EntrySearchRecord`, `CREATE VIRTUAL TABLE` with the seven columns, set the rank config. The table is `ExcludeFromMigrations`, so the model snapshot needs no schema change beyond the two properties.
2. The table is now empty. `CurrentProjectService.MigrateDb` already calls `RegenerateIfMissing` after migrating, which sees the count mismatch and rebuilds. This is the pattern migration `20260512104451_RegenerateSearchTableForMorphTypes` used.
3. Cost, once per project per device, on the first open after the update: a full rebuild. Measured 1.7 s at 10k entries and 9.3 s at 50k (today's rebuild: 1.3 s and 5.2 s). It blocks the project from opening, as it does today when the table is rebuilt. Phones will be slower; see [Could not measure](#could-not-measure).
4. An empty project has nothing to rebuild.
5. Sync is not involved. Each device rebuilds its own index from its own projected tables. Devices on different app versions keep syncing normally.
6. An older app version opening a migrated database is the same situation as with any migration. If it did run, the old code would still work against the wider table (it names its columns), only slower.
7. FwHeadless runs the migration (an empty table swap) but registers no search service, so it rebuilds nothing.
8. If prerequisite PR B has not shipped separately, its mapping table goes into the same migration, so projects rebuild once, not twice.

Rollback: remove the action row. The index columns can stay unused, as `Definition` has been until now.

## Test plan

Written first where they pin a fix (coding standard: failing test before the fix).

**Conformance (`MiniLcm.Tests`, run by `LcmCrdt.Tests` and `FwDataMiniLcmBridge.Tests`)**: the prototype has `SearchExtraFieldsTestsBase` with 12 tests, passing on both implementations:

- default search finds core fields only
- the other-fields scope returns only entries with no core match, definition matches first; core results followed by it equal the union, with no entry in both
- with Headword sort the other-fields scope is alphabetical
- the other-fields scope returns nothing for 1 and 2 letter queries
- `CountLimit` caps the count and leaves smaller counts alone
- (first design, still in the prototype) each flag adds its fields to one union query, ranked headword, gloss, definition, example, translation
- `MatchDiacritics` applies to the extra fields
- 1 and 2 letter queries never use extra fields
- a match cannot span two values (two examples; an example and its translation)
- editing, deleting and creating an example changes what search finds
- every case also checks `CountEntries` equals the result count

To add: descending order; `GetEntryIndex` in the other-fields scope; a gridify filter combined with the scope; an audio writing system value in an example is not matched; a rich-text example with several spans matches across spans; an entry matching both gloss and example is in the core results only; combining-mark queries around the 3-letter boundary.

**LcmCrdt**

- `EntrySearchServiceTests`: record content for examples and translations; the newline separator; the column filter (a definition-only or example-only hit is not returned by core search).
- Interceptor: example create, update, delete, move; sense delete with examples; entry delete; the EF `SaveChanges` path with a tracked sense keeps its examples in the record.
- Migration: a database at the previous migration, with entries, opens and searches by example after migrating.
- `RegenerateHarmonySnapshotsTests`: unchanged behavior.
- **Write-cost guard**: a test in the `Performance` collection that updates a gloss and an example on a project of some thousand entries and asserts a per-write bound. This is the test that would have caught the `ThenInclude` regression.
- **Query-cost guard**: extend `QueryEntryTests.QueryPerformanceTesting` (or a sibling) with entries that have examples, asserting core search time with the examples indexed.

**The gate (Decision 11)**

- `BackgroundQueryGateTests` (prototype, 6 tests passing): a foreground read stops a running background query; it stops a queued one; it never waits, even for a background query that ignores its token; a background query starts only once the foreground read is done; background queries run one at a time and off the thread pool; a stopped query can be run again.
- LcmCrdt (prototype, passing): an interruptible read stops when its token is cancelled, and the pooled connection is usable afterwards.
- To add, conformance for both implementations: a background search that is running when a core search arrives is stopped and the core search returns the right results; the same for the capped count and `GetEntryIndex`.
- To add, a guard in the `Performance` collection: with a section-2 load running on a project of some thousand entries, the core query's time stays within a bound of its idle time.
- Viewer (prototype, vitest, 4 tests passing): `otherFieldsApi` asks again when stopped, gives up when the search text has moved on, and passes other calls through.

**FwData**: the conformance tests cover it.

**Viewer**: vitest for the demo API scope and order and for the loader sending the scope. The shared matcher fixture and the shared result fixture of Decision 8b. A table of vitest cases for the match-line function: each field; field order; a later sense; a writing system the view hides; an audio writing system skipped; the lexeme form with a morph-token query; `matchDiacritics` on and off; snippets (short value, match at the start, in the middle, at the end, no spaces, combining marks at the cut). A component test for the trigger: a row that renders the match gets no line, a row that does not gets one, in simple and preview mode, with a view that hides the matching writing system, and with the label text containing the query. For the background count: the row shows the number, "More than 100" at 101, no row at 0, no call for an `fwdata` project, and a late answer for an earlier search text is ignored. Playwright UI tests (`task test:ui-standalone`), each asserting the action had its effect before going on: the action row appears only for 3 or more letters; clicking it shows the section with a demo entry found by an example, and the first section's rows are unchanged; editing the search keeps the section, clearing it removes it; the no-results state offers the action; selecting an entry in the second section and scrolling back to it works. `task verify`; `task check-generated`.

**Not to run locally**: anything needing the lexbox stack.

## Measurements

### Method

- **Harness**: `LcmCrdt.Tests/SearchBench/SearchFieldsBenchmark.cs` and `FwDataMiniLcmBridge.Tests/SearchFieldsBenchmark.cs` in the prototype worktree, with data from `MiniLcm.Tests/SearchBench/SearchBenchData.cs`. They run only when `SEARCH_BENCH_ENTRIES` is set:

  ```sh
  SEARCH_BENCH_ENTRIES=50000 SEARCH_BENCH_LABEL=proto SEARCH_BENCH_OUT=/tmp/out.csv \
    dotnet test backend/FwLite/LcmCrdt.Tests/LcmCrdt.Tests.csproj -c Release \
    --filter "FullyQualifiedName~SearchFieldsBenchmark.Measure"
  ```

- **Data**: synthetic and seeded, no real project data. Per 10,000 entries: 16,180 senses and 19,561 examples, 17,551 of them translated. At 50,000: 80,979 senses, 97,286 examples. Two vernacular writing systems (60% of entries have the second), two analysis writing systems. Glosses in both (70%), definitions on 80% of senses (5 to 14 words), examples of 5 to 11 words that contain their own headword. Words in running text are drawn with Zipf frequencies from the vocabulary (the headwords for the vernacular, about 6,000 words for the analysis language), so common words recur across many entries as they do in real text. Some vernacular words carry diacritics. This is on the heavy side for examples: many real projects have far fewer.
- **Database**: a SQLite file on disk, like the app (the usual test fixture is in-memory). Rows are bulk-inserted into the projected tables, then the search table is regenerated with production code.
- **What is timed**: the calls the viewer makes. `CountEntries(query, options)`, and `SearchEntries(query, options)` for the first page of 50 entries including loading their senses and examples. Through `CrdtMiniLcmApi`, not raw SQL.
- **How**: Release build. Each query and option set runs twice untimed, then 11 times; tables show the median in milliseconds. A full untimed pass precedes the first configuration.
- **Baseline**: two ways. "Released" is the unmodified code at the branch point, built from a clean copy of `HEAD` with the same harness and data. Inside the prototype process, switches emulate it (examples not indexed, no column filter); the two agree within 5% on every query, which is what lets the other prototype columns be compared with it.
- **Machine**: Linux x64 container, 4 cores, 15 GB RAM, .NET 11.0.0, bundled SQLite. One run per configuration. Treat differences under about 10% as noise.

### The two sections: core query and second query

First page of 50, median ms, result counts in brackets. "Released" is from the true `HEAD` run above it in time; the other columns are from one later run of the prototype (`SEARCH_BENCH_ONLY=sections`). The union query of the first design is shown for comparison.

50,000 entries, Best match order:

| Query | Released | Section 1: core query | Section 2: second query | Union query (first design) |
|---|---:|---:|---:|---:|
| 1 letter, "a" | 379 | 387 [43,450] | 1.7 [0] | not searched |
| 2 letters, "ka" | 393 | 406 [3,974] | 1.7 [0] | not searched |
| Headword, the most-used word in examples | 4.7 | 9.7 [1] | 334 [19,654] | 520 |
| Headword, used in about 200 examples | 4.8 | 6.0 [1] | 15.0 [209] | 17.6 |
| Headword, rarely used | 4.9 | 6.3 [1] | 7.4 [2] | 8.2 |
| Headword prefix, 3 letters | 13.7 | 12.2 [176] | 36.8 [1,317] | 49.3 |
| Gloss word, common | 39.2 | 31.0 [1,045] | 64.7 [2,148] | 103 |
| Gloss word, rare | 5.6 | 7.1 [1] | 11.1 [37] | 12.9 |
| "the" | 293 | 12.9 [76] | 342 [41,988] | 616 |
| "with" | 72.8 | 16.8 [320] | 194 [11,680] | 271 |
| Phrase, "of the" | 38.5 | 6.7 [0] | 118 [6,439] | 164 |
| No match | 3.1 | 3.5 [0] | 3.1 [0] | 5.1 |

- **Section 1 is the core query and nothing else.** It costs what the "core search" rows cost everywhere in this document, whether or not section 2 is open. In this run the fastest queries read about 1 ms slower than in the earlier run of the same configuration (6.0 against 5.2 ms); the viewer prototype's dev server and screenshots ran on the same machine during part of it, so treat that as noise.
- **Section 2 costs less than the union query did**, by a quarter to a half for large results, because it sorts on one tier key and never reads the core columns: 334 ms against 520 ms for the worst vernacular word, 342 against 616 ms for "the".
- **Typical words cost 7 to 15 ms** for the second query.
- **The worst cases stay near a third of a second**, and the user sees the core results first: 10 ms, then the section 334 ms later, where the first design showed nothing for 520 ms.
- **Short queries cost nothing**: the second query returns empty without touching the table.

Other views, 50,000 entries:

| Median ms | Section 1 | Section 2 | Union |
|---|---:|---:|---:|
| `CountEntries`, most-used word | 6.8 | 209 | 225 |
| `CountEntries`, word in about 200 examples | 3.1 | 7.1 | 6.6 |
| `CountEntries`, common gloss word | 15.5 | 44.5 | 42.4 |
| `CountEntries`, "the" | 5.1 | 201 | 154 |
| First page, Headword order, most-used word | 9.0 | 250 | 256 |
| First page, Headword order, common gloss word | 23.4 | 56.2 | 55.3 |
| First page, Headword order, "the" | 11.2 | 281 | 231 |

- The count of section 2 is no cheaper than the union count, and for "the" it is dearer (201 against 154 ms): excluding core matches costs more than it saves when nothing is sorted. The viewer runs the count and the first page together, so the section appears after the slower of the two: up to about 340 ms here.

10,000 entries, Best match order, first page:

| Query | Section 1 | Section 2 | Union |
|---|---:|---:|---:|
| 1 or 2 letters | 82 to 84 | 1.6 [0] | not searched |
| Headword, the most-used word in examples | 6.2 [1] | 97.7 [6,202] | 163 |
| Headword, used in about 50 examples | 5.3 [1] | 9.9 [50] | 12.0 |
| Gloss word, common | 11.4 [182] | 19.3 [447] | 26.0 |
| "the" | 8.2 [23] | 70.8 [8,417] | 130 |
| No match | 3.5 | 3.4 | 5.0 |

**The capped count** (`CountEntries` with the other-fields scope and `CountLimit`), median ms, from a third run (`SEARCH_BENCH_ONLY=sections SEARCH_BENCH_CAPPED=1`). A type check of the viewer ran on the same machine during part of the 50k run.

| 50,000 entries | Full count | Capped at 101 | Exists (cap 1) |
|---|---:|---:|---:|
| Most-used vernacular word [19,654] | 213 | 8.4 | 7.2 |
| Word in about 200 examples [209] | 7.3 | 4.9 | 3.5 |
| Rarely used word [2] | 4.9 | 4.7 | 4.3 |
| Headword prefix, 3 letters [1,317] | 21.4 | 4.1 | 3.0 |
| Common gloss word [2,148] | 46.7 | 7.9 | 5.7 |
| "the" [41,988] | 203 | 4.8 | 4.4 |
| "with" [11,680] | 129 | 5.7 | 4.4 |
| "of the" [6,439] | 82.5 | 7.0 | 5.9 |
| No match | 2.8 | 2.6 | 2.6 |
| No match, but every trigram exists | 3.0 | 2.7 | 2.7 |

At 10,000 entries the capped count is 2.5 to 4.6 ms for the same queries (full count: up to 58 ms).

The capped count for FwData is implemented in the prototype and covered by the conformance test, but not timed: with no or few matches it is the full scan measured in the [FwData](#fwdata) table.

FwData was not re-measured for the second query. Its cost is a scan with the extra-field checks, which the "+ both" column of the [FwData](#fwdata) table measures; excluding core matches adds the core check that the same column already includes.

### LcmCrdt: core search and the first design's union query, 50,000 entries

In this and the next two tables, "switch off" is the core query on the new index (section 1 of the recommended design) and "switch on" is the single union query of the first design. They are kept because they hold the comparison with the released code.

Median ms. Result counts in brackets where they change.

| Query | Released | Proposed, switch off | Proposed, switch on | Results off → on |
|---|---:|---:|---:|---|
| 1 letter, "a" | 379 | 386 | 383 | 43,450 (same) |
| 2 letters, "ka" | 393 | 400 | 401 | 3,974 (same) |
| Headword, the most-used word in examples | 4.7 | 8.9 | 521 | 1 → 19,655 |
| Headword, used in about 200 examples | 4.8 | 5.2 | 17.7 | 1 → 210 |
| Headword, rarely used | 4.9 | 5.4 | 8.3 | 1 → 3 |
| Headword typed without its diacritics | 4.7 | 5.2 | 7.9 | 1 → 3 |
| Headword, "Match diacritics exactly" | 4.8 | 5.3 | 7.9 | 1 → 3 |
| Headword prefix, 3 letters | 13.7 | 11.0 | 50.8 | 176 → 1,493 |
| Gloss word, common | 39.2 | 30.2 | 105 | 1,045 → 3,193 |
| Gloss word, rare | 5.6 | 6.4 | 13.1 | 1 → 38 |
| "the" | 293 | 11.9 | 619 | 76 → 42,064 |
| "with" | 72.8 | 16.1 | 266 | 320 → 12,000 |
| Phrase, "of the" | 38.5 | 6.2 | 163 | 0 → 6,439 |
| No match | 3.1 | 3.1 | 4.7 | 0 |
| No match, but every trigram exists | 3.2 | 3.2 | 4.8 | 0 |

Reading it:

- **Switch off, short queries**: unchanged. Same code path.
- **Switch off, 3 or more letters**: from 0.5 ms slower to 280 ms faster. The fastest queries (about 5 ms) pay 0.3 to 0.6 ms for the larger index. The one clear loss is the most-used vernacular word: 4.7 to 8.9 ms, because the index must walk its 19,655 example hits to discard them by column. Every query with common analysis-language text gets faster, because definition hits are no longer candidates.
- **Switch on**: cost follows the number of results. A specific word costs 8 to 18 ms. The worst cases, words that occur in a third to four fifths of all entries, cost 0.45 to 0.62 s, which is 1.2 to 1.6 times what a 1 or 2 letter search costs today.

Other views of the same runs:

| 50,000 entries, median ms | Released | Switch off | Switch on |
|---|---:|---:|---:|
| `CountEntries`, most-used word | 2.2 | 6.4 | 219 |
| `CountEntries`, word in about 200 examples | 2.3 | 2.7 | 6.6 |
| `CountEntries`, common gloss word | 23.9 | 14.5 | 43.1 |
| `CountEntries`, "the" | 277 | 4.6 | 156 |
| First page, Headword order, most-used word | 4.1 | 8.2 | 257 |
| First page, Headword order, common gloss word | 32.8 | 22.0 | 57.6 |
| First page, Headword order, "the" | 303 | 10.2 | 223 |

At 10,000 entries the same pattern holds at about a fifth of the cost: released 4.5 ms for a headword, 55.7 ms for "the"; proposed with the switch off 4.6 to 5.4 ms and 7.3 ms; switch on 11 ms for a word in 51 examples and 128 to 159 ms for the two worst cases.

### What each part of the design is worth (50,000 entries, first page, Best match)

| Configuration | Most-used headword | Common gloss word | "the" |
|---|---:|---:|---:|
| Released | 4.7 | 39.2 | 293 |
| Released index, column filter added (PR A alone) | 4.8 | 30.5 | 11.0 |
| Examples indexed, **no** column filter | 271 | 54.3 | 404 |
| Examples indexed, column filter (switch off) | 8.9 | 30.2 | 11.9 |
| Switch on, before the core-candidates step | 660 | 107 | 864 |
| Switch on, as proposed | 521 | 105 | 619 |
| Field filter scan on examples and translations (no index) | 741 | 1,033 | 821 |

- Indexing examples without the column filter would have been a 57-fold regression for the most-used word.
- The field filter scan costs 0.7 to 1.05 s whatever the query, including 0.96 s for a query with no match.

### The core query beside the second section's queries

Method. Same 50,000-entry data set and Release build as the rest. The core query is what the viewer's loader sends on a reset: `CountEntries` and the first page of `SearchEntries`, started together through `Task.Run` as `MiniLcmJsInvokable` does, timed until both have answered. Each row starts a load, waits 10 or 50 ms, then issues the core query; 30 to 40 runs per row for LcmCrdt (12 and 8 for FwData), median and maximum. "Section 2 count + page" is what the second section's loader sends on a reset, for the most-used word (the worst case measured: 19,654 results). "4 stale section 2 loads" is eight such queries at once, which is what an unprotected backend holds after a few keystrokes, because the viewer cannot cancel a request. "Idle, after the pause" is the baseline: the same pause, nothing started. "Before" and "with the gate" ran in the same process, before first; on one core the first block's idle numbers are higher (18 against 8 ms), which looks like an order effect of the run and not the gate, so compare each column with its own idle rows. One core means the whole test process pinned to one CPU with `taskset`.

Run it: `SEARCH_BENCH_ENTRIES=50000 SEARCH_BENCH_ONLY=concurrency SEARCH_BENCH_FEW=1 SEARCH_BENCH_OUT=out.csv dotnet test LcmCrdt.Tests -c Release --filter FullyQualifiedName~SearchFieldsBenchmark.Measure` (the same variables for `FwDataMiniLcmBridge.Tests`; prefix `taskset -c 0` for one core).

**LcmCrdt, 4 cores** (ms)

| Core query | Load already running | Core issued after | Before: median | Before: max | With the gate: median | With the gate: max |
|---|---|---|---|---|---|---|
| headword, medium use | idle | - | 6.7 | 79.0 | 5.9 | 15.8 |
| headword, medium use | idle, after the pause | 10 ms | 6.6 | 12.9 | 6.2 | 11.1 |
| headword, medium use | idle, after the pause | 50 ms | 7.4 | 10.3 | 7.9 | 10.1 |
| headword, medium use | capped count running | 10 ms | 6.0 | 7.8 | 6.4 | 10.7 |
| headword, medium use | capped count running | 50 ms | 7.4 | 8.8 | 7.8 | 9.8 |
| headword, medium use | section 2 count + page running (most-used word) | 10 ms | 11.3 | 22.1 | 6.4 | 10.6 |
| headword, medium use | section 2 count + page running (most-used word) | 50 ms | 10.8 | 22.6 | 7.8 | 13.6 |
| headword, medium use | 4 stale section 2 loads running | 10 ms | 23.3 | 46.3 | 6.6 | 8.4 |
| headword, medium use | 4 stale section 2 loads running | 50 ms | 24.6 | 44.3 | 7.9 | 27.0 |
| headword prefix (3 chars) | idle | - | 11.6 | 22.4 | 11.7 | 14.4 |
| headword prefix (3 chars) | idle, after the pause | 10 ms | 12.6 | 18.6 | 12.6 | 23.5 |
| headword prefix (3 chars) | idle, after the pause | 50 ms | 13.7 | 18.5 | 13.9 | 24.9 |
| headword prefix (3 chars) | capped count running | 10 ms | 12.3 | 13.9 | 12.6 | 16.2 |
| headword prefix (3 chars) | capped count running | 50 ms | 13.2 | 20.3 | 13.3 | 25.4 |
| headword prefix (3 chars) | section 2 count + page running (most-used word) | 10 ms | 23.8 | 38.1 | 12.2 | 19.1 |
| headword prefix (3 chars) | section 2 count + page running (most-used word) | 50 ms | 20.0 | 44.3 | 13.7 | 18.5 |
| headword prefix (3 chars) | 4 stale section 2 loads running | 10 ms | 28.3 | 80.7 | 12.4 | 17.3 |
| headword prefix (3 chars) | 4 stale section 2 loads running | 50 ms | 54.1 | 118 | 13.5 | 22.9 |

**LcmCrdt, 1 core** (ms)

| Core query | Load already running | Core issued after | Before: median | Before: max | With the gate: median | With the gate: max |
|---|---|---|---|---|---|---|
| headword, medium use | idle | - | 18.0 | 20.3 | 7.9 | 10.7 |
| headword, medium use | idle, after the pause | 10 ms | 18.5 | 22.1 | 8.2 | 11.7 |
| headword, medium use | idle, after the pause | 50 ms | 20.6 | 27.6 | 9.7 | 19.8 |
| headword, medium use | capped count running | 10 ms | 19.8 | 50.1 | 8.5 | 13.6 |
| headword, medium use | capped count running | 50 ms | 18.1 | 33.8 | 10.0 | 12.7 |
| headword, medium use | section 2 count + page running (most-used word) | 10 ms | 23.6 | 41.6 | 9.0 | 10.7 |
| headword, medium use | section 2 count + page running (most-used word) | 50 ms | 10.7 | 35.0 | 10.5 | 24.9 |
| headword, medium use | 4 stale section 2 loads running | 10 ms | 43.2 | 76.2 | 8.9 | 15.0 |
| headword, medium use | 4 stale section 2 loads running | 50 ms | 27.1 | 92.3 | 10.2 | 15.1 |
| headword prefix (3 chars) | idle | - | 14.3 | 38.2 | 14.7 | 36.4 |
| headword prefix (3 chars) | idle, after the pause | 10 ms | 15.4 | 22.3 | 15.5 | 26.8 |
| headword prefix (3 chars) | idle, after the pause | 50 ms | 18.3 | 39.7 | 18.0 | 22.6 |
| headword prefix (3 chars) | capped count running | 10 ms | 17.8 | 30.1 | 15.6 | 19.8 |
| headword prefix (3 chars) | capped count running | 50 ms | 19.5 | 32.9 | 17.5 | 34.8 |
| headword prefix (3 chars) | section 2 count + page running (most-used word) | 10 ms | 37.7 | 85.3 | 16.8 | 25.1 |
| headword prefix (3 chars) | section 2 count + page running (most-used word) | 50 ms | 33.2 | 49.8 | 18.4 | 42.1 |
| headword prefix (3 chars) | 4 stale section 2 loads running | 10 ms | 65.0 | 1,334 | 16.9 | 20.8 |
| headword prefix (3 chars) | 4 stale section 2 loads running | 50 ms | 59.4 | 1,352 | 18.3 | 23.4 |

**FwData, 4 cores** (ms)

| Core query | Load already running | Core issued after | Before: median | Before: max | With the gate: median | With the gate: max |
|---|---|---|---|---|---|---|
| headword, medium use | idle | - | 1,059 | 1,095 | 1,072 | 1,105 |
| headword, medium use | idle, after the pause | 10 ms | 1,055 | 1,087 | 1,075 | 1,108 |
| headword, medium use | idle, after the pause | 50 ms | 1,064 | 1,096 | 1,066 | 1,091 |
| headword, medium use | section 2 count + page running (most-used word) | 10 ms | 1,337 | 1,944 | 1,061 | 1,104 |
| headword, medium use | section 2 count + page running (most-used word) | 50 ms | 1,334 | 1,481 | 1,048 | 1,095 |
| headword, medium use | 4 stale section 2 loads running | 10 ms | 3,409 | 3,720 | 1,044 | 1,121 |
| headword, medium use | 4 stale section 2 loads running | 50 ms | 3,390 | 4,390 | 1,058 | 1,141 |

**FwData, 1 core** (ms)

| Core query | Load already running | Core issued after | Before: median | Before: max | With the gate: median | With the gate: max |
|---|---|---|---|---|---|---|
| headword, medium use | idle | - | 1,499 | 1,727 | 1,498 | 1,616 |
| headword, medium use | idle, after the pause | 10 ms | 1,480 | 1,713 | 1,479 | 1,545 |
| headword, medium use | idle, after the pause | 50 ms | 1,480 | 1,500 | 1,448 | 2,358 |
| headword, medium use | section 2 count + page running (most-used word) | 10 ms | 2,994 | 3,811 | 1,451 | 1,590 |
| headword, medium use | section 2 count + page running (most-used word) | 50 ms | 3,762 | 4,176 | 1,468 | 1,513 |
| headword, medium use | 4 stale section 2 loads running | 10 ms | 5,935 | 9,239 | 1,479 | 1,518 |
| headword, medium use | 4 stale section 2 loads running | 50 ms | 4,000 | 5,673 | 1,500 | 1,628 |

Reading them:

- **With the gate the core query matches its idle time in every row**, on both backends, on four cores and on one. The largest gap between a loaded row and its idle row is about 1.4 ms (LcmCrdt, one core, the 3-letter prefix: 16.8 against 15.5), which is what stopping the background query costs when it has to share the only core. Maxima are of the same size as the idle rows' maxima, with single outliers on both sides (largest loaded row: 27 ms against 16 ms idle on four cores, 42 ms against 36 ms on one).
- **Before, every loaded row is slower**, and it gets worse with fewer cores and with stale requests: up to 1.3 s for a 15 ms query on one core, and 1.5 s to 5.9 s on FwData.
- **The capped count barely matters** either way: it is over in a few milliseconds. It goes through the gate all the same.
- **An earlier, longer run** on four cores (40 runs, loads up to 8 stale section-2 loads, a third pause of 25 ms, both common words) gave the same picture: with 8 stale loads the core query took 43 to 49 ms (max 139 ms) before and 7.0 to 7.5 ms (max 15 ms) with the gate, against 6.8 ms idle. In the very first unprotected run one core query took 0.87 s beside 8 stale loads; the likely cause is the thread pool, since each running query holds one of its threads.
- **How fast a background query stops.** Measured as the time from issuing a trivial foreground read (`GetEntry`) to the background queries having ended: 0.5 to 0.8 ms median on four cores, worst 12 ms (LcmCrdt); 0.2 to 1.8 ms median, worst 6.5 ms (FwData). Beside the 3-letter prefix query the same measurement reads 4.5 to 5.8 ms; the core query's own time does not show it, and I did not find out why the two differ.
- Journal mode of the benchmark's project file: `wal`.

### Index size and rebuild

| | 10,000 entries | 50,000 entries |
|---|---:|---:|
| Trigram index, released | 7.3 MB | 36.4 MB |
| Trigram index, with examples | 17.8 MB | 89.2 MB |
| Text stored by the FTS table, released → with examples | 2.1 → 4.5 MB | 10.4 → 22.6 MB |
| Database file after `VACUUM`, released | 27.5 MB | 136.7 MB |
| Database file after `VACUUM`, with examples | 41.3 MB | 205.7 MB |
| Full rebuild (`RegenerateEntrySearchTable`), released | 1.3 s | 5.2 s |
| Full rebuild, with examples | 1.7 s | 9.3 s |

Sizes are summed payload of the FTS shadow tables (`dbstat` is not compiled into the bundled SQLite) and the file length after `VACUUM`.

### Write cost

Median ms per write, through `CrdtMiniLcmApi` (commit, snapshot, projection and search-row update together). The prototype numbers include the split-query fix.

| | 10,000 entries: released | prototype | 50,000 entries: released | prototype |
|---|---:|---:|---:|---:|
| Create an entry (1 sense, 1 example) | 16.1 | 23.8 | 50.4 | 57.8 |
| Update a gloss | 6.0 | 7.6 | 16.7 | 22.1 |
| Update an example sentence | 2.6 | 9.0 | 3.0 | 21.9 |
| Bulk create, per entry (100 entries) | 3.6 | 5.0 | 13.2 | 18.6 |
| Search-row update alone (`UpdateEntrySearchTable`) | 5.0 | 5.5 | 15.5 | 21.0 |

- Every write that touches the search row is 5 to 7 ms slower at 50k entries. The cause is the existing delete: `DELETE ... WHERE Id = ?` on an FTS5 `UNINDEXED` column reads every row's stored text, and the rows are now twice as large.
- Updating an example was the one write that skipped the search row. Now it pays for one: 3 ms becomes 22 ms at 50k.
- Both grow with project size, which is why PR B belongs before the feature. Measured with raw SQL on the 50k database with examples indexed, one delete plus insert of a search row:

  | How the row is found | Median ms |
  |---|---:|
  | Today: `WHERE Id = ?` | 22.4 |
  | By `rowid`, taken from an owned `EntryId -> RowId` table | 0.6 |
  | By `rowid`, taken from a scan of the FTS `_content` shadow table | 2.5 |

  With PR B the search-row part of a write drops from 15 to 22 ms to under 1 ms at 50k, so writes end up faster than released, examples included. PR B itself is not prototyped in C#; the figure is the SQL cost only.
- For the record, the first prototype without split queries measured 144, 132, 137 and 6.3 ms at 10k and 856, 819, 806 and 26 ms at 50k for the first four rows.
- The released write figures come from the end of the full benchmark run, the prototype figures from a run that measured writes only. Same data and machine, different process history.

**First query after opening a project** (prototype, one sample each, includes EF and linq2db query compilation): core search 464 ms at 10k and 641 ms at 50k, then 15 ms for the next one. The first search with the switch on costs a further 350 ms once per session, because it is a different query shape. Not measured for the released code.

### FwData

Count plus first page, Best match, median ms. FwData search is a scan in both cases.

| 10,000 entries | Core (today) | + definition | + examples | + both |
|---|---:|---:|---:|---:|
| 1 or 2 letters | 158 to 220 | same | same | same |
| 3 or more letters, typical | 230 | 265 | 395 | 422 |

| 50,000 entries | Core (today) | + definition | + examples | + both | Results, core → both |
|---|---:|---:|---:|---:|---|
| 1 letter, "a" | 728 | 722 | 732 | 740 | 43,450 (same) |
| 2 letters, "ka" | 1,087 | 1,082 | 1,090 | 1,106 | 3,974 (same) |
| Headword, the most-used word in examples | 1,379 | 1,898 | 2,509 | 3,032 | 1 → 19,655 |
| Headword, used in about 200 examples | 1,461 | 1,963 | 2,694 | 3,148 | 1 → 210 |
| Headword prefix, 3 letters | 1,123 | 1,327 | 1,965 | 2,196 | 176 → 1,493 |
| Gloss word, common | 1,141 | 1,354 | 1,986 | 2,244 | 1,045 → 3,193 |
| "the" | 1,125 | 1,672 | 2,023 | 2,149 | 76 → 42,064 |
| No match | 1,147 | 1,336 | 1,993 | 2,115 | 0 |

- Short queries are unchanged: the extra fields are never read.
- A search over all fields costs about twice what the core search costs at 50k entries (1.1 to 1.5 s becomes 2.1 to 3.1 s), whatever the query, because every example of every entry is read through LCM. That is the price of a scan and the main reason the wider search runs only on request. The "+ both" column is also the cost of the second section's query.
- The core query's predicate is today's, so its cost is today's.
- The benchmark project is created through the bridge with production code (10k entries in 8 s). One run; the 50k run took 18 minutes.

### Could not measure

- **Phones and Windows.** Everything ran in one Linux container. Android storage and CPU are slower; the rebuild on first open and the worst-case searches are the numbers to recheck on a device.
- **Real data.** Real dictionaries differ in how many examples they have and how words repeat. The synthetic set is heavy on examples on purpose. No real project data was used.
- **The viewer end to end.** JS interop, rendering and the demo API were not timed. The viewer prototype runs against the in-memory demo API only.
- **Memory use** and **cold storage** (first query after a reboot, page cache empty).
- **Projects above 50,000 entries.**

## Risks

| Risk | Mitigation |
|---|---|
| A write-path regression like the `ThenInclude` one ships unnoticed | Write-cost guard test; split queries; PR B makes the per-write cost independent of project size |
| Core search gets slower for some query not in the benchmark | Column filter keeps example text out of the candidate set; query-cost guard test; the benchmark stays in the repo as an opt-in harness |
| Index grows the database by half on example-heavy projects | Stated up front; word-tokenizer fallback; measure on a phone before release |
| First open after the update takes seconds on large projects | Same as earlier search migrations; show the existing loading state; measure on a phone |
| The second section holds thousands of rows for a common word | It is below the core results and the "Add to dictionary" row, under its own heading with a count and a Hide button; it never mixes into the core results |
| The second section's queries slow the core search down (measured without protection: 6.6 to 11 ms beside one load, 1.3 s worst case on one core, 1.06 to 3.4 s on FwData beside stale scans) | Decision 11: the backend stops background queries when an entry read arrives, starts them only when none is in flight, and keeps them off the thread pool. Measured with it: the core query takes what it takes on an idle project. A guard test keeps it so |
| A new API call is added later and is not marked foreground, so it runs beside a background query | Make "foreground" the default in one wrapper around the API, with background the exception (Decision 11) |
| The progress handler is left on a pooled connection, and stops an unrelated query | It is removed in a `finally` before the connection closes; a test runs a normal query on the pool after a stopped one |
| On FwData, with the section open, the second section fills only after typing pauses for seconds | Accepted; the core results are what typing needs. Fallback: close the section on edit for FwData projects |
| The stop moment is longer on a phone, or for some query whose single SQLite instruction runs long (a large FTS doclist) | Worst seen 12 ms at 50k entries. Recheck on a device; the guard test asserts a bound |
| Two loaders drift (an entry edit moves an entry between sections) | Both reset on the same entry events; the API contract makes the sections disjoint |
| Users do not scroll to the end of a long result list and never see the action | It is also in the no-results state, where the need is greatest. On LcmCrdt the count is known within milliseconds, so a hint near the top can be added later without new backend work |
| The capped count is slow for some query: many index candidates that all fail the ICU check or are all core matches | Not seen in any measured query (worst 8.4 ms at 50k). It is bounded by the candidate count, and it runs after the results are shown. Add the capped count to the query-cost guard test |
| The viewer's matching and the backend's drift apart | Decision 8b: the row then has no line, as today; a shared fixture run on both sides (it already found 8 differences); a development-build warning |
| A row later clamps or truncates its own text, and a hidden match counts as shown | No row does today. The component test for the trigger would need a case for it when one does |
| Match lines make the list taller and uneven | One line, clamped to 2 rows of text, only on rows that show no match otherwise |
| Users of 1 or 2 character words (CJK) cannot search examples by one word | The empty-state hint says so; the field filter can serve precise needs; revisit with a word tokenizer if asked for |
| LcmCrdt and FwData drift apart | Shared conformance tests; shared 3-letter rule in MiniLcm; the second section's order is fully specified |
| FTS5 folding differs from ICU in some scripts, so the pre-filter can miss what the scan would find | Already true for core search today; unchanged |
| The EF `SaveChanges` path (tests, direct table edits) builds a record without examples | Covered in the interceptor work and its tests |
| The second query on FwData takes 2 to 3 s at 50k entries | On request only, after the core results are shown; it was a scan before and remains one |
| The synthetic data misleads | The effects that drive the decisions are 10x or more, or structural (candidate counts, scans); the small ones are labelled as noise-level |

## What the prototype contains

Uncommitted, in `lexbox-search-proto`. Marked `PROTOTYPE` in comments.

- MiniLcm: `ExtraSearchFields`, `FilterQueryOptions.SearchFields`, `SearchQuery.SupportsExtraFields`.
- LcmCrdt: the two columns, a hand-written migration, column filters, the union filter with four ranks (first design), the other-fields query (`ExcludeCoreMatches`), `CountLimit`, the interceptor changes with the split-query fix, and two static switches used only by the benchmark.
- FwData: predicate and rank, including `ExcludeCoreMatches`.
- The gate of Decision 11: `MiniLcm/BackgroundQueryGate.cs`; `CrdtEntryApi` and `FwDataMiniLcmApi` entering it; `MiniLcmRepository.Interruptible`; `MiniLcmJsInvokable.CountOtherFields` and `SearchOtherFields`; the viewer's `other-fields-api.ts`. The prototype keeps one gate per API instance, which is one per project for the JS-invokable hosts but not for the REST host. Tests: `BackgroundQueryGateTests` (6), the interruptible-read test in the LcmCrdt subclass, `other-fields-api.test.ts` (4), all passing.
- Tests: `SearchExtraFieldsTestsBase` and its two subclasses (12 tests each, passing).
- Existing tests run against the prototype: LcmCrdt `EntrySearchServiceTests`, `QueryEntryTests`, `SortingTests` and the new class, 209 of 211 pass. The 2 failures are the Verify snapshots of the search record (`SearchTableIsUpdatedAutomaticallyOnInsert`, `...OnUpdate`), which record the new columns and the newline separator. Their `.verified.txt` files were left alone; the feature PR updates them on purpose. FwData `SortingTests` and the new class: 34 of 34 pass.
- `generated-types/` was regenerated by the build. `ReinforcedFwLiteTypingConfig.cs` now marks `SearchFields` optional, like `MatchDiacritics`. The generator types the nullable results of the two new methods as `number | undefined` and `IEntry[]`; the adapter treats null and undefined alike.
- Benchmarks and the data generator named under Method.
- Viewer (demo project only): `EntriesList.svelte` with the action row, the second section on a second `EntryLoaderService`, the changed empty state and scroll-to-entry across sections; the background capped count on the action row; `EntryRow.svelte` and the new `entry-match-line.ts` with the generic match line in both sections and both list modes, triggered by the rendered text, laid out inline and clamped to 2 lines; the shared matcher fixture `src/lib/utils/text-match.fixture.json` with `text-match.fixture.test.ts` (vitest, 32 pass) and `MiniLcm.Tests/TextMatchFixtureTests.cs` (32 pass); `entry-loader-service.svelte.ts` with the optional scope; `in-memory-demo-api.ts` with the other-fields filter. Not done in the viewer prototype: "select next entry" across sections, the section-1 highlighting rule, i18n extraction, component tests. `svelte-check` reports 0 errors and eslint 0 errors on the touched files; `task verify` as a whole was not run. The ask-again path was not exercised in a browser, because the demo API never stops a query. Scrolling the new section into view after the click is coded but did not take effect in the screenshots.
- Screenshots of the viewer prototype (2x), in `docs/dev/search-more-fields-ui/`, with the script `shots.mjs` that seeds a few invented entries and takes them:

  | File | Shows |
  |---|---|
  | `1-collapsed-action-row.png` | end of the core results: core rows with a match line ("Gloss · Eng to water" on a row that shows "pour"; "Gloss · Eng water" on a row that shows a definition), the "Add to dictionary" row, then the action row with its count |
  | `2-expanded-section.png` | after the click: section heading with count and Hide; the core results did not move |
  | `2b-expanded-section-rows.png` | second-section rows: definition matches highlighted, and a "Translation" match line for an example-only match |
| `10-core-match-line-hidden-writing-system.png` | a core result found through a gloss in a writing system the row does not show: "Gloss · Por nascente" |
| `11-match-line-long-example-snippet.png` | long values: label inline, text wrapping to the full row width, clamped to 2 lines, the match inside them |
| `12-simple-mode-second-translation.png`, `13-preview-mode-match-line.png` | a match in an example's second translation, which neither row mode renders: the match line appears in simple and in preview mode |
| `14-preview-mode-core-results.png` | preview mode, core results: rows that show their match get no line |
  | `2c-expanded-section-more-rows.png` | further rows of the second section |
  | `3-expansion-kept-while-editing.png` | the section stays open when the search text is edited |
  | `4-no-results-offer.png` | "No words found" with the action under "Add to dictionary" |
  | `5-no-core-results-expanded.png` | no core results, section open |
  | `6-short-query-hint.png` | a 2-letter search with no results: the hint |
  | `7-nothing-anywhere.png` | nothing in either section: the count is 0, so no action is offered |
  | `8-mobile-dark-collapsed.png`, `9-mobile-dark-expanded.png` | phone width, dark theme. The "New" button overlaps the right end of the section heading; the Hide button needs to sit clear of it |

- Not prototyped: PR B's mapping table (measured with raw SQL only), the EF `SaveChanges` path for examples beyond loading them.
