# Design: the entry list's own controls

Status: design with a working prototype. Nothing here is merged.
Prototype: branch `entry-list-controls-redesign`, on top of `search-more-fields-prototype`. Viewer only, demo project.
Earlier design this builds on: [search-more-fields-proposal.md](search-more-fields-proposal.md). Its backend, query and ranking decisions stand. Its list UI decisions are replaced by this document where the two differ.

All screenshots are in [entry-list-controls-redesign/](entry-list-controls-redesign/), at device scale factor 2, with the same state and device in each set. They show the viewer's demo project with a few invented entries added.

- `before-…`: the starting point.
- `after-…`: the first round of this design.
- `hybrid-…`: the second round, after user feedback on the first. [Round 2](#round-2-user-feedback) says what changed.
- `round3-…`: the third round. [Round 3](#round-3-user-feedback) changed only the section toggle and its spacing.
- `round4-…`: the fourth round. [Round 4](#round-4-user-feedback) made the section toggle borderless and pinned it while scrolled.
- `round5-…`: the current design. [Round 5](#round-5-user-feedback) gave the closed toggle its outline back and calmed its text. Everything outside the round sections describes the current design.

## Verdict

The list had grown four different looks for things that are not results: a tall dashed card, an outlined button card, a heading with a "Hide" button, and a centered block that repeated the first two. They are now three quiet things with one fixed order:

1. **Results** are the only cards.
2. **"Add to dictionary"** stays where it is, at the end of the word results, as a dashed row one size smaller than a result. It is the result that is not there yet. It no longer appears when the word you typed is already a headword.
3. **One control** offers, heads and closes the definitions-and-examples section, under a separator line. Closed, it is an outlined button with a search icon. Opening it fades the outline away and turns the chevron, and the same element, with nothing moved, is the heading of the rows under it. While its section is scrolled, it stays pinned at the top of the list. It replaces the action card, the section heading and the "Hide" button.

A search with no results uses the same three things in the same order, at the top of the list, under a "No words found" line that also names any setting that is hiding results and how to undo it.

| Before | Now |
|---|---|
| ![before](entry-list-controls-redesign/before-few-results-desktop-light.png) | ![now](entry-list-controls-redesign/round5-few-results-desktop-light.png) |

## Problems with the layout before

### 1. Three card styles stacked at the end of every search

![before: results, dashed card, outlined card](entry-list-controls-redesign/before-results-desktop-light.png)

- The entry cards, the dashed "Add to dictionary" card and the outlined "13 more in definitions and examples" card are the same width and nearly the same height. Nothing says which one is a result, which is an action and which is a way to see more.
- The "Add to dictionary" card is the tallest row in the list. Its headword is set at the size of a real headword, so it reads as a fourth result.

### 2. The create card offers to add a word that is right above it

![before: nyanja found, and offered again](entry-list-controls-redesign/before-word-exists-desktop-light.png)

Searching for a word that exists is the most common search there is. Its result was "here is your word, and would you like to add it?".

### 3. The second section changes shape when you open it

| Closed | Open |
|---|---|
| ![before, closed](entry-list-controls-redesign/before-results-phone-dark.png) | ![before, open](entry-list-controls-redesign/before-section-open-phone-dark.png) |

- The control you tap is destroyed and a different one (a heading with "Hide") takes its place. Keyboard focus is lost, and the text changes from "13 more in definitions and examples" to "In definitions and examples (13)".
- On a phone "Hide" lands under the **New** button.
- The list did try to scroll the new section into view, but it scrolled before the section had rows, so nothing moved. The second screenshot is what the user sees after tapping: almost the same screen.

### 4. "No words found" is a different layout from the list

![before: centered block](entry-list-controls-redesign/before-no-results-desktop-light.png)

- The centered block is its own copy of the create card and the action card, in a narrower column.
- Opening the section from here swaps the whole block for the list, so everything jumps from the middle of the pane to the top left: compare [before-no-results-phone-dark.png](entry-list-controls-redesign/before-no-results-phone-dark.png) with [before-no-results-section-open-phone-dark.png](entry-list-controls-redesign/before-no-results-section-open-phone-dark.png).
- A filter that hides everything gets no mention. Only the diacritics setting does.

### 5. The filter icon says the opposite of the truth

- In the FieldWorks Lite view the funnel is filled on every screen, because the view's own morph type preset counts as an active filter. See any `before-…` screenshot.
- Choosing "Show all" in the Filters popup, which is the one thing a Lite user can do there to change that preset, turns the icon to an outline: [before-filters-on-desktop-light.png](entry-list-controls-redesign/before-filters-on-desktop-light.png). So "filled" meant "nothing changed" and "outline" meant "you changed something".

### 6. Smaller things

- The short-search hint ("Type at least 3 letters to also search definitions and examples.") explains a rule at the one moment the user cannot use it, and only when a 1 or 2 letter search finds nothing at all.
- The view options button (the layers icon) has no accessible name.
- Nothing tells a screen reader that a search finished or how many results it has. The rows are virtualized, so they are silent.

## What stays, goes, merges or moves

| Thing | Decision | Why |
|---|---|---|
| "Add to dictionary" row | **Keep, make it a size smaller, and show it only for a word that is not a headword yet** | See [The create row](#the-create-row). |
| Its position (after the word results) | **Keep** | It answers "no headword like this exists", so it belongs where the headword results end. It is where creatable lists put "create", and it must not sink below a section that can hold thousands of rows. |
| The centered copy of it in "No words found" | **Cut** | The list row is used there too. One component, one look. |
| **New Word** / **New** button | **Keep, unchanged, and keep it blank** | See [New Word and the create row](#new-word-and-the-create-row). |
| "N more in definitions and examples" action card | **Merge** into the section toggle | One control instead of three. The toggle keeps this card's outline and icon. |
| "In definitions and examples (N)" heading | **Merge** into the section toggle | Same text closed and open, so nothing renames itself. |
| "Hide" button | **Cut** | The toggle closes the section. Removes the collision with **New** on phones. |
| Short-search hint | **Cut** | It only ever showed for a 1 or 2 letter search with no results. The remedy is "keep typing", which the user is doing. At the third letter the toggle appears by itself. One less string to translate. |
| "Diacritics must match exactly. Ignore diacritics" | **Keep**, under the status line | It is the model for every hint: it names a setting that is hiding results and undoes it in one tap. |
| "Filters are on. Clear filters" | **Add**, under the status line | The same kind of hint for the other setting that empties a list. Shown only when the user changed a filter. |
| Centered "No words found" | **Keep without a search; move to the top of the list with one** | Without a search there is nothing else to show. With one, the status line sits where the results would be and the rows under it do not move when the section opens. |
| Match line ("Gloss · Eng water") | **Keep as is** | It is already text-weight, it only appears when the row does not show the match itself, and it is the reason the second section can be trusted. No change. |
| Sort chip, writing system chip | **Keep as is** | They are the two things a user changes about the list while looking at it. Two chips is not clutter. |
| View options (layers) button | **Keep, add an accessible name and tooltip** ("View options") | The docs already call it "view options". |
| Filter (funnel) button | **Keep, fix what "filled" means** | Filled only when the user narrowed the list. A view's own preset does not count. |
| Applied-filter chips above the list | **Not added** | See [Alternatives](#alternatives-rejected). |
| Result count for screen readers | **Add**, invisible | A polite status region, outside the virtual list. |

## The new layout

### Row order

The order is the same in every state. A row that does not apply is left out; nothing else moves.

```mermaid
flowchart TD
    S[Search text] --> W{Word results?}
    W -- yes --> R[Word results]
    W -- no --> N["Status line: No words found<br/>+ one line per setting that hides results"]
    R --> C{"Can write, and the search text<br/>is not a headword yet?"}
    N --> C
    C -- yes --> A["Dashed row: search text, Add to dictionary under it"]
    C -- no --> T
    A --> T{"3 or more letters, and something<br/>to find in definitions or examples?"}
    T -- yes --> G["Separator line, then the toggle:<br/>N more results / In definitions and examples"]
    T -- no --> E[End of list]
    G -- open --> M[Section results, each with its match line]
    G -- closed --> E
```

### State table

| State | What the list shows | Screenshots (current design) |
|---|---|---|
| No search | Entries. No extra rows. An empty project shows the centered "No words found". | [desktop](entry-list-controls-redesign/round5-no-search-desktop-light.png), [phone](entry-list-controls-redesign/round5-no-search-phone-dark.png) |
| Typing (1 or 2 letters) | Results with highlights. The create row at the end if the text is not a headword. No toggle and no hint. | [desktop](entry-list-controls-redesign/round5-typing-desktop-light.png), [phone](entry-list-controls-redesign/round5-typing-phone-dark.png) |
| Results | Results; create row; separator and toggle with a count. | [desktop light](entry-list-controls-redesign/round5-results-desktop-light.png), [desktop dark](entry-list-controls-redesign/round5-results-desktop-dark.png), [phone light](entry-list-controls-redesign/round5-results-phone-light.png), [phone dark](entry-list-controls-redesign/round5-results-phone-dark.png) |
| Few results | The same, and all of it fits on screen: the create row and the toggle read as the end of a short list, not as two more results. | [desktop](entry-list-controls-redesign/round5-few-results-desktop-light.png), [phone](entry-list-controls-redesign/round5-few-results-phone-dark.png) |
| The word exists | Results only. No create row. | [desktop](entry-list-controls-redesign/round5-word-exists-desktop-light.png), [phone](entry-list-controls-redesign/round5-word-exists-phone-dark.png) |
| No results | "No words found" at the top; create row; toggle if there is something in definitions or examples. | [desktop light](entry-list-controls-redesign/round5-no-results-desktop-light.png), [desktop dark](entry-list-controls-redesign/round5-no-results-desktop-dark.png), [phone light](entry-list-controls-redesign/round5-no-results-phone-light.png), [phone dark](entry-list-controls-redesign/round5-no-results-phone-dark.png) |
| Nothing anywhere | "No words found"; create row. | [desktop](entry-list-controls-redesign/round5-nothing-anywhere-desktop-light.png), [phone](entry-list-controls-redesign/round5-nothing-anywhere-phone-dark.png) |
| No results, a setting is hiding some | The status line gains "Diacritics must match exactly. Ignore diacritics" or "Filters are on. Clear filters". | [diacritics](entry-list-controls-redesign/round5-diacritics-desktop-light.png), [diacritics, phone](entry-list-controls-redesign/round5-diacritics-phone-dark.png), [filters](entry-list-controls-redesign/round5-filters-on-desktop-light.png), [filters, phone](entry-list-controls-redesign/round5-filters-on-phone-dark.png) |
| Extra-fields section open | The toggle stays as it is and its chevron turns up. The list scrolls it to the top when it was low on the screen. Rows follow, with match lines. | [desktop light](entry-list-controls-redesign/round5-section-open-desktop-light.png), [desktop dark](entry-list-controls-redesign/round5-section-open-desktop-dark.png), [phone light](entry-list-controls-redesign/round5-section-open-phone-light.png), [phone dark](entry-list-controls-redesign/round5-section-open-phone-dark.png) |
| Section open, no word results | Nothing moves: the rows appear under the toggle. | [desktop](entry-list-controls-redesign/round5-no-results-section-open-desktop-light.png), [phone](entry-list-controls-redesign/round5-no-results-section-open-phone-dark.png) |
| Read-only | No create row, no **New Word** button. Everything else is the same. | [desktop](entry-list-controls-redesign/round5-read-only-desktop-light.png), [phone](entry-list-controls-redesign/round5-read-only-phone-dark.png) |
| Phone | The same rows at full width. The toggle is start-aligned and has no second button, so nothing sits under the **New** button. The list ends with more empty space (96px, was 48px) so its last rows scroll clear of the button. | every `…-phone-…` file |
| Dark mode | No dark-only styles. The dashed border and the muted text use the theme's own colors. | every `…-dark` file |

For comparison, every file above has a `before-…` and an `after-…` (round 1) twin with the same state and device.

### The create row

The user's instinct is right: adding a missing word from the place where you notice it is missing is the best moment the app has for it. The row stays. Three things change.

1. **It is a size smaller than a result.** Two lines, like a row: the search text, then "Add to dictionary" under it. The search text is 20px (a headword is 24px), the row is about 70px tall (it was about 80px), and the dashed border is 1.5px (it was 2px). The plus icon is the regular-weight plus at 24px in the primary color, slightly softened: the heavy plus of the old row was the loudest mark in the list, and it is the weight of the **New Word** button's icon, which is a different action.
2. **It is hidden when the search text is already a headword.** The row means "this word is not in the dictionary". Under a result that is exactly that word, it is wrong.
   - "Already a headword" means: some entry's headword, lexeme form or citation form, in any vernacular writing system, equals the search text, ignoring case but not diacritics. A word that differs only by a tone mark is a different word, so the row stays for it.
   - The check is its own small query (the top 5 by Best match, diacritics exact), not a look at the loaded rows, because the list may be sorted by headword or narrowed by a filter. It asks about the dictionary, not about what the filter lets through.
   - The row waits for the answer before it appears, so it never flashes. With no results there is nothing to check and it appears at once.
   - A homograph is still one tap away: **New Word**, which shows the existing word in its duplicate check.
3. **It looks the same with and without results.** The big centered card is gone.

What it does not solve: a search by meaning ("water") still offers to add "water" as a headword when no headword is spelled that way. The app cannot know which language the user typed in. The row is visibly not a result (dashed, smaller, with a plus), so this is an offer and not a fourth result, and the dialog it opens can be edited and runs the duplicate check.

### New Word and the create row

Two ways to add a word, kept on purpose:

| | Starts from | Opens | Finds duplicates by |
|---|---|---|---|
| **New Word** (sidebar on desktop, **New** on phones, Ctrl+E) | a decision to add | an empty dialog | the dialog's duplicate check, as you type |
| "Add to dictionary" row | a search that did not find the word | the dialog with the search text as the headword, in the sort writing system | the search you just did, then the dialog's check |

- **New Word** stays blank even when a search is typed. It is the constant, always in the same place with the same meaning. Pre-filling it would make a permanent button do something different depending on a text box elsewhere, and would put a gloss-language search into the headword field without saying so. The row says what it will add.
- The two do not merge into one button, because each one is where its user is looking: one is next to the navigation, the other is at the end of the results that just failed.

### The section toggle

One `<button>` inside an `<h3>`, with `aria-expanded`. It is the same element, in the same place and size, closed and open.

- A hairline above it separates the section from the word results and the create row, with 12px above and below the line.
- It is as wide as the rows and 56px tall, and holds the search-lines icon, two lines of text and a chevron at the end. The icon sits under the create row's plus, and the text under the create row's text.
- The two lines are "13 more results", at 14px and medium weight in the normal text color, and, at 12px and muted, "In definitions and examples". The icon and the chevron are muted too. Two short lines by design, so the label never wraps by accident: it fits the narrowest desktop list and a phone.
- **Closed, it is outlined** (the app's outline button: border, background, a faint shadow). The outline says "press me", so nothing in it needs color.
- **Open, the outline, fill and shadow fade out** over 200ms and the chevron turns up. The element, its size and its text stay exactly where they were, so it reads as the box opening onto its rows, not as another control taking its place. What is left is the heading of the rows under it, and tapping it again closes the section.
- **Hover, press and focus are the same in both states**: the whole surface tints, the chevron darkens, and keyboard focus draws the app's focus ring around it.
- **Scrolled, it stays.** When the open section's toggle scrolls off the top, a copy of it is pinned at the top of the list, over the rows, with a line and a soft shadow under it. It says which section the rows on screen belong to, and it is still the way to close it. Closing from the pinned copy scrolls the toggle back into view, clear of the floating **New** button on a phone, and puts focus on it. The copy is drawn outside the virtual list (the list positions its rows itself, so CSS `sticky` does not work inside it); rows are not wrapped or changed.
- **The end of the section** is the end of the list: a little extra space after its last row, then the list's end padding.
- Opening scrolls it to the top of the list only when it sits in the lower 60% of the list, and only once the section has rows to scroll to. The scroll is not animated for users who ask for reduced motion.
- How long it stays open is unchanged from the earlier proposal: for the search. Editing the text keeps it; clearing the search closes it; under 3 letters it is not shown.

## Round 2: user feedback

The user compared `before-…` and `after-…` side by side and asked for a hybrid. This section records that round; the rest of the document describes the result.

Kept from round 1, as asked: the top-aligned empty state, hiding "Add to dictionary" for an existing headword, "Clear filters" in the no-results line, the separator line above the section control, the open state of the section, the filter icon fix, scroll-into-view, labels and announcements.

Changed:

| | Before | Round 1 | Now (hybrid) |
|---|---|---|---|
| Create row, layout | two lines | one line | two lines |
| Create row, search text | 24px | 18px | 20px |
| Create row, height | about 80px | about 50px | about 70px |
| Create row, dashed border | 2px | 1px | 1.5px |
| Create row, icon | heavy plus, 24px, primary at 60% | regular plus, 20px, primary | regular plus, 24px, primary at 80% |
| Section control, closed | outlined card with a search icon | text with a chevron | outlined button with a search icon, under the separator line |
| Section control, open | separate heading with "Hide" | the same text, chevron down | the same button without its outline, chevron down |

- **Create row.** Round 1 went too far: on one line it stopped looking like a row. It is two lines again, between the two versions in every measure.
- **Section control, closed.** Round 1's text and chevron was too subtle and did not read as an action. The outline and the search icon of the starting point are back.
- **Section control, open.** Round 1's calm heading is kept. It is still one element: the outline fades out and the icon cross-fades, so focus and `aria-expanded` work as in round 1.

| Before | Round 1 | Now |
|---|---|---|
| ![before](entry-list-controls-redesign/before-results-phone-dark.png) | ![round 1](entry-list-controls-redesign/after-results-phone-dark.png) | ![now](entry-list-controls-redesign/hybrid-results-phone-dark.png) |
| ![before](entry-list-controls-redesign/before-section-open-phone-dark.png) | ![round 1](entry-list-controls-redesign/after-section-open-phone-dark.png) | ![now](entry-list-controls-redesign/hybrid-section-open-phone-dark.png) |

### What "Clear filters" clears

It puts the Filters popup back to the view's defaults and leaves the search text alone. It is the popup's own **Reset** minus clearing the search.

| It resets | To |
|---|---|
| Semantic domain, and "Include subdomains" | none, off |
| Part of speech | none |
| Publication | none |
| Incomplete entries (the missing-field choice) | none |
| Comments filter, including the toolbar's unread toggle | none |
| Specific field: field, writing systems, operator and text | the default field, all vernacular writing systems, "contains", empty |
| Morph type | the view's preset |

| It does not touch | |
|---|---|
| The search text | |
| "Match diacritics exactly" | It has its own line and link ("Ignore diacritics"), and it is a stored setting, not a filter. |
| The view's morph type preset | In the FieldWorks Lite view the list goes back to whole words and phrases; it is not widened to all morph types. A user who chose "Show all" there has that choice undone, as Reset does. |
| Sort, writing system, list mode, the view itself | |

The line shows when the user has set any of the filters in the first table or changed the morph type from the view's preset. The preset alone never shows it.

## Round 3: user feedback

The user liked the hybrid except for the section toggle. Three complaints, and what changed:

1. **Uneven space around the separator line.** There were 20px above it and 12px below. It is 12px on both sides now, also when the line follows the "No words found" line.
2. **The open heading was cramped**: it wrapped to two lines on the desktop list and was indented by the button's padding.
3. **A button that becomes a heading felt wrong.** The user likes the closed button and asked for an open state that looks less different from it.

The answer to 2 and 3 is the same: **the open state is the closed button.** It keeps its outline, icon and text. A chevron at its end turns from down to up, and the results appear under it. The label is two short lines by design ("13 more results" over "In definitions and examples"), so it does not wrap on the narrow desktop list or on a phone.

| | Round 2 (hybrid) | Round 3 |
|---|---|---|
| Closed | outlined button, search icon, one label that wraps on a narrow list | outlined button, search icon, two short lines, chevron down |
| Open | no outline, chevron in place of the search icon, muted text | the same button, chevron up |
| What changes on opening | outline, background, icon, text color | the chevron |
| Space around the separator | 20px above, 12px below | 12px above and below |

| Closed | Open |
|---|---|
| ![closed](entry-list-controls-redesign/round3-no-results-desktop-light.png) | ![open](entry-list-controls-redesign/round3-no-results-section-open-desktop-light.png) |

Weighed and not chosen:

- **The same button with a pressed or filled look when open.** A filled box directly above result cards, which are filled boxes, reads as one more result. The chevron already says "open".
- **The text changes to "Hide..." when open.** The button would lose the count and the name of the section it heads, and it is one more string. The up chevron and `aria-expanded` say the same.
- **A bar the results hang from** (the button joined to a frame around the section). The section can hold thousands of virtualized rows; a frame around them indents every row and adds a second box around the list.
- **A heading that matches the button typographically** (same text and icon, without the outline). That is round 2 again with a smaller change, and it still changes the look of the thing just tapped.
- **Keeping one line and shortening the words** ("13 in definitions and examples"). It fits in English at this width and not much else, and it drops "more", which is what tells the user these are additional results.

None of these alternatives was built; they were judged against the screenshots of rounds 1 and 2 and the measured widths.

## Round 4: user feedback

On round 3 the user said that, open, the outlined button had the least clear relationship with the rows under it, and asked whether removing the border would help.

Two candidates were built and compared in the prototype:

| | Box and rail | Borderless (chosen) |
|---|---|---|
| Closed | round 3's outlined button | icon and first line in the action color, chevron after the words, no box |
| Open | the box's left edge thickens and runs down beside the section's rows as a rail, turning a corner after the last row | the same heading, chevron up, rows under it |
| Scrolled | the box is pinned at the top | the heading is pinned at the top |
| Cost | every section row is indented by the rail; a second kind of box, plus a line, around a list of boxes | color has to say "press me" |

**Borderless is the design.** Reasons:

1. **A box is what separated the trigger from its rows.** A closed outline says "this is one thing, and it ends here", so whatever follows it is something else. The rail repairs that by adding more frame. Without the box, the control reads as what it is: the heading of the rows under it. Round 1 had this, but its heading was muted text and did not look pressable.
2. **It still looks pressable**, by four things that do not need a border: the action color on the icon and first line, the chevron right after the words, a full-width hover, press and focus surface, and a 56px height. The chevron sits by the words, not at the far end of the row, because without a box nothing ties a far-end chevron to the label.
3. **It stops competing with the create row.** Round 3 put an outlined box under a dashed box. Now the list ends with one box (add) and one heading (more).
4. **Nothing transforms.** As in round 3, closed and open differ only by the chevron.
5. **The rows are untouched**, so the virtual list stays flat. The rail needs a class on every section row and an end piece.

Pinning was added to both candidates and kept: deep in a long section, the pinned heading is the only thing on screen that says these rows are the "definitions and examples" ones.

| Closed | Open | Scrolled |
|---|---|---|
| ![closed](entry-list-controls-redesign/round4-no-results-desktop-light.png) | ![open](entry-list-controls-redesign/round4-no-results-section-open-desktop-light.png) | ![scrolled](entry-list-controls-redesign/round4-mid-section-desktop-light.png) |

Also considered:

- **A tinted surface behind the whole section.** The rows are already gray cards; a tint behind them lowers their contrast, and in dark mode there is little room between the page and card colors.
- **Borderless without color** (round 1 with an icon). The color is what makes it an action.
- **Underlined link text.** It reads as navigation to another page, and the app does not underline its other actions.

## Round 5: user feedback

The user asked for round 2's outlined button when closed and round 4's borderless heading when open, and found round 4's blue 16px title a little too loud.

| | Round 4 | Round 5 |
|---|---|---|
| Closed | no box; icon and title in the action color | outlined button; nothing colored |
| Open | the same, chevron up | the outline, fill and shadow fade out; chevron up |
| Title | 16px, medium, action color | 14px, medium, normal text color |
| Second line | 14px, muted | 12px, muted |
| Icon | 24px, action color | 20px, muted |
| Chevron | right after the title | at the end of the row, muted, darker on hover |
| Scrolled | pinned copy | pinned copy (unchanged) |

The calls made:

- **The box opens; it is not replaced.** One element with one geometry in both states. Only border color, background and shadow change, with a 200ms fade, and the chevron turns. The text does not move by a pixel, which is what round 2 got wrong (its open heading had a different icon, indent and text color).
- **No color at all.** Closed, the outline carries "press me". Open, medium-weight text in the normal text color over a muted line is a heading, and it is the darkest small text in the list, so it does not need blue to be found.
- **The chevron went back to the end of the row.** Inside a box that is where it belongs, and it has to be in the same place open, or opening would move it. Open, it lines up with the right edge of the rows under it, as in an accordion.
- **Same hover, press and focus in both states**, so the open heading still answers like a button.

| Closed | Open | Scrolled |
|---|---|---|
| ![closed](entry-list-controls-redesign/round5-no-results-desktop-light.png) | ![open](entry-list-controls-redesign/round5-no-results-section-open-desktop-light.png) | ![scrolled](entry-list-controls-redesign/round5-mid-section-desktop-light.png) |

**Fixed:** on a phone, closing the section from the pinned copy scrolled the toggle to the bottom edge of the list, where the floating **New** button covered its end. It now scrolls toward the top; since the toggle is the last row, it comes to rest above the list's end padding, clear of the button.

## Wording

Plain ASCII punctuation throughout, as `CODING_STANDARDS.md` asks.

| Where | Text | Status |
|---|---|---|
| Create row | `Add to dictionary`, beside the search text | existing string, unchanged |
| Toggle, first line, count known | `# more result` / `# more results` (a `plural`, so each language picks its forms and places the number) | new |
| Toggle, first line, over the cap of 100 | `Over 100 more results` | new |
| Toggle, second line | `In definitions and examples` | the string of the earlier prototype's heading |
| Toggle, no count (FieldWorks projects) | `Search definitions and examples` | unchanged |
| Toggle, open and loading without a count | `Searching definitions and examples...` | unchanged |
| Toggle, open, nothing found | `No more results`, over the same second line | new |
| Status line | `No words found` / `No entries found` by view | existing |
| Status hints | `Diacritics must match exactly.` + `Ignore diacritics` | existing |
| | `Filters are on.` + `Clear filters` | new, two strings |
| View options button | `View options` | new, accessible name and tooltip |
| Screen reader status | `# result` / `# results`, then the toggle's text when it is offered | new |

Removed: `# more in definitions and examples`, `No matches in definitions or examples`, `Hide`, `Type at least 3 letters to also search definitions and examples.`

Notes for translators and layout:

- The search text and "Add to dictionary" are two separate elements, not one sentence with a placeholder. The search text is in the vernacular and may be in another script or direction; keeping it out of the translated sentence avoids mixed-direction strings and lets it keep its own font.
- The toggle's two lines are two whole strings, not one sentence cut in half, so each translates on its own. Each line wraps if a translation is long. Nothing is truncated.
- Every new row uses logical properties (`ps-`, `text-start`), and the chevron mirrors in right-to-left layouts.

## Keyboard and accessibility

- **Tab order follows the visual order**: search box, toolbar, results, create row, toggle, section results.
- **The toggle keeps focus.** Enter or Space opens it; the same key closes it. Before, the pressed button was removed and focus fell to the page.
- **The toggle is a heading and a button**: screen reader users can jump to the section by heading, and hear "expanded" or "collapsed".
- **Search results are announced.** A visually hidden `role="status"` region says "5 results" when a search settles, and adds "13 more results. In definitions and examples" when the toggle is offered. It is outside the virtual list, so it is always in the document.
- **The status hints are real buttons** in the tab order, as the diacritics one already was.
- **The pinned copy is a second button** with the same name, shown only while the first is scrolled away. It is before the list in the tab order. A screen reader may find both when the original is still mounted just off screen; they do the same thing.
- **Target sizes**: the toggle is 56px tall and as wide as the list; the create row is about 70px.
- **Unchanged**: Ctrl+E for a new word, F to focus the search.
- **Not fixed here**: the list is `role="table"` with `button role="row"` children, which is not valid ARIA. The new toggle and status line do not take those roles, so they do not add to the problem. Fixing the list's roles is its own change.

## Alternatives rejected

- **Remove the create row; rely on New Word.** The dialog's duplicate check makes "create first" safe, so the row is not needed for correctness. But it is the only create control that already knows the word, it sits where the user is looking when the search fails, and it teaches "search first", which is the habit that keeps a dictionary free of duplicates. Kept.
- **Show the create row only when there are no results.** Simple, but search matches inside words, so a short new word almost always has results ("dzi" finds "madzi"). The row would be missing in exactly the case it was added for.
- **Move the create action into the New Word button** (the button becomes `Add "madzi"` while a search is typed). One create control instead of two, but on desktop that button is in the sidebar, far from the results, and its label would change with every keystroke in a text box it is not next to. Long or right-to-left search text does not fit a button.
- **Put the create row first, above the results.** It would push the best match down on every search to serve the rare case.
- **Pin the create row to the bottom of the pane.** Always visible, but it takes a row from every phone screen for an action most searches do not need, and it would sit under or beside the **New** button.
- **Enter in the search box creates the word when nothing is found.** Fast for some, invisible to most, and on a phone the keyboard's Go key is how people dismiss the keyboard.
- **A plain text-and-chevron toggle when closed** (round 1). It did not read as something to tap. See [Round 2](#round-2-user-feedback).
- **A button that turns into a heading when opened** (round 2). The change of shape felt wrong. See [Round 3](#round-3-user-feedback).
- **Keep the closed toggle and the open heading as two elements** (the starting point). Focus is lost and the text renames itself. One element can look like a button closed and a heading open.
- **A one-line create row** (round 1). Too far from a result to read as "the result that is not there yet". See [Round 2](#round-2-user-feedback).
- **Open the section automatically when there are no word results.** Rejected in the earlier proposal for good reasons (the same search would behave differently from one keystroke to the next), and the count in the toggle already tells the user there is something to open.
- **Applied-filter chips above the list.** They are the standard answer to "why is my list short", and they are the right answer for a filter-heavy app. Here the Lite view's own preset would need a permanent chip the user never chose, the row would look like the sort chips next to it, and most users never open Filters. The truthful funnel icon plus a "Clear filters" line in the empty list covers the moments that matter with no new row. Worth revisiting if filters become a main workflow.
- **A hint for the Lite view's morph type preset in every empty search** ("This view shows only whole words and phrases. Show all"). It would show on every failed search in the default view, almost always wrongly. The right version shows only when the preset is what hid the word, which needs one more count query. Left as a follow-up.
- **A visible result count** ("5 words"). Useful to screen readers, noise to everyone else. It is announced, not shown.
- **Keep the short-search hint.** See the table above.

## Sequencing

The earlier PRs are: search highlighting (done on this branch's base), then the match line and searching definitions and examples. This design splits into two parts by what each needs.

```mermaid
flowchart LR
    H[Search highlighting] --> M[Match line +<br/>search definitions and examples]
    M --> B["Part B: section toggle"]
    D[develop] --> A["Part A: create row, empty state,<br/>filter icon, labels, announcement"]
    A -.-> B
```

**Part A needs nothing from search-more-fields and could ship first, on its own:**

- the smaller create row, and hiding it for an existing headword (the row, its centered copy and the diacritics hint are all on develop today)
- the empty search state at the top of the list, in the list
- "Filters are on. Clear filters", and the truthful funnel icon (`SearchFilter` exposes `filtersActive` and `clearFilters()`)
- the accessible name on the view options button
- the search-result announcement (without the "N more" sentence)
- the larger space at the end of the list

**Part B needs the search-more-fields work** (the second query, the capped count, the match line):

- the section toggle, which replaces that PR's action row, heading and "Hide"
- the scroll-into-view fix
- the "N more" sentence in the announcement

If search-more-fields lands first with the UI from its proposal, part B is a small follow-up. If part A lands first, the search-more-fields PR can be written against the toggle from the start and never ship the three-control version. The second order is less churn for users and translators.

Tests that encode the old behavior and need to change with part A:

- `tests/ui/entries-list.test.ts`, "searching an existing entry after load shows it": expects the create row beside an exact match. It should expect no create row, and a second case should cover a partial match.
- Tests that filter rows with `hasNotText: 'Add to dictionary'` keep working.
- `tests/ui/match-diacritics.test.ts` and `tests/ui/morph-type-filter.test.ts`: check for assertions on the funnel icon or the position of "No words found".

Prototype shortcuts to redo for a real change: the exact-headword check always runs its own query (when the sort is Best match it can read the first loaded rows instead); the new strings are not extracted; no tests were written.

## Docs pages to update

- `docs/site/fw-lite/getting-started.md`, "Open it and edit a word": it names **New Word** and the view options icon. Both keep their names, so no wording has to change. It is the right place for one sentence on the search-first way to add a word, for example: "You can also search for the word first: if it isn't in the dictionary yet, select **Add to dictionary** at the end of the results."
- Screenshots under `docs/site/static/img/fw-lite/` that show the word list: the funnel icon changes from filled to outline in the default view. Regenerate with `task docs:screenshots`.
- There is no docs page on searching or filtering yet. When search-more-fields ships, it deserves a short section (what is searched, the 3 letter rule, "N more in definitions and examples"); that belongs to that PR.

## Risks

- **Hiding the create row for an existing headword removes the one-tap way to add a homograph.** It moves to **New Word**. If homograph entry turns out to be common search-then-add work, the cheap fix is to show the row again with different words ("Add another"), not to bring back the old behavior.
- **The exact-headword check is one more query per search**, of 5 rows. It runs after the results are shown and its answer is dropped if the search moved on. On FieldWorks projects a search is a scan, so there the real change should read the loaded rows when the sort is Best match.
- **Open, the toggle has no box and no color.** That it closes the section is said by the up chevron at its end, the hover or press tint, and the fact that the user just pressed it there. It is the convention of an accordion header, and worth watching in a usability test.
- **Closed, the toggle is again an outlined box under a dashed box**, with a line between them. This is the trade the user chose for a control that reads as an action.
- **The pinned toggle covers 56px of the list** while the open section is scrolled. On a short phone screen that is most of one row.
- **"Filters are on" counts the unread-comments toggle and a changed morph type** as filters, and "Clear filters" resets all of them. That is what the Filters popup's Reset does, minus clearing the search text.
- **The funnel icon changes for every Lite user** from filled to outline. That is the fix, but it is a visible change with no action on their part.
- **Not verified**: right-to-left layout, a screen reader, WebKit, and real devices. The prototype was checked in Chromium at desktop and phone widths, light and dark.
