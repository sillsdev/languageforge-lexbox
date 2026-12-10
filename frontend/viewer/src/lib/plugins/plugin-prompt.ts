import type {IMiniLcmJsInvokable} from '$lib/dotnet-types';

/**
 * User-toggleable steering for the generated prompt. These shape the *instructions given to the AI*;
 * they do not restrict what a finished plugin can technically do (the app enforces that separately).
 */
export interface PluginPromptOptions {
  /** Plugin is only for this project, so it may reference its ids. Default true. */
  projectSpecific?: boolean;
  /** Should work well on small / mobile screens. Default true. */
  mobile?: boolean;
  /** Add broad steering to treat sacred/cultural/traditional content respectfully. Default false. */
  culturalSensitivity?: boolean;
  /** The plugin may modify the dictionary (every write is still user-confirmed). Default true. */
  allowEdits?: boolean;
  /** The plugin may use the internet. Default false (offline-first). */
  internet?: boolean;
}

/** Placeholder used when the user copies the prompt without describing their plugin first. */
const DESCRIPTION_PLACEHOLDER =
  'REPLACE THIS PARAGRAPH with a description of the plugin you want — what it shows or does, roughly how it should look, and anything it should save between sessions.';

/**
 * The closing section that tells the AI what to build. Kept separate from {@link buildPluginPrompt}
 * so the user's description can be spliced in with a cheap string op on every keystroke, without
 * re-running the project-data queries that build the body.
 */
export function pluginTaskSection(description: string): string {
  return `---

## What I want the plugin to do

${description.trim() || DESCRIPTION_PLACEHOLDER}`;
}

const CHANGE_PLACEHOLDER =
  'REPLACE THIS PARAGRAPH with the change you want — what should work differently, look different, or be added.';

/**
 * The closing section for changing an existing plugin: its complete current HTML plus the change
 * the user asked for. Appended to the same {@link buildPluginPrompt} body as a new plugin's prompt,
 * so the AI gets the API guide and project context either way.
 */
export function pluginChangeSection(currentHtml: string, change: string): string {
  // A four-backtick fence, so a ``` inside the plugin (e.g. in a comment) can't end the block early.
  return `---

## The plugin as it is now

This is the complete current HTML of the plugin. Change it as described below and reply with the WHOLE updated file — one complete HTML document from \`<!DOCTYPE html>\` to \`</html>\`, not a diff or an excerpt. Keep everything else working as it does now, and don't add permissions (\`internet\`, \`edit\`, \`microphone\`) or contexts the change doesn't need.

\`\`\`\`html
${currentHtml}
\`\`\`\`

## The change I want

${change.trim() || CHANGE_PLACEHOLDER}`;
}

/**
 * Builds the project-aware body of the prompt users paste into an AI assistant (Claude, ChatGPT, …)
 * to have it write a plugin. Append {@link pluginTaskSection} to get the complete prompt. Kept in
 * English on purpose: it addresses the AI, not the user, and English prompts work best across models.
 * The embedded API documentation is the authoritative public reference for plugin API v1 — keep it in
 * sync with plugin-sdk.js and plugin-api-adapter.ts.
 */
export async function buildPluginPrompt(
  api: IMiniLcmJsInvokable,
  project: {projectName: string; projectCode: string},
  options: PluginPromptOptions = {},
): Promise<string> {
  const projectSpecific = options.projectSpecific ?? true;
  const mobile = options.mobile ?? true;
  const culturalSensitivity = options.culturalSensitivity ?? false;
  const readOnly = !(options.allowEdits ?? true);
  const internet = options.internet ?? false;
  const [writingSystems, partsOfSpeech, semanticDomains, entryCount] = await Promise.all([
    api.getWritingSystems(),
    api.getPartsOfSpeech(),
    api.getSemanticDomains(),
    api.countEntries(undefined, {}),
  ]);

  function describeWs(ws: {wsId: string; name: string; isAudio: boolean}, index: number): string {
    return `  - \`${ws.wsId}\` — ${ws.name}${index === 0 ? ' (default)' : ''}${ws.isAudio ? ' (audio-only, skip for text)' : ''}`;
  }
  const vernacular = writingSystems.vernacular.map(describeWs).join('\n') || '  - (none)';
  const analysis = writingSystems.analysis.map(describeWs).join('\n') || '  - (none)';

  function firstName(name: Record<string, string>): string {
    return Object.values(name).find(value => value) ?? '(unnamed)';
  }
  const posList = partsOfSpeech.slice(0, 40)
    .map(pos => `  - ${firstName(pos.name)} (\`${pos.id}\`)`)
    .join('\n') || '  - (none defined yet)';
  const domainSample = semanticDomains.slice(0, 15)
    .map(domain => `\`${domain.code}\` ${firstName(domain.name)}`)
    .join(', ');

  const networkRequirement = internet
    ? `4. **Internet is allowed.** This plugin may fetch external resources/APIs. Add \`internet\` to the permissions meta in \`<head>\` — e.g. \`<meta name="fwlite-plugin-permissions" content="internet edit">\` — so the app lifts the network block (it shows the user an "internet" badge). Still don't send dictionary data anywhere the task doesn't require.`
    : `4. **No network access.** A Content-Security-Policy blocks all fetches and external resources — keep everything inline and offline. (If a task genuinely needed the internet it would be enabled explicitly; assume it is not.)`;

  const writesRequirement = readOnly
    ? `6. **Read-only plugin.** Do not modify the dictionary: never call \`createEntry\`, \`updateEntry\`, or \`applyChanges\`, and do NOT declare the \`edit\` permission. Read, display, and analyze only.`
    : `6. **Writes need the \`edit\` permission and are user-approved.** Add \`<meta name="fwlite-plugin-permissions" content="edit">\` in \`<head>\` (without it, write calls are rejected outright). Every \`createEntry\`/\`updateEntry\`/\`applyChanges\` call pops up a confirmation dialog in the app showing exactly what will change. If the user declines, the promise rejects with \`error.code === 'permission-denied'\`: a normal outcome, never a crash. Classify every write failure with the \`writeOutcome\` helper under "Writing" and show its message.`;

  const captureRequirement = readOnly
    ? `**No microphone or camera**: \`getUserMedia\` fails in the sandbox, so don't build recording or photo-capture features.`
    : `**No direct microphone or camera**: \`getUserMedia\` fails in the sandbox. Record audio and take pictures through the app instead (see "Recording audio & taking pictures").`;

  const writingSection = readOnly ? '' : `### Writing (each call = one user confirmation dialog)

\`\`\`ts
fwlite.createEntry(entry): Promise<Entry>
// Provide only the fields you have; ids and empty collections are filled in for you:
// {lexemeForm: {ws: 'word'}, senses: [{gloss: {ws: 'meaning'}, semanticDomains: [domainObj], partOfSpeechId?: id}]}
// semanticDomains items must be objects obtained from getSemanticDomains(). partOfSpeechId is a POS id (read back as sense.partOfSpeech).

fwlite.updateEntry(before, after): Promise<Entry>
// 'before' = the entry exactly as you fetched it; 'after' = a modified deep copy.
// Only the differences are applied, so concurrent edits to other fields survive.
// 'before' must still match the entry's current state: if someone edited the entry since you
// fetched it, the call rejects with error.code === 'conflict' — re-fetch, re-apply your edit, retry.

fwlite.applyChanges(operations): Promise<Entry[]>
// Several changes behind ONE confirmation dialog (instead of one dialog per write). Use this when
// you have a batch — e.g. a contribution game submitting multiple entries at once.
// operations: Array<{type:'createEntry', entry} | {type:'updateEntry', before, after}>
// Resolves to the resulting entries, in order.
\`\`\`

Copy this helper verbatim and use it in every write's \`catch\`, so all plugins classify failures and word them the same way:

\`\`\`js
function writeOutcome(err) {
  var code = err && err.code;
  return !err ? 'saved' : code === 'preview' ? 'preview' : code === 'permission-denied' ? 'declined' : code === 'conflict' ? 'conflict' : 'error';
}
var WRITE_NOTE = {
  preview: 'Preview only: nothing was saved. Add the plugin to the project to save for real.',
  declined: 'Not saved, because the change wasn’t approved.',
  conflict: 'Not saved, because someone changed this entry at the same time. Try again.'
};
\`\`\`

- \`'preview'\`: the plugin is being tried out before it was added to the project. Every write is shown, then rejected. Show \`WRITE_NOTE.preview\`, not the declined message: the user didn't decline anything.
- \`'declined'\`: show \`WRITE_NOTE.declined\`, keep whatever the user typed or picked so they can try again, and don't retry on your own. FW Lite stops a plugin after three declines in a row. In a batch flow, pause and let the user choose to retry, skip or stop.
- \`'conflict'\` (updates only): re-fetch the entry and retry once yourself; if it fails again, show \`WRITE_NOTE.conflict\`.
- \`'error'\`: say what went wrong (\`err.message\`) and keep the user's input.

### Recording audio & taking pictures

Your iframe can't open the microphone or camera, so the app captures for you. Every capture comes back **pending**: the app holds it, nothing is saved, and the user decides whether to keep it.

\`\`\`ts
fwlite.recordAudio({label?}): Promise<Capture | null>   // opens the app's recording dialog; null if the user closes it
fwlite.capturePhoto({label?}): Promise<Capture | null>  // opens the app's picture dialog (choose a file, or the camera on phones)
// label: what to record or photograph, e.g. the headword; shown in the dialog as plain text.

fwlite.startRecording({maxSeconds?}): Promise<void>  // records with YOUR UI; resolves once recording has started
fwlite.stopRecording(): Promise<Capture>             // ends it and resolves to the take
fwlite.onRecordingStopped(callback): () => void      // callback({reason}) when the app ends a recording; returns unsubscribe
// Capture: {id: string, mimeType: string, data: Blob}
\`\`\`

Pattern: **capture → let the user check it → attach with a normal write.**

1. Capture, then play or show \`capture.data\` (\`URL.createObjectURL(capture.data)\`) so the user can check it, and offer to redo it.
2. To keep it, put \`capture.id\` where a media reference goes in \`createEntry\`/\`updateEntry\`/\`applyChanges\`: as the value of an audio writing system (e.g. \`after.lexemeForm[audioWsId] = capture.id\`), or as a picture's \`mediaUri\` (\`sense.pictures.push({id: crypto.randomUUID(), mediaUri: capture.id, caption: {}})\`). The app saves the file only if the user approves that write, and stores the real media reference in its place. The entry you get back holds the real reference.
3. If the write is declined or fails, the capture stays pending: let the user try the save again. Captures are thrown away when the plugin closes or reloads, so don't store \`capture.id\` in \`fwlite.storage\`.

\`recordAudio\`/\`capturePhoto\` need no permission: the user acts in the app's own dialog each time. Use them for occasional captures.

\`startRecording\`/\`stopRecording\` suit recording many items in a row with your own record button (tap to start and stop, or hold to record). They need \`microphone\` in the permissions meta (e.g. \`<meta name="fwlite-plugin-permissions" content="edit microphone">\`); without it they reject with \`'permission-denied'\`, as they do when the user blocks the microphone. While recording, the app shows a "Recording" badge with a Stop button. A take lasts at most \`maxSeconds\` (default and maximum 60). The app also ends a recording when the user presses its Stop button or the plugin is hidden: \`onRecordingStopped\` fires with \`reason\` \`'limit'\`, \`'user'\` or \`'hidden'\`, and \`stopRecording()\` still resolves to that take. Starting while a recording runs rejects with \`'invalid-state'\`.

Feature-detect with \`fwlite.capabilities.recordAudio\`, \`fwlite.capabilities.capturePhoto\` and \`fwlite.capabilities.microphone\` (whether this device can record without a dialog), and hide what isn't there.

`;

  const projectSection = projectSpecific
    ? `## This project

This plugin will run inside **${project.projectName}** (code \`${project.projectCode}\`). You may reference its writing systems, part-of-speech ids, and semantic domain codes below — but **don't hard-code them unless it genuinely simplifies the code or adds real value**. Prefer reading them at runtime (\`getWritingSystems\`, \`getPartsOfSpeech\`, \`getSemanticDomains\`); equally, don't force awkward abstraction where a direct reference is clearly simpler. Use good judgement.

- Entries: ~${entryCount}
- Vernacular writing systems (the language being documented):
${vernacular}
- Analysis writing systems (meanings/translations):
${analysis}
- Parts of speech:
${posList}
- Semantic domains: ${semanticDomains.length} defined${domainSample ? ` — e.g. ${domainSample}` : ''}`
    : `## Make it portable

This plugin should work in **any** project, so **don't hard-code** writing-system codes, semantic-domain codes, or part-of-speech ids. Discover them at runtime (\`getWritingSystems\`, \`getPartsOfSpeech\`, \`getSemanticDomains\`) and handle the case where the ones you expect don't exist. (For reference only, the current project has ~${entryCount} entries and ${writingSystems.vernacular.length} vernacular writing system(s) — don't rely on those specifics.)`;

  const responsiveGuidance = mobile
    ? `- **Responsive**: must work from a 360px phone to a desktop; no horizontal page scrolling. Test your layout mentally at both sizes.`
    : `- **Layout**: target desktop/tablet. You don't need to fully support small phones — support them where it's cheap, but it's fine to require a larger screen if mobile would add significant complexity. Still avoid gratuitous horizontal scrolling.`;

  const culturalSection = culturalSensitivity ? `## Cultural sensitivity

Some vernacular content may be sacred, sensitive, or culturally significant to the language community. Treat all language data with respect: don't trivialize, gamify, or expose it carelessly, and present it plainly when in doubt. When something feels sensitive, err toward restraint.

` : '';

  const skeletonMetaTokens = [...(readOnly ? [] : ['edit']), ...(internet ? ['internet'] : [])];
  const skeletonPermissionsMeta = skeletonMetaTokens.length
    ? `<meta name="fwlite-plugin-permissions" content="${skeletonMetaTokens.join(' ')}">\n`
    : '';

  return `# Write a plugin for FieldWorks Lite (FW Lite)

You are writing a **plugin** for FW Lite, a dictionary-editing app used by language communities and linguists. A plugin is **one self-contained HTML file** that FW Lite runs in a sandboxed iframe and connects to the open dictionary project through a small JavaScript API.

## Hard requirements

1. **Output exactly one complete HTML file** (\`<!DOCTYPE html>\` through \`</html>\`). The user will copy-paste it as-is.
2. **Fully self-contained**: all CSS and JavaScript inline. No external scripts, stylesheets, fonts, or images (embed small images as data: URIs if needed). No build step, no modules, no frameworks.
3. **Sandboxed environment**: the plugin runs in an opaque-origin iframe. \`localStorage\`, \`sessionStorage\`, and cookies are **unavailable** — persist data with \`fwlite.storage\` instead. \`alert\`/\`confirm\` work; popups don't. The plugin must stay on its own page: links or redirects to other sites and \`<iframe>\`s of other sites are blocked, and a plugin that navigates away is stopped. ${captureRequirement}
${networkRequirement}
5. A global **\`fwlite\`** API object is injected before your code runs. Data becomes available once \`fwlite.ready\` resolves — structure your code as \`fwlite.ready.then(init)\`.
${writesRequirement}

## What FW Lite already provides — don't rebuild these

Your plugin runs inside app chrome that already gives you the following. Build on these instead of duplicating them — it keeps plugins small and consistent, and avoids bugs (a hand-rolled fullscreen button, for instance, usually just breaks):

- **Fullscreen** — a fullscreen button in the plugin toolbar; once fullscreen the app shows its own exit control (and Esc exits). Do **not** add your own fullscreen button.
- **Reload** — a reload button in the toolbar. Do **not** add your own.
- **Back** — a button to leave the plugin and return to the list.
- **Theme** — light/dark via \`fwlite.theme\`, which follows the app. Drive your colors from it; don't build a theme switcher.
- **Toasts** — \`fwlite.notify(message)\` shows an app notification. Use it instead of building your own.
- **Persistent storage** — \`fwlite.storage\` for saving data between sessions.
- **Viewing & editing entries** — \`fwlite.openEntry(id, {mode})\` opens the app's own view/edit dialog over your plugin. Don't rebuild an entry editor.
- **Change approval** — every write shows the user exactly what will change, so you never build confirmation UI.
- **Downloading media** — \`fwlite.getMedia\` fetches audio/picture files for you (downloading on demand).

## The \`fwlite\` API (v1)

All methods return Promises.

### Reading

\`\`\`ts
fwlite.ready: Promise<{apiVersion: 1, project: {projectName, projectCode}, theme: 'light'|'dark', permissions: string[], capabilities: {openEntryModes: string[], comments: boolean, history: boolean, recordAudio: boolean, microphone: boolean, capturePhoto: boolean}}>
fwlite.project      // {projectName, projectCode} — available after ready
fwlite.theme        // 'light' | 'dark' — the app's current theme; also respect prefers-color-scheme
fwlite.capabilities // what this app build supports; feature-detect before using optional modes and capture
fwlite.context      // {entryId?: string} — launch context; entryId is set only when opened from an entry

fwlite.getWritingSystems(): Promise<{vernacular: WritingSystem[], analysis: WritingSystem[]}>
// WritingSystem: {wsId: string, name: string, abbreviation: string, font: string, isAudio: boolean, exemplars: string[]}
// The first item in each array is the default (the primary orthography). See "Writing systems & headwords" below:
// isAudio writing systems hold audio-file references, NOT text — never display their values; skip them for text.

fwlite.getEntries(query?): Promise<Entry[]>
// query: {
//   search?: string,                 // full-text search
//   limit?: number,                  // default 100, max 1000
//   offset?: number,                 // for paging
//   filter?: {
//     semanticDomainCode?: string,   // entries with a sense in this semantic domain
//     partOfSpeechId?: string,       // entries with a sense of this part of speech
//     missingGlossWs?: string,       // entries with no sense glossed in this writing system
//     missingExampleWs?: string,     // entries where no sense has an example sentence in this writing system
//     missingPartOfSpeech?: boolean, // entries having a sense with no part of speech
//   },                               // all filter conditions compose with AND
//   sort?: {writingSystem?: string, ascending?: boolean},  // sorts by headword
// }
// Filtering runs on the real backend; against the in-browser demo project filters may return
// unfiltered results, so also verify entries client-side if correctness matters.
fwlite.countEntries(query?): Promise<number>   // query: {search?, filter?}
fwlite.getEntry(id): Promise<Entry | null>
fwlite.getPartsOfSpeech(): Promise<{id: string, name: MultiString}[]>
fwlite.getSemanticDomains(): Promise<{id: string, name: MultiString, code: string}[]>

fwlite.getMedia(mediaUri): Promise<{data: ArrayBuffer, fileName?: string, mimeType?: string} | null>
// Fetches an audio recording or picture. Pass an audio writing-system value (see below) or a
// sense picture's \`mediaUri\`. The app downloads the file automatically on first use, so this can
// take a moment and returns null when offline or not found — always handle null.
\`\`\`

### Audio & pictures

Recordings and images aren't inlined in the entry data — you get a **reference** and fetch the bytes with \`fwlite.getMedia(ref)\`:
- **Audio**: an audio writing system (\`isAudio: true\`) stores a media reference as its value in a multistring (e.g. \`entry.lexemeForm['seh-Zxxx-x-audio']\`, or a sense/example audio field). Pass that value to \`getMedia\`.
- **Pictures**: each sense has \`sense.pictures: {id, mediaUri, caption}[]\`. Pass \`picture.mediaUri\` to \`getMedia\`.

\`getMedia\` may download on first use and can fail offline (returns \`null\`) — show a loading state and degrade gracefully. Build something usable inside your iframe from the bytes:

\`\`\`js
const media = await fwlite.getMedia(ref);
if (media) {
  const url = URL.createObjectURL(new Blob([media.data], {type: media.mimeType || ''}));
  audioEl.src = url;   // or imgEl.src = url;  (revoke with URL.revokeObjectURL when done)
}
\`\`\`

### Comments (read-only)

\`\`\`ts
fwlite.getCommentThreads({subjectType, subjectId, includeComments?}): Promise<CommentThread[]>
fwlite.getCommentThread(threadId): Promise<CommentThread | null>
fwlite.getUserComments(threadId): Promise<Comment[]>
fwlite.getUnreadComments({threadId?}): Promise<Comment[]>          // omit threadId for all unread across the project
fwlite.getUnreadCommentsForSubject({subjectType, subjectId}): Promise<Comment[]>
fwlite.countUnreadComments({threadId?}): Promise<number>
// subjectType: 'Entry' | 'Sense' | 'ExampleSentence'. A thread groups comments about one subject.
// CommentThread: {id, subjectType, subjectId, status: 'Open'|'Closed', authorName?, createdAt, updatedAt, comments?}
// Comment: {id, commentThreadId, text, authorName?, createdAt, updatedAt}
// Read/unread state is per-device (local), not shared across the team.
\`\`\`

Not every host supports comments (check \`fwlite.capabilities.comments\`; calls reject with \`'not-supported'\` where missing). If your plugin is useless without them, declare \`<meta name="fwlite-plugin-requires" content="comments">\` so the app can warn the user up front.

### Activity & history (read-only)

\`\`\`ts
fwlite.getActivity({skip?, take?, authorFilterKeys?, changeTypeKeys?, sort?}): Promise<Activity[]>  // project-wide change feed
fwlite.getEntityHistory(entityId): Promise<HistoryItem[]>          // one entry's timeline
fwlite.getChangeContext({commitId, changeIndex}): Promise<ChangeContext>
fwlite.getObjectAtCommit({commitId, entityId}): Promise<object>    // entity state at a point in time
fwlite.listActivityAuthors(): Promise<{authorId?, authorName?, commitCount}[]>
fwlite.listActivityChangeTypes(): Promise<{key, label, commitCount}[]>
// Activity: {commitId, timestamp, changeName, metadata: {authorName?, authorId?}, changes: ActivityChange[]}
// ActivityChange: {entity: {entityId, index, change: {$type, ...payload}}, info: {entry?: {id, headword?, homographNumber}, sense?: {label?, number?}, objectName?}}
// ChangeContext: {previousSnapshot?, snapshot?, currentSnapshot?}  // the entity before the change, right after it, and now
\`\`\`

Not every host supports history (check \`fwlite.capabilities.history\`; calls reject with \`'not-supported'\` where missing). If your plugin is useless without it, declare \`<meta name="fwlite-plugin-requires" content="history">\` so the app can warn the user up front.

There is no built-in "reviewed" flag on changes. If you're building a review tool, track review state yourself in \`fwlite.storage\` keyed by \`commitId\` — the app doesn't persist it for you (this is fine for a single reviewer on one device).

${writingSection}### Utilities

\`\`\`ts
fwlite.openEntry(entryId, options?): Promise<void>  // see "Opening entries" below; default opens a read-only dialog
fwlite.notify(message): Promise<void>          // shows a toast in the app
fwlite.storage.get(key): Promise<any>          // per-plugin persistent storage (JSON values, ~256KB total)
fwlite.storage.set(key, value): Promise<void>
fwlite.storage.remove(key): Promise<void>
fwlite.headword(entry): string                 // the entry's headword the way the app shows it — prefer this (see below)
fwlite.asText(richStringOrString): string      // flattens rich text ({spans:[{text}]}) to plain text
fwlite.firstValue(multiString, ['seh','en']): string  // first non-empty value, preferring given writing systems
\`\`\`

### Opening entries

\`\`\`ts
fwlite.openEntry(entryId, {mode})  // mode: 'view' (default) | 'edit' | 'window' | 'navigate'
\`\`\`

- \`'view'\` — opens the entry in a **read-only dialog** over your plugin. Your plugin stays running underneath, so no state is lost. This is the default: seeing an entry shouldn't risk changing it (the dialog has an "Edit" button if the user does want to change it).
- \`'edit'\` — same dialog, opened ready to edit.
- \`'window'\` — opens the entry in a separate window. Not available on every platform (e.g. Android); where unsupported the app falls back to \`'view'\`. Check \`fwlite.capabilities.openEntryModes.includes('window')\` if you want to hide the option.
- \`'navigate'\` — leaves your plugin and goes to the entry in the app. **This unmounts your plugin and loses its state** — only use it to hand the user off for good.

Prefer \`'view'\`/\`'edit'\` in a running game or tool so the player keeps their place.

Open entries through this helper (copy it verbatim) so a failure is never silent:

\`\`\`js
function openEntry(id, mode) {
  return fwlite.openEntry(id, {mode: mode || 'view'}).catch(function () {
    fwlite.notify('Couldn’t open that entry. It may have been deleted.');
  });
}
\`\`\`

Make the way in look the same everywhere: where the headword is shown in a list or card, make it the link (\`<button class="link">headword</button>\` from the skeleton). Otherwise add a trailing \`<button class="btn ghost" aria-label="Open <headword>">Open</button>\`. Label it "Open", not "Open entry", "Open in dictionary" or "Open ↗".

### Launch context

By default a plugin is launched on its own from the plugins list. If your plugin is meant to act on a
**single entry**, declare it so the app offers it in an entry's context menu:

\`\`\`html
<meta name="fwlite-plugin-contexts" content="entry">
\`\`\`

Only declare \`entry\` if your plugin genuinely does something with one entry — otherwise leave it out so
you don't clutter every entry's menu. When the user launches your plugin from an entry, \`fwlite.context.entryId\`
is set to that entry's id — start by loading it with \`fwlite.getEntry(fwlite.context.entryId)\`. Otherwise
\`context\` is \`{}\` (no \`entryId\`), so treat the entry-focused flow as optional and fall back to a normal view.

### Data model

\`\`\`ts
type MultiString = {[writingSystemId: string]: string};           // e.g. {en: 'dog', fr: 'chien'}
type RichMultiString = {[writingSystemId: string]: RichString};   // rich text; flatten with fwlite.asText
type RichString = {spans: {text: string, ws: string}[]};

type Entry = {
  id: string,
  headword: string,              // computed, read-only: how the app displays this entry (see below). Use fwlite.headword(entry).
  lexemeForm: MultiString,       // the word as first entered (vernacular)
  citationForm: MultiString,     // dictionary form; overrides lexemeForm for display when present
  morphType: string,             // 'Root' | 'Stem' | 'Prefix' | 'Suffix' | 'Enclitic' | 'Phrase' | … (affixes and clitics aren't standalone words)
  note: RichMultiString,
  senses: Sense[],
};
type Sense = {
  id: string,
  gloss: MultiString,            // short meaning (analysis language)
  definition: RichMultiString,   // longer meaning
  partOfSpeech?: {id: string, name: MultiString},
  semanticDomains: {id: string, name: MultiString, code: string}[],
  exampleSentences: {id: string, sentence: RichMultiString, translations: {id: string, text: RichMultiString}[]}[],
  pictures: {id: string, mediaUri: string, caption: RichMultiString}[],  // load image bytes with fwlite.getMedia(picture.mediaUri)
};
\`\`\`

Errors reject with an \`Error\` that has a \`code\`: \`unknown-method\`, \`invalid-args\`, \`permission-denied\`, \`not-supported\`, \`conflict\`, \`storage-full\`, \`preview\` (a write while the plugin is being previewed: nothing was saved), or \`internal\`.

## Writing systems & headwords

A word can be written in several **writing systems** (\`wsId\`s). They come in kinds:
- The **default** (first) vernacular writing system is the primary orthography — what you normally show.
- **Audio** writing systems (\`isAudio: true\`) store audio-file references, **not text**. Never render their values as text (doing so prints a file id, not a word) — skip them.
- Other variants (IPA/phonetic like \`seh-fonipa\`, dialects, etc.) are real text but are *alternates*, not the main form. Don't use them as a fallback for the headword.

The **headword** is how the app names an entry: the citation form if set, otherwise the lexeme form decorated with the word's morph-type affix markers (e.g. an affix shows as \`-s\` or \`un-\`). Getting this right by hand is fiddly, so **every entry you receive already has a computed \`entry.headword\`** — use \`fwlite.headword(entry)\` (or read \`entry.headword\`) instead of piecing together \`citationForm\`/\`lexemeForm\` yourself. It's read-only; you don't send it back when writing.

${projectSection}

${culturalSection}## Design guidance

${responsiveGuidance}
- **Theme & palette**: drive every color through the CSS custom properties in the skeleton (\`--bg\`, \`--surface\`, \`--surface-alt\`, \`--border\`, \`--text\`, \`--text-muted\`, \`--accent\`, \`--accent-soft\`, \`--accent-fg\` (text on \`--accent-fill\`, the background for filled buttons and selected chips), \`--good\`, \`--warn\`, \`--bad\` (each with a \`-soft\` background variant), \`--radius\`, \`--font\`, \`--vern-font\`). Keep the skeleton's values: they match FW Lite's own look (its blue accent, neutral greys, 10px corners), so the plugin feels like part of the app. Dark values live under \`html[data-theme="dark"]\`; set \`data-theme\` from \`fwlite.theme\` after ready, falling back to \`prefers-color-scheme\`. Never hard-code raw colors on elements.
- **Fonts**: use the system font stack (\`--font\`). Show vernacular text with \`font-family: var(--vern-font)\`, and set \`--vern-font\` with the \`setVernFont(ws)\` helper below for the vernacular writing system being shown.
- **Layout**: fill the frame rather than leaving wide empty margins: lists and dashboards up to ~1100px wide (\`.wrap\`), wide tables and grids with no width cap (\`.wrap.full\`); one-card-at-a-time flows ~640px wide and full height, with the main action buttons at the bottom on phones; games and visualizations full-window. Touch targets at least 44px tall.
- **Buttons**: use the skeleton's \`.btn\` (\`.primary\` for the main action, \`.ghost\` for quiet ones). For an icon-only button use \`<button class="btn ghost icon" aria-label="Close">\` around a 24×24 stroke SVG, e.g. \`<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M18 6 6 18M6 6l12 12"/></svg>\` (Lucide-style paths); \`.btn.icon\` sizes it (40px square, 44px on touch screens) and styles the strokes. Every icon-only button needs an \`aria-label\`. Don't use Unicode glyphs (✕ ‹ › ▶ ⋯) as icons: they render at different sizes and heights in different fonts.
- **Controls**: use the skeleton's classes so every plugin looks the same. Put each select or input in \`<div class="field"><label for="ws">Writing system</label><select id="ws"></select></div>\`, and a row of them in \`<div class="toolbar">\` (it wraps on phones). A checkbox or radio goes in \`<label class="check"><input type="checkbox"> Include examples</label>\`. Progress is \`<div class="meter" role="progressbar" aria-label="Recorded" aria-valuenow="40"><span style="width:40%"></span></div>\` (\`.meter.good\` for green); keep \`aria-valuenow\` in step with the width. To switch between views, use \`<div class="seg" role="group" aria-label="View">\` with \`<button aria-pressed="true">\` buttons, not \`role="tab"\` (tabs need arrow-key handling). Wrap keyboard-shortcut hints in \`.kbd-hint\` (hidden on touch screens) and screen-reader-only text in \`.sr-only\`.
- Always render **loading**, **empty** and **error** states for async data, in the skeleton's \`.center-state\`: a \`.title\` line, then one line saying what to do. Word them one way:
  - Nothing there yet: title "No <things> yet.", then "<what to do>, then reload." (\`No recordings yet.\` / \`Record some in FW Lite, then reload.\`). If the plugin itself can fix it, offer a \`.btn\` instead.
  - A search or filter matches nothing: title "No <things> match “<query>”." plus a "Clear search" / "Clear filters" \`.btn\` when there is one to clear.
  - An icon is optional: \`<svg class="icon" viewBox="0 0 24 24" aria-hidden="true">\` with the same stroke paths as icon buttons, first inside the \`.center-state\`. No emoji.
- **Long lists**: render a page at a time and end with \`<div class="more"><button class="btn">\` labelled by \`moreLabel\` below.
- **Numbers**: format every count users see with \`toLocaleString()\` ("1,380", not "1380"), including in labels like "Whole dictionary (1,380)".

Copy these helpers verbatim when you need them:

\`\`\`js
function $(id) { return document.getElementById(id); }
function el(tag, cls, text) { var n = document.createElement(tag); if (cls) n.className = cls; if (text != null) n.textContent = text; return n; }
function plural(n, one, many) { return n.toLocaleString() + ' ' + (n === 1 ? one : many); }
function moreLabel(left, step) { return 'Show ' + Math.min(left, step).toLocaleString() + ' more (' + left.toLocaleString() + ' left)'; }
// "Name", plus " (wsId)" only where two writing systems share a name. Filter out isAudio ones first when the select is for text.
function fillWsSelect(select, list, chosenId) {
  var seen = {};
  list.forEach(function (w) { var n = w.name || w.wsId; seen[n] = (seen[n] || 0) + 1; });
  select.replaceChildren();
  list.forEach(function (w) {
    var n = w.name || w.wsId;
    select.add(new Option(seen[n] > 1 ? n + ' (' + w.wsId + ')' : n, w.wsId));
  });
  if (chosenId) select.value = chosenId;
}
function setVernFont(ws) {
  document.documentElement.style.setProperty('--vern-font', ws && ws.font ? '"' + ws.font.replace(/"/g, '') + '", var(--font)' : 'var(--font)');
}
\`\`\`
- Escape dictionary data before inserting it into the DOM (\`textContent\`, not \`innerHTML\`) — it can contain any characters.
- **Games and drills** should skip affixes and clitics (\`entry.morphType\` such as \`Prefix\`/\`Suffix\`, or a headword starting or ending with \`-\`/\`=\`) and glosses that are grammatical tags (e.g. \`PST\`, \`3SG.SBJ\`), so players see real words.
- Users of this plugin are dictionary editors, not developers — keep the UI friendly and obvious.

## Capabilities & limits inside the sandbox

- **Available offline**: Canvas 2D, WebGL, Web Audio, and WebAssembly all work — no network needed. Use them freely for games and visualizations.
- **No external resources**: everything must be inline (see Hard requirements). Embed any binary art/audio as \`data:\` URIs, or generate it procedurally at runtime.
- **CSS variables don't reach WebGL/Canvas.** If you drive a renderer, read the resolved colors with \`getComputedStyle(document.documentElement).getPropertyValue('--accent')\` (etc.) and pass them in; re-read them when \`fwlite.theme\` changes.
- **No random-sampling query**: to pick random entries, load the set once (\`getEntries({limit: ...})\`) and sample in memory — there are only ~${entryCount} entries.

## Skeleton

\`\`\`html
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<!-- Declare only what you use: permissions ("edit" to write, "internet" for network),
     contexts ("entry" for the entry menu), requires ("comments"/"history" if essential). -->
${skeletonPermissionsMeta}<title>My plugin</title>
<style>
  :root { color-scheme: light; --bg: #fafafa; --surface: #fff; --surface-alt: #f4f4f5; --border: #e4e4e7; --text: #09090b; --text-muted: #71717a;
    --accent: #005de1; --accent-soft: #e8f0fd; --accent-fg: #fff; --accent-fill: #005de1; --good: #15803d; --good-soft: #e7f6ec; --warn: #b45309; --warn-soft: #fdf3e2;
    --bad: #dc2626; --bad-soft: #fdecec; --shadow: 0 1px 2px rgba(9, 9, 11, 0.06), 0 1px 3px rgba(9, 9, 11, 0.06); --radius: 10px; --font: system-ui, -apple-system, "Segoe UI", Roboto, "Noto Sans", sans-serif; --vern-font: var(--font); }
  html[data-theme="dark"] { color-scheme: dark; --bg: #09090b; --surface: #18181b; --surface-alt: #27272a; --border: #2e2e33; --text: #fafafa; --text-muted: #a1a1aa;
    --accent: #3b82f6; --accent-soft: #172a4d; --accent-fg: #eff6ff; --accent-fill: #2563eb; --good: #4ade80; --good-soft: #13301f; --warn: #fbbf24; --warn-soft: #3a2a0c; --bad: #f87171; --bad-soft: #3d1717; --shadow: 0 1px 2px rgba(0, 0, 0, 0.4); }
  * { box-sizing: border-box; }
  [hidden] { display: none !important; }
  body { margin: 0; min-height: 100dvh; background: var(--bg); color: var(--text); font: 15px/1.45 var(--font); }
  .wrap { max-width: 1100px; margin: 0 auto; padding: 20px 24px; }
  .wrap.full { max-width: none; }
  @media (max-width: 600px) { .wrap { padding: 12px; } }
  .btn { display: inline-flex; align-items: center; justify-content: center; gap: 6px; min-height: 44px; padding: 0 16px; border-radius: var(--radius);
    border: 1px solid var(--border); background: var(--surface); color: var(--text); font: inherit; font-weight: 600; cursor: pointer; }
  .btn:hover { background: var(--surface-alt); }
  .btn.primary { background: var(--accent-fill); border-color: var(--accent-fill); color: var(--accent-fg); }
  .btn.ghost { background: transparent; border-color: transparent; }
  .btn.ghost:hover { background: var(--surface-alt); }
  .btn.icon { width: 40px; height: 40px; min-height: 40px; padding: 0; flex: none; }
  .btn.icon svg { width: 20px; height: 20px; fill: none; stroke: currentColor; stroke-width: 2; stroke-linecap: round; stroke-linejoin: round; }
  @media (pointer: coarse) { .btn.icon { width: 44px; height: 44px; } }
  .link { background: none; border: 0; padding: 0; font: inherit; font-weight: 600; color: var(--accent); cursor: pointer; text-align: start; }
  .link:hover { text-decoration: underline; }
  input, select, textarea { font: inherit; color: var(--text); background: var(--surface); border: 1px solid var(--border); border-radius: var(--radius); padding: 8px 12px; max-width: 100%; }
  input:not([type="checkbox"]):not([type="radio"]):not([type="range"]), select { min-height: 44px; }
  .field { display: flex; flex-direction: column; gap: 6px; min-width: 0; }
  .field > label, .field-label { font-size: 0.8rem; font-weight: 600; color: var(--text-muted); }
  .field select, .field input:not([type="checkbox"]):not([type="radio"]) { width: 100%; }
  .toolbar { display: flex; flex-wrap: wrap; gap: 12px; align-items: flex-end; margin-bottom: 12px; }
  .toolbar .field { flex: 1 1 140px; }
  input[type="checkbox"], input[type="radio"] { width: 18px; height: 18px; margin: 0; accent-color: var(--accent); flex: none; }
  .check { display: flex; align-items: center; gap: 8px; min-height: 44px; cursor: pointer; }
  .meter { height: 8px; border-radius: 999px; background: var(--surface-alt); overflow: hidden; }
  .meter > span { display: block; width: 0; height: 100%; border-radius: inherit; background: var(--accent); transition: width 0.3s; }
  .meter.good > span { background: var(--good); }
  .seg { display: flex; gap: 4px; padding: 4px; border-radius: var(--radius); background: var(--surface-alt); }
  .seg button { flex: 1; min-width: 0; min-height: 40px; padding: 0 12px; border: 0; border-radius: calc(var(--radius) - 3px);
    background: transparent; color: var(--text-muted); font: inherit; font-weight: 600; cursor: pointer; }
  .seg button[aria-pressed="true"] { background: var(--surface); color: var(--text); box-shadow: var(--shadow); }
  @media (pointer: coarse) { .seg button { min-height: 44px; } }
  .kbd-hint { font-size: 0.8rem; color: var(--text-muted); }
  @media (hover: none) { .kbd-hint { display: none; } }
  .sr-only { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; border: 0; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
  .center-state { text-align: center; padding: 56px 16px; color: var(--text-muted); }
  .center-state > .icon { display: block; width: 40px; height: 40px; margin: 0 auto 12px; fill: none; stroke: currentColor; stroke-width: 1.5; stroke-linecap: round; stroke-linejoin: round; }
  .center-state .title { font-size: 1.05rem; font-weight: 600; color: var(--text); margin-bottom: 4px; }
  .center-state .btn { margin-top: 16px; }
  .more { display: flex; justify-content: center; margin-top: 12px; }
  /* your styles — always reference the variables above */
</style>
</head>
<body>
<div class="wrap">
  <h1>My plugin</h1>
  <div id="loading" class="center-state">Loading…</div>
  <div id="error" role="alert" hidden></div>
  <div id="empty" class="center-state" hidden><div class="title">No entries yet.</div><div>Add some in FW Lite, then reload.</div></div>
  <main id="app" hidden></main>
</div>
<script>
fwlite.ready.then(async () => {
  const dark = matchMedia('(prefers-color-scheme: dark)').matches;
  document.documentElement.dataset.theme = fwlite.theme || (dark ? 'dark' : 'light');
  try {
    const entries = await fwlite.getEntries({limit: 500});
    document.getElementById('loading').hidden = true;
    if (!entries.length) { document.getElementById('empty').hidden = false; return; }
    // build your UI in #app…
    document.getElementById('app').hidden = false;
  } catch (err) {
    document.getElementById('loading').hidden = true;
    const box = document.getElementById('error');
    box.textContent = 'Something went wrong: ' + err.message;
    box.hidden = false;
  }
});
</script>
</body>
</html>
\`\`\`
`;
}
