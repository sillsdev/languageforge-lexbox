import {ActivitySort, type IEntry, type IMiniLcmJsInvokable, type IPartOfSpeech, type IWritingSystem, MorphTypeKind, SortField, SubjectType} from '$lib/dotnet-types';
import type {IQueryOptions} from '$lib/dotnet-types';
import type {IUploadFileResponse} from '$lib/dotnet-types/generated-types/MiniLcm/Media/IUploadFileResponse';
import {UploadFileResult} from '$lib/dotnet-types/generated-types/MiniLcm/Media/UploadFileResult';
import type {IHistoryServiceJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IHistoryServiceJsInvokable';
import {
  KNOWN_OPEN_ENTRY_MODES,
  type HostCapabilities,
  type OpenEntryMode,
  type PendingCapture,
  PluginApiException,
  type PluginEntryFilter,
  type PluginEntryQuery,
  type PluginHostFeature,
  type PluginPermission,
  type PluginWriteMode,
  type PluginWriteOperation,
  type RecordingStopReason,
} from './plugin-api-types';
import type {PluginStorage} from './plugin-local-data';
import {gt} from 'svelte-i18n-lingui';

export interface PluginHostCallbacks {
  /**
   * Shows the write to the user; resolves true only if they approve it. In preview mode the
   * result is ignored: the write is shown, then rejected with code `preview`.
   */
  confirmWrite(operation: PluginWriteOperation): Promise<boolean>;
  openEntry(entryId: string, mode: OpenEntryMode): void;
  notify(message: string): void;
  /** Opens the app's audio dialog; resolves to what the user recorded or picked, or null if they close it. */
  recordAudio(label: string | undefined): Promise<File | null>;
  /** Opens the app's picture dialog; resolves to the chosen or photographed picture, or null if they close it. */
  capturePhoto(label: string | undefined): Promise<File | null>;
  /** Starts the app's recorder and its recording badge; rejects if the microphone can't be opened. */
  startRecording(maxSeconds: number): Promise<void>;
  stopRecording(): Promise<File>;
  discardRecording(): void;
  /** The app ended a recording the plugin started; it collects the result with `stopRecording`. */
  recordingStopped(reason: RecordingStopReason): void;
}

/** Entries handed to plugins carry a computed, read-only `headword` for convenience. */
export type PluginEntry = IEntry & {headword: string};

type MorphTokens = Partial<Record<MorphTypeKind, {prefix?: string; postfix?: string}>>;

const DEFAULT_ENTRY_LIMIT = 100;
const MAX_ENTRY_LIMIT = 1000;
/**
 * Backstop against pathological summaries, NOT a display budget: the confirm dialog scrolls, and
 * silently truncating a write summary would let junk lines push real changes out of sight.
 */
const MAX_SUMMARY_LINES = 1000;
const MAX_BATCH_OPERATIONS = 200;
const DEFAULT_ACTIVITY_TAKE = 50;
const MAX_ACTIVITY_TAKE = 500;
const MAX_RECORDING_SECONDS = 60;
const MAX_CAPTURE_LABEL_LENGTH = 200;
/** Can't be mistaken for a real media reference, so a write can't point at a file that was never saved. */
const PENDING_CAPTURE_PREFIX = 'pending-capture:';

type CaptureKind = 'audio' | 'picture';

interface PendingCaptureEntry {
  kind: CaptureKind;
  /** Dropped once the upload succeeds. */
  file?: File;
  upload?: Promise<string>;
  mediaUri?: string;
}

interface RecordingSession {
  started: Promise<void>;
  timer?: ReturnType<typeof setTimeout>;
  result?: Promise<PendingCapture>;
  /** Settles once the app has been told to stop, so the next take can't start before it. */
  released?: Promise<void>;
  /** A stopRecording call will hand the result to the plugin. */
  collected?: boolean;
}

/**
 * The complete plugin-facing API, v1. One method here = one method plugins can call (the SDK's
 * `window.fwlite` surface, minus its pure-JS utilities). {@link PluginApiAdapter} implements it;
 * {@link argDecoders} validates the untyped postMessage args for it. Adding a method means adding
 * it in all three places — the compiler enforces that — plus plugin-sdk.js and plugin-prompt.ts.
 */
export interface PluginApiMethods {
  getWritingSystems(): Promise<unknown>;
  getEntries(query: PluginEntryQuery): Promise<PluginEntry[]>;
  countEntries(query: PluginEntryQuery): Promise<number>;
  getEntry(id: string): Promise<PluginEntry | null>;
  getPartsOfSpeech(): Promise<unknown>;
  getSemanticDomains(): Promise<unknown>;
  getMedia(mediaUri: string): Promise<{data: ArrayBuffer; fileName?: string; mimeType?: string} | null>;
  createEntry(entry: unknown): Promise<PluginEntry>;
  updateEntry(before: unknown, after: unknown): Promise<PluginEntry>;
  applyChanges(operations: unknown): Promise<PluginEntry[]>;
  openEntry(id: string, mode: OpenEntryMode): Promise<void>;
  notify(message: string): Promise<void>;
  // Capture (held as pending until an approved write references it)
  recordAudio(label: string | undefined): Promise<PendingCapture | null>;
  capturePhoto(label: string | undefined): Promise<PendingCapture | null>;
  startRecording(maxSeconds: number): Promise<void>;
  stopRecording(): Promise<PendingCapture>;
  // Comments (read-only; requires the `comments` host feature)
  getCommentThreads(options: unknown): Promise<unknown>;
  getCommentThread(threadId: string): Promise<unknown>;
  getUserComments(threadId: string): Promise<unknown>;
  getUnreadComments(threadId: string | undefined): Promise<unknown>;
  getUnreadCommentsForSubject(options: unknown): Promise<unknown>;
  countUnreadComments(threadId: string | undefined): Promise<unknown>;
  // Activity / history (read-only; requires the `history` host feature)
  getActivity(query: unknown): Promise<unknown>;
  getEntityHistory(entityId: string): Promise<unknown>;
  getChangeContext(options: unknown): Promise<unknown>;
  getObjectAtCommit(options: unknown): Promise<unknown>;
  listActivityAuthors(): Promise<unknown>;
  listActivityChangeTypes(): Promise<unknown>;
  // Per-plugin persistent storage
  storageGet(key: string): Promise<unknown>;
  storageSet(key: string, value: unknown): Promise<void>;
  storageRemove(key: string): Promise<void>;
}

type ArgDecoders = {
  [K in keyof PluginApiMethods]: (args: unknown[]) => Parameters<PluginApiMethods[K]>;
};

/**
 * Turns the untrusted `unknown[]` coming over postMessage into each method's typed arguments,
 * throwing `invalid-args` on anything malformed. The mapped type makes this table provably
 * complete: a method added to {@link PluginApiMethods} without a decoder fails to compile.
 */
const argDecoders: ArgDecoders = {
  getWritingSystems: () => [],
  getEntries: ([query]) => [asQuery(query)],
  countEntries: ([query]) => [asQuery(query)],
  getEntry: ([id]) => [asId(id)],
  getPartsOfSpeech: () => [],
  getSemanticDomains: () => [],
  getMedia: ([uri]) => [asNonEmptyString(uri, 'mediaUri')],
  createEntry: ([entry]) => [entry],
  updateEntry: ([before, after]) => [before, after],
  applyChanges: ([operations]) => [operations],
  openEntry: ([id, options]) => [asId(id), asOpenEntryMode(options)],
  notify: ([message]) => [asNonEmptyString(message, 'message')],
  recordAudio: ([options]) => [asCaptureLabel(options)],
  capturePhoto: ([options]) => [asCaptureLabel(options)],
  startRecording: ([options]) => [asMaxSeconds(options)],
  stopRecording: () => [],
  getCommentThreads: ([options]) => [options],
  getCommentThread: ([id]) => [asId(id)],
  getUserComments: ([id]) => [asId(id)],
  getUnreadComments: ([options]) => [asOptionalId(readField(options, 'threadId'))],
  getUnreadCommentsForSubject: ([options]) => [options],
  countUnreadComments: ([options]) => [asOptionalId(readField(options, 'threadId'))],
  getActivity: ([query]) => [query],
  getEntityHistory: ([id]) => [asId(id)],
  getChangeContext: ([options]) => [options],
  getObjectAtCommit: ([options]) => [options],
  listActivityAuthors: () => [],
  listActivityChangeTypes: () => [],
  storageGet: ([key]) => [asNonEmptyString(key, 'key')],
  storageSet: ([key, value]) => [asNonEmptyString(key, 'key'), value],
  storageRemove: ([key]) => [asNonEmptyString(key, 'key')],
};

function isPluginApiMethod(method: string): method is keyof PluginApiMethods {
  return Object.hasOwn(argDecoders, method);
}

export interface PluginApiConfig {
  /** Permissions the running plugin declared (parsed from its actual HTML). */
  permissions: PluginPermission[];
  /** Optional features this host/project supports. */
  capabilities: Pick<HostCapabilities, 'comments' | 'history' | 'microphone'>;
  /** Defaults to `live`. See {@link PluginWriteMode}. */
  writeMode?: PluginWriteMode;
}

/**
 * Implements the plugin-facing API (v1) as a thin, deliberately small adapter over the MiniLcm
 * API. Every plugin request is dispatched through {@link handle}. Writes never reach MiniLcm
 * without user approval, and only for plugins that declared the `edit` permission.
 */
export class PluginApiAdapter implements PluginApiMethods {
  constructor(
    private api: IMiniLcmJsInvokable,
    private storage: PluginStorage,
    private config: PluginApiConfig,
    private callbacks: PluginHostCallbacks,
    private historyService?: IHistoryServiceJsInvokable,
  ) {}

  /** Captures by id, dropped with the plugin view. Saved only by an approved write that references them. */
  #captures = new Map<string, PendingCaptureEntry>();
  #recording?: RecordingSession;
  #captureDialogOpen = false;
  #disposed = false;

  /** Loaded once per plugin session; writing systems and morph tokens don't change mid-run. */
  #headwordDeps?: Promise<{vernacular: IWritingSystem[]; morphTokens: MorphTokens}>;

  handle(method: string, args: unknown[]): Promise<unknown> {
    if (!isPluginApiMethod(method)) {
      throw new PluginApiException('unknown-method', `Unknown plugin API method: ${method}`);
    }
    const decodedArgs = argDecoders[method](args);
    return (this[method] as (...decoded: unknown[]) => Promise<unknown>)(...decodedArgs);
  }

  getWritingSystems(): Promise<unknown> {
    return this.api.getWritingSystems();
  }

  async getEntries(query: PluginEntryQuery): Promise<PluginEntry[]> {
    const options = toQueryOptions(query);
    const entries = query.search
      ? await this.api.searchEntries(query.search, options)
      : await this.api.getEntries(options);
    return await this.withHeadwords(entries);
  }

  async countEntries(query: PluginEntryQuery): Promise<number> {
    return await this.api.countEntries(query.search || undefined, {filter: toGridifyFilter(query.filter)});
  }

  async getEntry(id: string): Promise<PluginEntry | null> {
    const entry = await this.api.getEntry(id);
    if (!entry) return null;
    return (await this.withHeadwords([entry]))[0];
  }

  getPartsOfSpeech(): Promise<unknown> {
    return this.api.getPartsOfSpeech();
  }

  getSemanticDomains(): Promise<unknown> {
    return this.api.getSemanticDomains();
  }

  /**
   * Fetches the bytes for a media reference (an audio writing-system value, or a picture's
   * mediaUri). The app downloads the file automatically if needed; returns null when it can't be
   * had (offline, or not found), so plugins can degrade instead of crashing.
   */
  async getMedia(mediaUri: string): Promise<{data: ArrayBuffer; fileName?: string; mimeType?: string} | null> {
    if (mediaUri.startsWith(PENDING_CAPTURE_PREFIX)) {
      const {file, mediaUri: saved} = this.#pendingCapture(mediaUri);
      if (file) return {data: await file.arrayBuffer(), fileName: file.name, mimeType: file.type || undefined};
      mediaUri = saved!;
    }
    const file = await this.api.getFileStream(mediaUri, true);
    if (!file.stream) return null;
    const data = await file.stream.arrayBuffer();
    return {data, fileName: file.fileName, mimeType: guessMimeType(file.fileName)};
  }

  /**
   * Not in {@link PluginApiMethods}: storing a file has no approval step of its own. Captures reach
   * it only through an approved write that references them.
   */
  async saveFile(data: unknown, metadata: unknown): Promise<IUploadFileResponse> {
    this.#requireEditPermission();
    if (!(data instanceof ArrayBuffer) && !(data instanceof Uint8Array) && !(data instanceof Blob)) {
      throw new PluginApiException('invalid-args', 'saveFile requires the file bytes as an ArrayBuffer, Uint8Array, or Blob');
    }
    if (typeof metadata !== 'object' || metadata === null) {
      throw new PluginApiException('invalid-args', 'saveFile requires metadata {filename, mimeType}');
    }
    const filename = asNonEmptyString((metadata as {filename?: unknown}).filename, 'filename');
    const mimeType = asNonEmptyString((metadata as {mimeType?: unknown}).mimeType, 'mimeType');
    // A stored file is real data with nothing to show first, so a preview can't fake it.
    if (this.#isPreview) throw new PluginApiException('preview', 'Files are not saved while previewing a plugin');
    return await this.api.saveFile(data, {filename, mimeType, extraFields: {}});
  }

  async createEntry(input: unknown): Promise<PluginEntry> {
    this.#requireEditPermission();
    const prepared = await this.prepareCreate(input);
    await this.#confirm(prepared.operation, 'The user declined this change');
    return prepared.apply(await this.#saveCaptures(prepared.captures));
  }

  async updateEntry(beforeInput: unknown, afterInput: unknown): Promise<PluginEntry> {
    this.#requireEditPermission();
    const prepared = await this.prepareUpdate(beforeInput, afterInput);
    if (!prepared) return (await this.withHeadwords([stripHeadword(afterInput as IEntry)]))[0]; // nothing changed
    await this.#confirm(prepared.operation, 'The user declined this change');
    return prepared.apply(await this.#saveCaptures(prepared.captures));
  }

  /** Applies several creates/updates behind a SINGLE approval dialog, then runs them in order. */
  async applyChanges(input: unknown): Promise<PluginEntry[]> {
    this.#requireEditPermission();
    if (!Array.isArray(input)) throw new PluginApiException('invalid-args', 'applyChanges requires an array of operations');
    if (input.length > MAX_BATCH_OPERATIONS) {
      throw new PluginApiException('invalid-args', `Too many operations in one batch (max ${MAX_BATCH_OPERATIONS})`);
    }
    // Prepare (validate + summarize) everything up front so a bad op fails before anything is applied.
    const prepared: PreparedWrite[] = [];
    const posNames = this.partOfSpeechLookup();
    for (const op of input) {
      const p = await this.prepareOperation(op, posNames);
      if (p) prepared.push(p);
    }
    if (prepared.length === 0) return [];
    const {vernacular, morphTokens} = await this.headwordDeps();
    await this.#confirm({
      kind: 'batch',
      count: prepared.length,
      summary: buildBatchSummary(prepared.map(p => ({
        operation: p.operation,
        headword: computeHeadword(p.identifiedBy, vernacular, morphTokens),
      }))),
    }, 'The user declined these changes');
    // Every upload happens before the first write, so a failed upload leaves the entries untouched.
    const saved = await this.#saveCaptures(prepared.flatMap(p => p.captures));
    const results: PluginEntry[] = [];
    for (const p of prepared) results.push(await p.apply(saved));
    return results;
  }

  openEntry(id: string, mode: OpenEntryMode): Promise<void> {
    this.callbacks.openEntry(id, mode);
    return Promise.resolve();
  }

  notify(message: string): Promise<void> {
    this.callbacks.notify(message);
    return Promise.resolve();
  }

  async recordAudio(label: string | undefined): Promise<PendingCapture | null> {
    const file = await this.#captureInDialog(() => this.callbacks.recordAudio(label));
    return file ? this.#addPendingCapture(file, 'audio') : null;
  }

  async capturePhoto(label: string | undefined): Promise<PendingCapture | null> {
    const file = await this.#captureInDialog(() => this.callbacks.capturePhoto(label));
    return file ? this.#addPendingCapture(file, 'picture') : null;
  }

  async startRecording(maxSeconds: number): Promise<void> {
    if (!this.config.permissions.includes('microphone')) {
      throw new PluginApiException('permission-denied',
        'This plugin has not declared the "microphone" permission, so it cannot record on its own. ' +
        'Declare <meta name="fwlite-plugin-permissions" content="microphone">, or use recordAudio().');
    }
    if (!this.config.capabilities.microphone) throw new PluginApiException('not-supported', 'Recording is not available on this device');
    if ((this.#recording && !this.#recording.result) || this.#captureDialogOpen) {
      throw new PluginApiException('invalid-state', 'A recording is already running');
    }
    this.#requireVisible();
    const previous = this.#recording;
    this.#dropUncollectedRecording();
    const session: RecordingSession = {
      started: (previous?.released ?? Promise.resolve()).then(() => {
        if (this.#disposed) throw new PluginApiException('invalid-state', 'The plugin was closed');
        this.#requireVisible();
        return this.callbacks.startRecording(maxSeconds);
      }),
    };
    this.#recording = session;
    try {
      await session.started;
    } catch (error) {
      if (this.#recording === session) this.#recording = undefined;
      throw asMicrophoneError(error);
    }
    if (this.#recording !== session || session.result) return;
    session.timer = setTimeout(() => this.#endRecordingForApp(session, 'limit'), maxSeconds * 1000);
  }

  /** Resolves to the recording, including one the app already ended (see {@link stopActiveRecording}). */
  async stopRecording(): Promise<PendingCapture> {
    const session = this.#recording;
    if (!session) throw new PluginApiException('invalid-state', 'No recording to stop');
    session.collected = true;
    try {
      return await this.#endRecording(session);
    } finally {
      if (this.#recording === session) this.#recording = undefined;
    }
  }

  /** The user pressed Stop on the app's badge, or the view was hidden. */
  stopActiveRecording(reason: Exclude<RecordingStopReason, 'limit'>): void {
    const session = this.#recording;
    if (session && !session.result) this.#endRecordingForApp(session, reason);
  }

  /** The plugin view closed: a running recording and every capture are thrown away unsaved. */
  dispose(): void {
    this.#disposed = true;
    const session = this.#recording;
    this.#recording = undefined;
    if (session && !session.result) {
      clearTimeout(session.timer);
      this.callbacks.discardRecording();
    }
    this.#captures.clear();
  }

  getCommentThreads(input: unknown): Promise<unknown> {
    this.#requireFeature('comments');
    const {subjectType, subjectId} = input as {subjectType?: unknown; subjectId?: unknown};
    const includeComments = (input as {includeComments?: unknown})?.includeComments;
    return this.api.getCommentThreads(asSubjectType(subjectType), asId(subjectId), includeComments === true);
  }

  getCommentThread(threadId: string): Promise<unknown> {
    this.#requireFeature('comments');
    return this.api.getCommentThread(threadId);
  }

  getUserComments(threadId: string): Promise<unknown> {
    this.#requireFeature('comments');
    return this.api.getUserComments(threadId);
  }

  getUnreadComments(threadId: string | undefined): Promise<unknown> {
    this.#requireFeature('comments');
    return this.api.getUnreadComments(threadId);
  }

  getUnreadCommentsForSubject(input: unknown): Promise<unknown> {
    this.#requireFeature('comments');
    const {subjectType, subjectId} = input as {subjectType?: unknown; subjectId?: unknown};
    return this.api.getUnreadCommentsForSubject(asSubjectType(subjectType), asId(subjectId));
  }

  countUnreadComments(threadId: string | undefined): Promise<unknown> {
    this.#requireFeature('comments');
    return this.api.countUnreadComments(threadId);
  }

  getActivity(input: unknown): Promise<unknown> {
    const query = (input ?? {}) as {skip?: unknown; take?: unknown; authorFilterKeys?: unknown; changeTypeKeys?: unknown; sort?: unknown};
    const skip = Math.max(asOptionalNumber(query.skip) ?? 0, 0);
    const take = Math.min(Math.max(asOptionalNumber(query.take) ?? DEFAULT_ACTIVITY_TAKE, 1), MAX_ACTIVITY_TAKE);
    return this.history().projectActivity(skip, take, asOptionalStringArray(query.authorFilterKeys), asOptionalStringArray(query.changeTypeKeys), asActivitySort(query.sort));
  }

  getEntityHistory(entityId: string): Promise<unknown> {
    return this.history().getHistory(entityId);
  }

  getChangeContext(input: unknown): Promise<unknown> {
    const {commitId, changeIndex} = input as {commitId?: unknown; changeIndex?: unknown};
    return this.history().loadChangeContext(asId(commitId), asOptionalNumber(changeIndex) ?? 0);
  }

  getObjectAtCommit(input: unknown): Promise<unknown> {
    const {commitId, entityId} = input as {commitId?: unknown; entityId?: unknown};
    return this.history().getObject(asId(commitId), asId(entityId));
  }

  listActivityAuthors(): Promise<unknown> {
    return this.history().listActivityAuthors();
  }

  listActivityChangeTypes(): Promise<unknown> {
    return this.history().listActivityChangeTypes();
  }

  storageGet(key: string): Promise<unknown> {
    return Promise.resolve(this.storage.get(key));
  }

  storageSet(key: string, value: unknown): Promise<void> {
    this.storage.set(key, value);
    return Promise.resolve();
  }

  storageRemove(key: string): Promise<void> {
    this.storage.remove(key);
    return Promise.resolve();
  }

  async #captureInDialog(open: () => Promise<File | null>): Promise<File | null> {
    if (this.#captureDialogOpen || (this.#recording && !this.#recording.result)) {
      throw new PluginApiException('invalid-state', 'Another capture is already in progress');
    }
    this.#captureDialogOpen = true;
    try {
      return await open();
    } finally {
      this.#captureDialogOpen = false;
    }
  }

  #endRecording(session: RecordingSession, reason?: RecordingStopReason): Promise<PendingCapture> {
    if (session.result) return session.result;
    let release!: () => void;
    session.released = new Promise(resolve => release = resolve);
    session.result = (async () => {
      clearTimeout(session.timer);
      let stopped: Promise<File>;
      try {
        await session.started;
        if (reason) this.callbacks.recordingStopped(reason);
        stopped = this.callbacks.stopRecording();
      } finally {
        release();
      }
      return this.#addPendingCapture(await stopped, 'audio');
    })();
    return session.result;
  }

  /** A failure also reaches the app's error handler unless the plugin is already waiting for it. */
  #endRecordingForApp(session: RecordingSession, reason: RecordingStopReason): void {
    void this.#endRecording(session, reason).catch((error: unknown) => {
      if (!session.collected && !this.#disposed) throw error;
    });
  }

  /** Hiding the view stops a recording (see stopActiveRecording), so a hidden plugin can't start another. */
  #requireVisible(): void {
    if (document.hidden) throw new PluginApiException('invalid-state', 'Recording needs the plugin to be visible');
  }

  #dropUncollectedRecording(): void {
    const session = this.#recording;
    if (!session?.result) return;
    this.#recording = undefined;
    if (!session.collected) session.result.then(capture => this.#captures.delete(capture.id), () => undefined);
  }

  #addPendingCapture(file: File, kind: CaptureKind): PendingCapture {
    if (this.#disposed) throw new PluginApiException('invalid-state', 'The plugin was closed');
    const id = `${PENDING_CAPTURE_PREFIX}${kind}:${crypto.randomUUID()}`;
    this.#captures.set(id, {kind, file});
    return {id, mimeType: file.type, data: file};
  }

  #pendingCapture(id: string): PendingCaptureEntry {
    const capture = this.#captures.get(id);
    if (!capture) {
      throw new PluginApiException('invalid-args',
        `Unknown or expired capture: ${id}. Captures are kept only while the plugin stays open.`);
    }
    return capture;
  }

  /**
   * Every capture id the value refers to; throws on one this plugin view doesn't hold, or one
   * used as the wrong kind: a picture's `mediaUri` takes a picture, anywhere else only audio fits.
   */
  #referencedCaptures(value: unknown): string[] {
    const ids = new Set<string>();
    collectStrings(value, (text, key) => {
      if (!text.startsWith(PENDING_CAPTURE_PREFIX)) return;
      const expected: CaptureKind = key === 'mediaUri' ? 'picture' : 'audio';
      if (this.#pendingCapture(text).kind !== expected) {
        throw new PluginApiException('invalid-args', `${text} is a ${expected === 'audio' ? 'picture' : 'recording'} and can't be used here`);
      }
      ids.add(text);
    });
    return [...ids];
  }

  /** Saves each capture (once, however many writes use it), and returns the media references that replace their ids. */
  async #saveCaptures(ids: string[]): Promise<ReadonlyMap<string, string>> {
    return new Map(await Promise.all([...new Set(ids)].map(async id => [id, await this.#saveCapture(id)] as const)));
  }

  #saveCapture(id: string): Promise<string> {
    const capture = this.#pendingCapture(id);
    if (capture.mediaUri) return Promise.resolve(capture.mediaUri);
    if (!capture.upload) {
      const file = capture.file!;
      const upload = this.saveFile(file, {filename: file.name, mimeType: file.type || 'application/octet-stream'}).then(mediaUriFromUpload);
      capture.upload = upload;
      upload.then(mediaUri => {
        capture.mediaUri = mediaUri;
        capture.file = undefined;
      }, () => {
        capture.upload = undefined;
      });
    }
    return capture.upload;
  }

  get #isPreview(): boolean {
    return this.config.writeMode === 'preview';
  }

  /** The single gate every write passes: shown to the user, then applied only if live and approved. */
  async #confirm(operation: PluginWriteOperation, declinedMessage: string): Promise<void> {
    const approved = await this.callbacks.confirmWrite(operation);
    if (this.#isPreview) throw new PluginApiException('preview', 'Preview only: this change was not saved');
    if (!approved) throw new PluginApiException('permission-denied', declinedMessage);
  }

  #requireEditPermission(): void {
    if (this.config.permissions.includes('edit')) return;
    throw new PluginApiException('permission-denied',
      'This plugin has not declared the "edit" permission, so it cannot change the dictionary. ' +
      'Declare <meta name="fwlite-plugin-permissions" content="edit"> to request write access.');
  }

  #requireFeature(feature: PluginHostFeature): void {
    if (this.config.capabilities[feature]) return;
    throw new PluginApiException('not-supported', `This project does not support ${feature}`);
  }

  /** History lives on a separate service that isn't available for every project type. */
  private history(): IHistoryServiceJsInvokable {
    this.#requireFeature('history');
    if (!this.historyService) {
      throw new PluginApiException('not-supported', 'Activity/history is not available for this project');
    }
    return this.historyService;
  }

  /** Attaches the app's headword (citation form, else morph-decorated lexeme form) to each entry. */
  private async withHeadwords(entries: IEntry[]): Promise<PluginEntry[]> {
    const {vernacular, morphTokens} = await this.headwordDeps();
    return entries.map(entry => ({...entry, headword: computeHeadword(entry, vernacular, morphTokens)}));
  }

  private headwordDeps(): Promise<{vernacular: IWritingSystem[]; morphTokens: MorphTokens}> {
    return this.#headwordDeps ??= Promise.all([this.api.getWritingSystems(), this.api.getMorphTypes()])
      .then(([writingSystems, morphTypes]) => {
        const morphTokens: MorphTokens = {};
        for (const morphType of morphTypes) morphTokens[morphType.kind] = {prefix: morphType.prefix, postfix: morphType.postfix};
        return {vernacular: writingSystems.vernacular, morphTokens};
      });
  }

  /**
   * The project's own part-of-speech names, never the plugin's, fetched at most once per lookup and
   * only when a summary needs them. Names must be unique: a change between two same-named parts of
   * speech would otherwise summarize as no change and be dropped.
   */
  private partOfSpeechLookup(): PartOfSpeechLookup {
    let names: Promise<ReadonlyMap<string, string>> | undefined;
    return async entries => {
      const mentionsPartOfSpeech = entries.some(entry => Array.isArray(entry.senses) &&
        entry.senses.some(sense => sense?.partOfSpeechId || sense?.partOfSpeech));
      if (!mentionsPartOfSpeech) return new Map();
      return names ??= this.api.getPartsOfSpeech().then(uniquePartOfSpeechNames);
    };
  }

  private async prepareOperation(op: unknown, posNames: PartOfSpeechLookup): Promise<PreparedWrite | null> {
    if (typeof op !== 'object' || op === null) throw new PluginApiException('invalid-args', 'Each operation must be an object');
    const type = (op as {type?: unknown}).type;
    if (type === 'createEntry') return await this.prepareCreate((op as {entry?: unknown}).entry, posNames);
    if (type === 'updateEntry') {
      const {before, after} = op as {before?: unknown; after?: unknown};
      return await this.prepareUpdate(before, after, posNames);
    }
    throw new PluginApiException('invalid-args', `Unknown operation type: ${String(type)}`);
  }

  private async prepareCreate(input: unknown, partOfSpeechNames = this.partOfSpeechLookup()): Promise<PreparedWrite> {
    if (typeof input !== 'object' || input === null) {
      throw new PluginApiException('invalid-args', 'createEntry requires an entry object');
    }
    const entry = normalizeNewEntry(stripHeadword(input as Partial<IEntry>));
    const captures = this.#referencedCaptures(entry);
    const posNames = await partOfSpeechNames([entry]);
    return {
      operation: {kind: 'createEntry', entry, summary: describeEntry(resolvePartsOfSpeech(entry, posNames))},
      identifiedBy: entry,
      captures,
      apply: async saved => (await this.withHeadwords([
        await this.api.createEntry(replaceStrings(entry, saved), {includeComplexFormsAndComponents: false, autoAddMainPublication: true}),
      ]))[0],
    };
  }

  /**
   * updateEntry has compare-and-swap semantics: `before` must match the entry's CURRENT state or
   * the call fails with `conflict`. That's what makes the approval dialog trustworthy — the diff
   * it shows is guaranteed to be the real effect. Without the check, a plugin could fabricate
   * `before` so the dialog shows "cat → dog" while the write actually clobbers something else.
   */
  private async prepareUpdate(beforeInput: unknown, afterInput: unknown, partOfSpeechNames = this.partOfSpeechLookup()): Promise<PreparedWrite | null> {
    // Drop the computed `headword` so it never reaches the real diff/apply — it's not a model field.
    const before = stripHeadword(beforeInput as IEntry);
    const after = stripHeadword(afterInput as IEntry);
    if (!before?.id || !after?.id || before.id !== after.id) {
      throw new PluginApiException('invalid-args', 'updateEntry requires before and after versions of the same entry');
    }
    const captures = this.#referencedCaptures(after);
    const current = await this.api.getEntry(before.id);
    if (!current) {
      throw new PluginApiException('conflict', 'The entry no longer exists — it may have been deleted');
    }
    if (diffSummary(before, current).length > 0) {
      throw new PluginApiException('conflict',
        'The entry changed since it was fetched — fetch it again, reapply your edit, and retry');
    }
    const posNames = await partOfSpeechNames([current, after]);
    const summary = diffSummary(resolvePartsOfSpeech(current, posNames), resolvePartsOfSpeech(after, posNames));
    if (summary.length === 0) return null;
    return {
      operation: {kind: 'updateEntry', before, after, summary},
      identifiedBy: current,
      captures,
      apply: async saved => (await this.withHeadwords([await this.api.updateEntry(before, replaceStrings(after, saved))]))[0],
    };
  }
}

type PartOfSpeechLookup = (entries: IEntry[]) => Promise<ReadonlyMap<string, string>>;

function uniquePartOfSpeechNames(partsOfSpeech: IPartOfSpeech[]): ReadonlyMap<string, string> {
  const named = partsOfSpeech.map(pos => [pos.id, firstText(pos.name) ?? pos.id] as const);
  const counts = new Map<string, number>();
  for (const [, name] of named) counts.set(name, (counts.get(name) ?? 0) + 1);
  return new Map(named.map(([id, name]) => [id, (counts.get(name) ?? 0) > 1 ? `${name} (${id})` : name]));
}

interface PreparedWrite {
  operation: PluginWriteOperation;
  /** Names the entry in a batch summary: the stored entry for updates, so a plugin can't relabel it. */
  identifiedBy: IEntry;
  /** Capture ids the write references; the caller uploads them and passes the media references to apply. */
  captures: string[];
  apply: (saved: ReadonlyMap<string, string>) => Promise<PluginEntry>;
}

/** headword = citationForm (undecorated), else lexemeForm with the morph type's affix tokens. */
export function computeHeadword(entry: IEntry, vernacular: IWritingSystem[], morphTokens: MorphTokens): string {
  for (const ws of vernacular) {
    if (ws.isAudio) continue;
    const citation = entry.citationForm?.[ws.wsId];
    if (citation) return citation;
    const lexeme = entry.lexemeForm?.[ws.wsId];
    if (lexeme) {
      const token = morphTokens[entry.morphType];
      return `${token?.prefix ?? ''}${lexeme}${token?.postfix ?? ''}`;
    }
  }
  return '';
}

function stripHeadword<T>(entry: T): T {
  if (entry && typeof entry === 'object' && 'headword' in entry) {
    const {headword: _headword, ...rest} = entry as Record<string, unknown>;
    return rest as T;
  }
  return entry;
}

const MIME_BY_EXTENSION: Record<string, string> = {
  mp3: 'audio/mpeg', wav: 'audio/wav', ogg: 'audio/ogg', oga: 'audio/ogg', m4a: 'audio/mp4',
  aac: 'audio/aac', flac: 'audio/flac', webm: 'audio/webm', opus: 'audio/opus',
  jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', gif: 'image/gif', webp: 'image/webp',
  bmp: 'image/bmp', svg: 'image/svg+xml', tif: 'image/tiff', tiff: 'image/tiff',
};

/** Best-effort MIME from the file extension, so plugins can build a typed Blob for <audio>/<img>. */
function guessMimeType(fileName: string | undefined): string | undefined {
  const extension = fileName?.split('.').pop()?.toLowerCase();
  return extension ? MIME_BY_EXTENSION[extension] : undefined;
}

function mediaUriFromUpload(response: IUploadFileResponse): string {
  switch (response.result) {
    case UploadFileResult.SavedLocally:
    case UploadFileResult.SavedToLexbox:
    case UploadFileResult.AlreadyExists:
      if (response.mediaUri) return response.mediaUri;
      throw new PluginApiException('internal', 'The file was saved but no media reference came back');
    case UploadFileResult.TooBig:
      throw new PluginApiException('invalid-args', 'The file is too big to save');
    case UploadFileResult.NotSupported:
      throw new PluginApiException('not-supported', 'Saving files is not supported here');
    default:
      throw new PluginApiException('internal', response.errorMessage ?? 'The file could not be saved');
  }
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  if (typeof value !== 'object' || value === null) return false;
  const prototype: unknown = Object.getPrototypeOf(value);
  return prototype === Object.prototype || prototype === null;
}

function collectStrings(value: unknown, visit: (text: string, key?: string) => void, key?: string): void {
  if (typeof value === 'string') visit(value, key);
  else if (Array.isArray(value)) value.forEach(item => collectStrings(item, visit, key));
  else if (isPlainObject(value)) Object.entries(value).forEach(([k, item]) => collectStrings(item, visit, k));
}

function replaceStrings<T>(value: T, replacements: ReadonlyMap<string, string>): T {
  if (typeof value === 'string') return (replacements.get(value) ?? value) as T;
  if (Array.isArray(value)) return value.map((item: unknown) => replaceStrings(item, replacements)) as T;
  if (isPlainObject(value)) {
    return Object.fromEntries(Object.entries(value).map(([key, item]) => [key, replaceStrings(item, replacements)])) as T;
  }
  return value;
}

function asMicrophoneError(error: unknown): unknown {
  if (!(error instanceof DOMException)) return error;
  if (error.name === 'NotAllowedError') return new PluginApiException('permission-denied', 'Microphone access was denied');
  if (error.name === 'NotFoundError') return new PluginApiException('not-supported', 'No microphone was found');
  return error;
}

function asCaptureLabel(options: unknown): string | undefined {
  const label = readField(options, 'label');
  if (label === undefined || label === null) return undefined;
  if (typeof label !== 'string') throw new PluginApiException('invalid-args', 'label must be a string');
  return label.trim().slice(0, MAX_CAPTURE_LABEL_LENGTH) || undefined;
}

/** Longer requests are capped at {@link MAX_RECORDING_SECONDS}. */
function asMaxSeconds(options: unknown): number {
  const maxSeconds = readField(options, 'maxSeconds');
  if (maxSeconds === undefined || maxSeconds === null) return MAX_RECORDING_SECONDS;
  if (typeof maxSeconds !== 'number' || !Number.isFinite(maxSeconds) || maxSeconds <= 0) {
    throw new PluginApiException('invalid-args', 'maxSeconds must be a positive number');
  }
  return Math.min(maxSeconds, MAX_RECORDING_SECONDS);
}

function asOpenEntryMode(value: unknown): OpenEntryMode {
  if (value === undefined || value === null) return 'view';
  if (typeof value !== 'object') throw new PluginApiException('invalid-args', 'openEntry options must be an object');
  const mode = (value as {mode?: unknown}).mode;
  if (mode === undefined) return 'view';
  if (typeof mode !== 'string' || !KNOWN_OPEN_ENTRY_MODES.includes(mode as OpenEntryMode)) {
    throw new PluginApiException('invalid-args', `Unknown openEntry mode: ${JSON.stringify(mode)}`);
  }
  return mode as OpenEntryMode;
}

function asQuery(value: unknown): PluginEntryQuery {
  if (value === undefined || value === null) return {};
  if (typeof value !== 'object') throw new PluginApiException('invalid-args', 'Query options must be an object');
  return value;
}

function asId(value: unknown): string {
  const id = asNonEmptyString(value, 'id');
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)) {
    throw new PluginApiException('invalid-args', `Not a valid id: ${id}`);
  }
  return id;
}

function asNonEmptyString(value: unknown, name: string): string {
  if (typeof value !== 'string' || !value) throw new PluginApiException('invalid-args', `${name} must be a non-empty string`);
  return value;
}

function asOptionalId(value: unknown): string | undefined {
  return value === undefined || value === null ? undefined : asId(value);
}

/** Reads a named field off an options object argument, tolerating a missing/omitted object. */
function readField(arg: unknown, name: string): unknown {
  if (arg === undefined || arg === null) return undefined;
  if (typeof arg !== 'object') throw new PluginApiException('invalid-args', 'Options must be an object');
  return (arg as Record<string, unknown>)[name];
}

function asOptionalNumber(value: unknown): number | undefined {
  if (value === undefined || value === null) return undefined;
  if (typeof value !== 'number' || !Number.isFinite(value)) throw new PluginApiException('invalid-args', 'Expected a number');
  return value;
}

function asOptionalStringArray(value: unknown): string[] | undefined {
  if (value === undefined || value === null) return undefined;
  if (!Array.isArray(value) || value.some(item => typeof item !== 'string')) {
    throw new PluginApiException('invalid-args', 'Expected an array of strings');
  }
  return value as string[];
}

function asSubjectType(value: unknown): SubjectType {
  if (typeof value !== 'string' || !Object.values(SubjectType).includes(value as SubjectType)) {
    throw new PluginApiException('invalid-args', `Not a valid subject type: ${String(value)}`);
  }
  return value as SubjectType;
}

function asActivitySort(value: unknown): ActivitySort {
  if (value === undefined || value === null) return ActivitySort.NewestFirst;
  if (typeof value !== 'string' || !Object.values(ActivitySort).includes(value as ActivitySort)) {
    throw new PluginApiException('invalid-args', `Not a valid activity sort: ${JSON.stringify(value)}`);
  }
  return value as ActivitySort;
}

function toQueryOptions(query: PluginEntryQuery): IQueryOptions {
  const limit = Math.min(Math.max(query.limit ?? DEFAULT_ENTRY_LIMIT, 1), MAX_ENTRY_LIMIT);
  const offset = Math.max(query.offset ?? 0, 0);
  const useRelevance = !!query.search && !query.sort;
  return {
    count: limit,
    offset,
    order: {
      field: useRelevance ? SortField.SearchRelevance : SortField.Headword,
      writingSystem: query.sort?.writingSystem ?? 'default',
      ascending: query.sort?.ascending ?? true,
    },
    filter: toGridifyFilter(query.filter),
  };
}

/**
 * Plugins only get structured filters; the gridify string syntax stays an internal detail.
 * Inputs are strictly validated since they end up inside a query expression.
 */
export function toGridifyFilter(filter: PluginEntryFilter | undefined): {gridifyFilter: string} | undefined {
  if (!filter) return undefined;
  const parts: string[] = [];
  if (filter.semanticDomainCode !== undefined) {
    if (!/^[0-9.]+$/.test(filter.semanticDomainCode)) {
      throw new PluginApiException('invalid-args', `Not a valid semantic domain code: ${filter.semanticDomainCode}`);
    }
    parts.push(`Senses.SemanticDomains.Code=${filter.semanticDomainCode}`);
  }
  if (filter.partOfSpeechId !== undefined) {
    parts.push(`Senses.PartOfSpeechId=${asId(filter.partOfSpeechId)}`);
  }
  // The missing-* expressions mirror the "provide-missing" task queries in tasks-service.ts.
  if (filter.missingGlossWs !== undefined) {
    parts.push(`(Senses=null|Senses.Gloss[${asWsId(filter.missingGlossWs)}]=)`);
  }
  if (filter.missingExampleWs !== undefined) {
    parts.push(`(Senses.ExampleSentences=null|Senses.ExampleSentences.Sentence[${asWsId(filter.missingExampleWs)}]=)`);
  }
  if (filter.missingPartOfSpeech) {
    parts.push('Senses.PartOfSpeechId=');
  }
  if (parts.length === 0) return undefined;
  return {gridifyFilter: parts.join(',')};
}

function asWsId(value: string): string {
  if (!/^[a-zA-Z][a-zA-Z0-9-]*$/.test(value)) {
    throw new PluginApiException('invalid-args', `Not a valid writing system code: ${value}`);
  }
  return value;
}

/** Fills in ids and required collections so a plugin can supply just the interesting fields. */
function normalizeNewEntry(input: Partial<IEntry>): IEntry {
  const entry: IEntry = {
    morphType: MorphTypeKind.Stem,
    homographNumber: 0,
    ...input,
    id: input.id || crypto.randomUUID(),
    lexemeForm: input.lexemeForm ?? {},
    citationForm: input.citationForm ?? {},
    literalMeaning: input.literalMeaning ?? {},
    note: input.note ?? {},
    senses: input.senses ?? [],
    components: [],
    complexForms: [],
    complexFormTypes: input.complexFormTypes ?? [],
    publishIn: input.publishIn ?? [],
  };
  for (const sense of entry.senses) {
    sense.id = sense.id || crypto.randomUUID();
    sense.entryId = entry.id;
    sense.gloss = sense.gloss ?? {};
    sense.definition = sense.definition ?? {};
    sense.semanticDomains = sense.semanticDomains ?? [];
    sense.exampleSentences = sense.exampleSentences ?? [];
    sense.pictures = sense.pictures ?? [];
    for (const example of sense.exampleSentences) {
      example.id = example.id || crypto.randomUUID();
      example.senseId = sense.id;
      example.sentence = example.sentence ?? {};
      example.translations = example.translations ?? [];
    }
  }
  return entry;
}

/** Keys that are structural noise in a write summary: generated ids and ordering bookkeeping. */
const SUMMARY_NOISE_KEYS = new Set(['id', 'entryId', 'senseId', 'order']);
/** App defaults normalizeNewEntry stamps on every create; a matching value says nothing. */
const SUMMARY_DEFAULT_VALUES: Record<string, unknown> = {morphType: MorphTypeKind.Stem, homographNumber: 0};

/**
 * Saving uses a sense's `partOfSpeechId`; a `partOfSpeech` object alongside it is only a label the
 * plugin chose. So a summary shows one "Part of speech" named from the project's own list. When the
 * two disagree, both stay raw so neither is hidden.
 */
function resolvePartsOfSpeech(entry: IEntry, names: ReadonlyMap<string, string>): IEntry {
  if (!Array.isArray(entry.senses)) return entry;
  const senses = entry.senses.map(sense => {
    if (typeof sense !== 'object' || sense === null) return sense;
    const {partOfSpeechId, partOfSpeech, ...rest} = sense;
    const objectId = partOfSpeech?.id;
    if (objectId && objectId !== partOfSpeechId) return sense;
    return {...rest, partOfSpeech: partOfSpeechId ? names.get(partOfSpeechId) ?? partOfSpeechId : undefined};
  });
  return {...entry, senses: senses as IEntry['senses']};
}

/**
 * Copy of a value with empty leaves ('', null, undefined, {}, []) and noise keys removed, so a
 * created entry's summary lists exactly the substance that will be stored. Returns undefined when
 * nothing remains.
 */
export function pruneForSummary(value: unknown): unknown {
  if (value === null || value === undefined || value === '') return undefined;
  if (Array.isArray(value)) {
    const pruned = value.map(pruneForSummary).filter(item => item !== undefined);
    return pruned.length === 0 ? undefined : pruned;
  }
  if (typeof value === 'object') {
    const result: Record<string, unknown> = {};
    for (const [key, item] of Object.entries(value)) {
      if (SUMMARY_NOISE_KEYS.has(key)) continue;
      if (key in SUMMARY_DEFAULT_VALUES && SUMMARY_DEFAULT_VALUES[key] === item) continue;
      const pruned = pruneForSummary(item);
      if (pruned !== undefined) result[key] = pruned;
    }
    return Object.keys(result).length === 0 ? undefined : result;
  }
  return value;
}

/**
 * One line per leaf value of the (pruned) entry, so the approval dialog shows EVERYTHING that will
 * be stored — a hand-picked field list here would let a plugin smuggle data through the fields the
 * list forgot.
 */
export function describeEntry(entry: IEntry): string[] {
  const lines: string[] = [];
  leafLines(pruneForSummary(entry), [], lines);
  return capLines(lines);
}

function leafLines(value: unknown, path: PathSegment[], lines: string[], render: (leaf: unknown) => string = renderValue): void {
  if (value === undefined || value === null || value === '') return;
  if (Array.isArray(value)) {
    value.forEach((item, index) => leafLines(item, [...path, index], lines, render));
    return;
  }
  if (typeof value === 'object') {
    const text = plainRichText(value, path);
    if (text !== undefined) {
      if (text) lines.push(`${formatPath(path)}: ${render(text)}`);
      return;
    }
    for (const [key, item] of Object.entries(value)) {
      if (SUMMARY_NOISE_KEYS.has(key)) continue;
      leafLines(item, [...path, key], lines, render);
    }
    return;
  }
  lines.push(`${formatPath(path)}: ${render(value)}`);
}

/** Human-readable field-level diff between two JSON-ish values, for the write-approval dialog. */
export function diffSummary(before: unknown, after: unknown): string[] {
  const lines: string[] = [];
  diffInto(before, after, [], lines);
  return capLines(lines);
}

function diffInto(before: unknown, after: unknown, path: PathSegment[], lines: string[]): void {
  if (deepEqual(before, after)) return;
  const beforeText = isAbsent(before) ? '' : plainRichText(before, path);
  const afterText = isAbsent(after) ? '' : plainRichText(after, path);
  // Equal text with different spans is still a real write, so it falls through to the full diff.
  if (beforeText !== undefined && afterText !== undefined && beforeText !== afterText) {
    lines.push(`${formatPath(path)}: ${renderValue(beforeText)} → ${renderValue(afterText)}`);
    return;
  }
  if (isAbsent(before) && Array.isArray(after)) return diffInto([], after, path, lines);
  if (isAbsent(after) && Array.isArray(before)) return diffInto(before, [], path, lines);
  if (isAbsent(before) && isExpandable(after)) {
    lines.push(`${formatPath(path)}: ${gt`added`}`);
    leafLines(after, path, lines, leaf => `${renderValue(undefined)} → ${renderValue(leaf)}`);
    return;
  }
  if (isAbsent(after) && isExpandable(before)) {
    lines.push(`${formatPath(path)}: ${gt`removed`}`);
    leafLines(before, path, lines, leaf => `${renderValue(leaf)} → ${renderValue(undefined)}`);
    return;
  }
  const bothObjects =
    typeof before === 'object' && before !== null && !Array.isArray(before) &&
    typeof after === 'object' && after !== null && !Array.isArray(after);
  if (bothObjects) {
    const keys = new Set([...Object.keys(before), ...Object.keys(after)]);
    for (const key of keys) {
      diffInto(
        (before as Record<string, unknown>)[key],
        (after as Record<string, unknown>)[key],
        [...path, key],
        lines);
    }
    return;
  }
  if (Array.isArray(before) && Array.isArray(after)) {
    const length = Math.max(before.length, after.length);
    for (let i = 0; i < length; i++) {
      diffInto(before[i], after[i], [...path, i], lines);
    }
    return;
  }
  lines.push(`${formatPath(path)}: ${renderValue(before)} → ${renderValue(after)}`);
}

type PathSegment = string | number;

function isAbsent(value: unknown): boolean {
  return value === undefined || value === null;
}

/** An added/removed item is listed field by field, except a reference that reads by its name. */
function isExpandable(value: unknown): value is object {
  return typeof value === 'object' && value !== null && !Array.isArray(value) && referenceLabel(value) === undefined;
}

/**
 * The dialog's readers are dictionary editors, not developers, so paths render as the app's own
 * field names ("Sense 1 Gloss (en)"), falling back to the raw key for anything unknown — coverage
 * must never depend on this list being complete.
 */
function fieldLabel(key: string): string | undefined {
  switch (key) {
    case 'lexemeForm': return gt`Word`;
    case 'citationForm': return gt`Citation form`;
    case 'literalMeaning': return gt`Literal meaning`;
    case 'note': return gt`Note`;
    case 'morphType': return gt`Morph type`;
    case 'homographNumber': return gt`Homograph number`;
    case 'publishIn': return gt`Publish in`;
    case 'complexFormTypes': return gt`Complex form type`;
    case 'components': return gt`Component`;
    case 'complexForms': return gt`Complex form`;
    case 'senses': return gt`Sense`;
    case 'gloss': return gt`Gloss`;
    case 'definition': return gt`Definition`;
    case 'partOfSpeech': return gt`Part of speech`;
    case 'partOfSpeechId': return gt`Part of speech`;
    case 'semanticDomains': return gt`Semantic domain`;
    case 'exampleSentences': return gt`Example`;
    case 'sentence': return gt`Sentence`;
    case 'translations': return gt`Translation`;
    case 'reference': return gt`Reference`;
    case 'pictures': return gt`Picture`;
    case 'caption': return gt`Caption`;
    case 'mediaUri': return gt`File`;
    default: return undefined;
  }
}

function formatPath(segments: PathSegment[]): string {
  const parts: string[] = [];
  for (let i = 0; i < segments.length; i++) {
    const segment = segments[i];
    if (typeof segment === 'number') {
      // An index humanizes onto the collection's label: senses,0 → "Sense 1".
      if (parts.length > 0) parts[parts.length - 1] += ` ${segment + 1}`;
      else parts.push(`${segment + 1}`);
      continue;
    }
    const label = fieldLabel(segment);
    if (label !== undefined) parts.push(label);
    // An unknown trailing key is usually a writing system id: lexemeForm,seh → "Word (seh)".
    else if (i === segments.length - 1) parts.push(`(${segment})`);
    else parts.push(segment);
  }
  return parts.join(' ');
}

function deepEqual(a: unknown, b: unknown): boolean {
  if (a === b) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || a === null || b === null) return false;
  if (Array.isArray(a) !== Array.isArray(b)) return false;
  if (Array.isArray(a) && Array.isArray(b)) {
    return a.length === b.length && a.every((item, index) => deepEqual(item, b[index]));
  }
  const aRecord = a as Record<string, unknown>;
  const bRecord = b as Record<string, unknown>;
  const keys = new Set([...Object.keys(aRecord), ...Object.keys(bRecord)]);
  for (const key of keys) {
    if (!deepEqual(aRecord[key], bRecord[key])) return false;
  }
  return true;
}

function renderValue(value: unknown): string {
  if (value === undefined || value === null || value === '') return gt`(empty)`;
  if (typeof value === 'string' && value.startsWith(PENDING_CAPTURE_PREFIX)) {
    return value.startsWith(`${PENDING_CAPTURE_PREFIX}audio:`) ? gt`(new recording)` : gt`(new picture)`;
  }
  if (typeof value === 'string') return `"${value}"`;
  if (typeof value === 'object') {
    const label = referenceLabel(value);
    if (label !== undefined) return label;
  }
  return JSON.stringify(value);
}

/** Referenced items (semantic domains, parts of speech, publications) read by their name. */
function referenceLabel(value: object): string | undefined {
  if (Array.isArray(value)) return undefined;
  const named = value as {code?: unknown; name?: unknown};
  const name = firstText(named.name);
  if (name === undefined) return undefined;
  return typeof named.code === 'string' && named.code ? `${named.code} ${name}` : `"${name}"`;
}

function firstText(multiString: unknown): string | undefined {
  if (typeof multiString !== 'object' || multiString === null) return undefined;
  const text = Object.values(multiString as Record<string, unknown>).find(candidate => typeof candidate === 'string' && candidate);
  return typeof text === 'string' ? text : undefined;
}

/**
 * A rich string whose spans hold only text in the field's own writing system reads as that text.
 * Anything else (formatting, another writing system) stays expanded so it isn't hidden.
 */
function plainRichText(value: unknown, path: PathSegment[]): string | undefined {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return undefined;
  const {spans, ...rest} = value as Record<string, unknown>;
  if (!Array.isArray(spans) || hasValues(rest)) return undefined;
  const ws = path[path.length - 1];
  let text = '';
  for (const span of spans) {
    if (typeof span !== 'object' || span === null) return undefined;
    const {text: spanText, ws: spanWs, ...formatting} = span as Record<string, unknown>;
    if (typeof spanText !== 'string' || spanWs !== ws || hasValues(formatting)) return undefined;
    text += spanText;
  }
  return text;
}

function hasValues(record: Record<string, unknown>): boolean {
  return Object.values(record).some(item => !isAbsent(item));
}

// Bidi embedding/override/isolate marks and control characters can visually reorder or hide parts
// of a summary line, making the dialog read differently from what is applied — strip them.
// eslint-disable-next-line no-control-regex
const SUMMARY_UNSAFE_CHARS = /[\u0000-\u001F\u007F\u200E\u200F\u202A-\u202E\u2066-\u2069]/g;

function sanitizeLine(line: string): string {
  return line.replace(SUMMARY_UNSAFE_CHARS, ' ');
}

function capLines(lines: string[]): string[] {
  const sanitized = lines.map(sanitizeLine);
  if (sanitized.length <= MAX_SUMMARY_LINES) return sanitized;
  const hidden = sanitized.length - MAX_SUMMARY_LINES;
  return [...sanitized.slice(0, MAX_SUMMARY_LINES), gt`…and ${hidden} more changes`];
}

/** Flattens each batched op's summary under a numbered header, for the single confirmation dialog. */
function buildBatchSummary(operations: {operation: PluginWriteOperation; headword: string}[]): string[] {
  const lines: string[] = [];
  operations.forEach(({operation, headword}, index) => {
    const label = operation.kind === 'createEntry'
      ? (headword ? gt`Add entry “${headword}”` : gt`Add entry`)
      : (headword ? gt`Change entry “${headword}”` : gt`Change entry`);
    lines.push(`${index + 1}. ${label}:`);
    for (const line of operation.summary) lines.push(`   ${line}`);
  });
  return capLines(lines);
}
