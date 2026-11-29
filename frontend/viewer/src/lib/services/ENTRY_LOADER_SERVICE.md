# EntryLoaderService

On-demand entry loading with batch caching for virtual scroll.

## Reset Flow

```mermaid
flowchart TD
    A[Filter change] --> B[scheduleFilterReset]
    B --> |cancels pending event reset| C[debounce]
    C --> D[executeReset quiet=false]
    D --> E[Fetch count + first batch]
    E --> F[Clear cache + store first batch + update totalCount]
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

- **Filter reset** shows loading state, fetches the count and batch 0 together, then swaps them in at once (the first rows render from cache: no skeleton phase, no row-level load delay)
- **Event reset** is "quiet" - no loading flash, preloads viewed batches
- Events during filter reset are queued and processed after
- Filter reset cancels any pending event reset (will be superseded)
- Generation counter invalidates stale async operations
- Resets can overlap (a new one starts while an older one is still waiting); only the most recently started one publishes
- The initial load is a filter reset too (without the debounce), so changes and events during it are applied after it
