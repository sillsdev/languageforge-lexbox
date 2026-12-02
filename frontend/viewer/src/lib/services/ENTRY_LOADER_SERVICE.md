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

- **Filter reset** shows loading state; the old results stay cached and shown until the new count and first batch replace them in one swap
- **Event reset** is "quiet" - no loading flash, preloads viewed batches
- Events during filter reset are queued and processed after
- Filter reset cancels any pending event reset (will be superseded)
- Generation counter invalidates stale async operations
