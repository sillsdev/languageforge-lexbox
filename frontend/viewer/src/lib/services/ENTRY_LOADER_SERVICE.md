# EntryLoaderService

On-demand entry loading with batch caching for virtual scroll.

## Reset Flow

```mermaid
flowchart TD
    A[Filter change] --> B[scheduleFilterReset]
    B --> |cancels pending event reset| C[debounce]
    C --> D[executeReset quiet=false]
    D --> E[Fetch count + batch 0]
    E --> F[Clear cache + preload batch 0 + update totalCount]
    F --> G[If success, bump generation]

    H[Entry update/delete] --> I{filterResetInFlight?}
    I --> |yes| J[Set eventPendingAfterFilterReset]
    I --> |no| K[scheduleEventReset]
    K --> L[debounce 600ms]
    L --> M[executeReset quiet=true]
    M --> N[Fetch count + viewed batches]
    N --> O[Clear cache + preload viewed batches]
    O --> P[If success, bump generation]

    G --> Q{eventPendingAfterFilterReset?}
    Q --> |yes| K
    Q --> |no| R[Done]
    P --> R
```

## Key Behaviors

- **Filter reset** (the query changed) shows loading state; the old results stay cached and shown until the new count and first batch replace them in one swap
- **Quiet reset** (an entry or comment event) has no loading state and preloads the viewed batches
- Events during filter reset are queued and processed after
- Filter reset cancels any pending event reset (will be superseded)

## State

| Field | Meaning |
|---|---|
| `totalCount` | Count of the committed results; `undefined` until the first load commits |
| `committedSearch` | The search the committed results belong to. It lags the search box while a reset is pending, so UI that describes the results (the create row, the empty state) reads this |
| `loading` | True from a filter change until its results commit, debounce included |
| `querying` | True only while a filter reset's query runs. The list uses it for the delayed progress bar |
| `generation` | Bumped when a reset commits and on destroy. Async work started under an older generation is dropped, and the list keys its rows by it |
