# FW Lite plugins

A plugin is **one self-contained HTML file**, written by a project member (usually with AI help),
that runs inside FW Lite and works with the open project's dictionary data. The `Plugin` CRDT
entity carries only metadata (name, description, extracted manifest, file reference); the HTML
itself is stored as a **media resource** — the same Harmony `RemoteResource` path audio and
pictures use — so the bytes upload/download on demand and work offline once cached. FieldWorks
sees them under `LinkedFiles/Plugins`, but they are not ordinary linked files: FLExBridge's
send/receive only includes `AudioVisual`, `Others` and `Pictures`, so a FLEx user's S/R won't
record edits to them. Plugin files are immutable: each edit uploads a new content-named file and
repoints the entity, so synced/cached copies can never go stale. The replaced file is deleted from
the CRDT, but its server copy stays until sillsdev/harmony#168.

## Architecture

```mermaid
flowchart LR
    subgraph iframe [sandboxed iframe — opaque origin]
        SDK[plugin-sdk.js<br/>window.fwlite] --> P[plugin HTML/JS]
    end
    SDK <-- postMessage --> HOST[plugin-host.ts]
    HOST --> ADAPTER[plugin-api-adapter.ts<br/>plugin API v1]
    ADAPTER --> API[IMiniLcmJsInvokable]
    ADAPTER --> CONFIRM[write-confirm dialog<br/>live: apply · preview: show only]
    ADAPTER --> STORE[plugin-local-data.ts<br/>localStorage]
    SVC[plugin-service.svelte.ts] --> API
    SVC --> FILES[media resources<br/>getFileStream / saveFile]
```

## Pages

- **`PluginsView`**: the project's plugins (Run, Edit, Export, ...) and, for managers only, a shelf of
  the bundled `examples/`. Nothing is in a project until a manager adds it.
- **`PluginRunView`** (`/plugins/:id`): runs a saved plugin `live`, behind the first-run consent card.
- **`studio/PluginStudioView`**: one page for trying an example (`/plugins/examples/:key`), building a new
  plugin (`/plugins/new`) and editing one (`/plugins/:id/edit`); managers only. The draft runs in a
  `preview` sandbox on the left; tabs on the right hold the AI loop (download a prompt file to attach
  in any AI chat, since some chats cut long pastes short, then paste the reply), the source and the
  details. Editing a saved plugin shows the Run page's consent card (`PluginConsentCard`) until
  its saved version has run consent on this device. A pasted or uploaded version that newly
  declares `internet` asks before it runs (the preview runs it at once). An example changed before adding is saved as "… (custom)". A pasted
  version is reviewed against the saved plugin or example: new permissions are flagged, with a
  follow-up prompt asking the AI to remove them. Drafts aren't kept: leaving with unsaved work asks
  first (`$lib/utils/leave-guard.ts` covers the sidebar).
  The view is a thin shell: `studio/plugin-studio.svelte.ts` (`PluginStudio`, shared through
  context) holds the state and rules, and the header, preview, tab panels (`studio/panels/`) and
  dialogs read it with `useStudio()`. User-facing text stays in the components. Keep input a tab
  must not lose in the class: a tab's panel unmounts when another tab is picked.
- **`PluginSandbox`**: the iframe, host wiring, write dialog and navigation teardown, shared by the
  run view and the studio. Its `writeMode` is the only difference between them.

## Modules

- **`plugin-manifest.ts`** parses what a plugin declares about itself in `<meta name="fwlite-plugin-*">`
  tags: `permissions` (`internet`, `edit`, `microphone`), `contexts` (`entry`), `requires` (`comments`, `history`).
  The manifest is extracted into the entity at save time (so lists and the entry menu never need the
  file) and re-parsed from the actual HTML wherever it matters for safety.
- **`plugin-service.svelte.ts`** owns persistence: uploading the HTML as a content-hash-named media
  file, building the entity, fetching HTML back (with offline/error outcomes), and carrying
  device-local grants across local edits.
- **`plugin-srcdoc.ts`** composes the document the iframe runs: injects the SDK and, unless the
  plugin declares the `internet` permission, a CSP `<meta>` that blocks network fetches and form
  submissions (`form-action 'none'`). The result
  is loaded via a revocable Blob URL (not a `srcdoc` attribute or retained state) so multi-MB plugin
  HTML stays GC-able; the on-disk cache file remains the source of truth. The iframe uses
  `sandbox="allow-scripts allow-forms allow-modals allow-downloads"` — critically **without**
  `allow-same-origin`, so the plugin gets an opaque origin: no cookies, no app localStorage, no
  `window.parent` DOM access. Neither the sandbox nor the plugin's own CSP can stop a script
  navigating its own frame to another origin with data in the URL; only the embedding page's
  `frame-src` governs that. So `installPluginFramePolicy` puts `frame-src blob: data:` on the app
  page, from script so every host gets it, and PluginSandbox stops a plugin that tries. That policy
  covers every iframe on the app page for good, and the plugin document inherits it, so `internet`
  plugins can't navigate away or embed other sites either. One hole the code and copy are honest
  about is still open: WebRTC (STUN/DNS) is outside CSP.
- **`plugin-sdk.js`** is injected verbatim into every plugin and exposes the `fwlite` global.
  It is plain dependency-free JS by design.
- **`plugin-host.ts`** answers exactly one iframe (verified by window identity), forwards requests
  to the adapter, and caps in-flight requests. RPC errors are returned to the plugin, not the app's
  error handler.
- **`plugin-api-adapter.ts`** is the *entire* API surface plugins can reach (v1): the
  `PluginApiMethods` interface, an arg-decoder table (both compiler-checked to stay in sync), and
  the implementation. Reads are open; writes require the `edit` permission AND per-operation user
  approval with a complete field-level preview. In `preview` write mode (the studio) every write is
  validated and shown the same way, then rejected with code `preview` and never applied; `saveFile`
  rejects, and plugin storage lives in memory. `updateEntry` has compare-and-swap semantics
  (`conflict` error) so the preview provably matches the real effect. Comments/history are
  capability-gated areas a host may not support. Filters are structured — the gridify syntax is
  not exposed.
- **`plugin-local-data.ts`** provides per-plugin key-value storage (plugins have no storage of
  their own) and the two device-local, content-hash-pinned grants: run consent and write trust
  ("Always allow"). A local edit re-pins run consent but drops "Always allow" (granted to the old
  code); changes arriving via sync ask again.
- **`plugin-prompt.ts`** generates the project-aware AI prompt (writing systems, parts of speech,
  domains, entry count baked in), closed by either a new plugin's description or, to change a
  plugin, its current HTML plus the requested change. It doubles as the public API documentation — **keep it in sync
  when changing the SDK or adapter**.

## Versioning rules

The plugin API is a public contract: team members will have working plugins stored in their
projects. For `fwlite` (SDK + adapter):

- Adding methods/fields is fine.
- Never remove or change the behavior of an existing method within v1; if unavoidable, bump
  `PLUGIN_API_VERSION` and keep v1 behavior for plugins that expect it.
- The `Plugin` CRDT entity and its change classes are forever — see `backend/FwLite/AGENTS.md`.
- New optional host features go through `capabilities` + the `requires` manifest, so plugins can
  run on hosts that lack them (e.g. a future FieldWorks host without comments/history).

## Security model (summary)

1. Opaque-origin sandbox — no app/API/cookie access, only postMessage. This also means no
   `getUserMedia`, so the app captures for the plugin: `recordAudio`/`capturePhoto` open app
   dialogs, and `startRecording` (needs `microphone`) records behind an app-owned badge with a
   Stop button, capped at 60 s and stopped when the view is hidden or closed. A capture comes back
   pending (`{id, mimeType, data}`) and is saved only when an approved write uses its id where a
   media reference goes; the adapter uploads it then and swaps in the real reference. Pending
   captures die with the adapter (view closed or reloaded). `saveFile` stays hidden.
2. Offline by default — CSP blocks network fetches and form submissions unless the plugin declares
   `internet` (surfaced as a badge in the UI and on the consent screen), and `frame-src` on the
   app page stops any plugin navigating its frame to another origin. This is a strong barrier, not
   an absolute one: WebRTC is outside CSP. The consent card says "not allowed", not "can't".
3. Consent per content hash (name + description + HTML) before first run on each device.
4. Reads are open (same data the user can already see). Writes need the declared `edit` permission
   and are user-approved per operation — or auto-approved with ambient notifications once the user
   picks "Always allow for this plugin" (hash-pinned, per project, per device, revocable from the
   plugin card and the run toolbar). A plugin refused three times in a row is stopped.
5. Write previews are complete and honest: full recursive diffs against the entry's REAL current
   state (compare-and-swap), no silent truncation, bidi/control characters stripped.
6. Only project managers can add/edit/delete plugins (enforced in `CrdtPluginApi`).
7. Off on Android: the Blazor WebView bootstrap there forwards every window message to JSInterop
   without checking its source, so a plugin frame could reach the app (#2917; see
   `feature-service.ts`).

## Testing

`frontend/viewer/tests/ui/plugins/` runs against the in-browser demo project
(`task test:ui-standalone -- plugins/`), one file per aspect, with shared helpers in
`plugin-helpers.ts`:

- `sandbox.test.ts`: what a plugin must not be able to do (send data out, leave its frame, spoof
  app messages) and that the `internet` permission lifts the network block.
- `export.test.ts`: files a plugin hands the user (blob: and data: downloads).
- `capture.test.ts`: recording and photo capture against Chromium's fake microphone, and that
  nothing is saved until an approved write uses the capture.
- `plugins.test.ts`: everything not split out yet: consent, the postMessage bridge, write
  approval/trust, preview writes, the examples shelf and the studio flows (new, customized example,
  edit with a new permission, leave guard). It also runs every example in the studio preview.

Every example starts with the same pasted CSS block (tokens matching `plugin-prompt.ts`'s skeleton)
and the same state markup the per-example test checks: `#loading` (hidden once loaded), `#error`
(hidden), `#empty` or `#app` visible, an `<h1>` equal to its `index.ts` name, and no horizontal
scrolling at phone width. Keep the examples and the prompt's skeleton in step: AI-written plugins copy
their look.

New tests go in the file for their aspect, or a new one (`studio`, `writes`, ...); move tests out of
`plugins.test.ts` when you touch them. The demo project seeds two example plugins (see
`examples/`), and `__PLAYWRIGHT_UTILS__.setProjectRole` turns its user into a non-manager.
Unit tests live next to their modules (`*.test.ts`).
