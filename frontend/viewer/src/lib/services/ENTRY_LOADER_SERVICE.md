# EntryLoaderService

Loads the entries list for the current search, filter and sort ("the query").

## The one idea

The list shows `results`: the count for one query plus the entries loaded so far, by row index.
A refresh builds a new `results` and swaps it in with one assignment. Nothing else changes what the list shows.

So the previous results stay on screen until the new ones are ready, and anything derived from `results`
(the rows, the "Add to dictionary" row, the empty state) changes in the same update.
Work that finishes late writes into results that are no longer shown, so it needs no guard.

```mermaid
flowchart TD
    A[Query changes] --> |"wait 150ms, or 400ms for a 1-2 character search"| R[refresh]
    B[Data changes: refreshSoon] --> |wait 600ms| R
    R --> Q{Query differs from results.query?}
    Q --> |yes| T[Fetch count + first batch, querying = true]
    Q --> |no| V[Fetch count + the rows on screen]
    T --> N{Newest refresh, for the current query?}
    V --> N
    N --> |yes| S[Swap in new results]
    N --> |no| D[Drop]
    E[A skeleton row stays mounted 250ms] --> L[loadRow: fetch its batch into results]
```

## Pieces

| Piece | What it is |
|---|---|
| `results` | What the list shows. `undefined` until the first load |
| `loading` | Derived: `results` are not for the current query yet. Covers the debounce and the query |
| `querying` | A query for a changed query is running. The list uses it for the delayed progress bar |
| `error` | The last failed query or batch load. Cleared when the query changes or a refresh succeeds |
| `refreshSoon()` | The data may have changed: reload the rows on screen, quietly |
| `retry()` | Refresh now after a failure. The list's "Try again" button calls it |
| `loadRow(index)` | Load the batch holding a row, once. The list calls it for skeleton rows that stay on screen |
| `getNextEntry(id)` | The entry after one, looked up again if a refresh lands meanwhile. A task's Next uses it |

## Rules

- Nothing loads until `ready()` is true (the list waits for writing systems, which can set the sort). The first load then runs at once.
- One timer schedules refreshes. A query change restarts it; a data change restarts it too, unless a query change is already waiting on it.
- Refreshes can overlap. Only the newest one swaps its results in, and only if the query hasn't changed since it started.
- A data change that arrives while a query runs doesn't restart it: one more refresh runs after it lands, since it may have missed the change.
- A failed `loadRow` shows only through `error` and can be retried. `getOrLoadEntryByIndex` rejects instead.
- Lazy batches are fetched with `results.query`, not the live query, so they always match the rows around them.
- Concurrent `getOrLoadEntryIndex` calls for one entry and one `results` share a single `getEntryIndex` query (it filters and sorts the whole entry set).
