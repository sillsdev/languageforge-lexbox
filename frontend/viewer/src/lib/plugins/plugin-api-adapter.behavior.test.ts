import {afterEach, beforeEach, describe, expect, it, vi} from 'vitest';
import {PluginApiAdapter, type PluginHostCallbacks} from './plugin-api-adapter';
import {PluginApiException, type PendingCapture, type PluginPermission, type PluginWriteOperation} from './plugin-api-types';
import {UploadFileResult} from '$lib/dotnet-types/generated-types/MiniLcm/Media/UploadFileResult';
import {createMemoryStorageBackend, PluginStorage} from './plugin-local-data';
import type {IEntry, IMiniLcmJsInvokable} from '$lib/dotnet-types';

const ENTRY_ID = '11111111-1111-4111-8111-111111111111';
const SENSE_ID = '22222222-2222-4222-8222-222222222222';
const NOUN_ID = '33333333-3333-4333-8333-333333333333';
const VERB_ID = '44444444-4444-4444-8444-444444444444';

function makeEntry(overrides: Partial<IEntry> = {}): IEntry {
  return {
    id: ENTRY_ID,
    lexemeForm: {seh: 'nyumba'},
    citationForm: {},
    literalMeaning: {},
    note: {},
    senses: [],
    components: [],
    complexForms: [],
    complexFormTypes: [],
    publishIn: [],
    morphType: 'Stem',
    homographNumber: 0,
    ...overrides,
  } as unknown as IEntry;
}

// Kept un-cast so assertions read vi.fn properties directly (the adapter casts when consuming).
function makeApi(overrides: Partial<Record<string, unknown>> = {}) {
  return {
    getWritingSystems: vi.fn(() => Promise.resolve({vernacular: [{wsId: 'seh', isAudio: false}], analysis: []})),
    getMorphTypes: vi.fn(() => Promise.resolve([])),
    getPartsOfSpeech: vi.fn(() => Promise.resolve([
      {id: NOUN_ID, name: {en: 'Noun'}, predefined: true},
      {id: VERB_ID, name: {en: 'Verb'}, predefined: true},
    ])),
    getEntry: vi.fn(() => Promise.resolve<IEntry | null>(makeEntry())),
    createEntry: vi.fn((entry: IEntry) => Promise.resolve(entry)),
    updateEntry: vi.fn((_before: IEntry, after: IEntry) => Promise.resolve(after)),
    saveFile: vi.fn((_file: Blob, metadata: {filename: string}) =>
      Promise.resolve({result: UploadFileResult.SavedLocally, mediaUri: `saved/${metadata.filename}`})),
    ...overrides,
  };
}
type MockApi = ReturnType<typeof makeApi>;

const DIALOG_TAKE = new File(['take'], 'recording-1.flac', {type: 'audio/flac'});
const PHOTO = new File(['jpeg'], 'photo.jpg', {type: 'image/jpeg'});
const HEADLESS_TAKE = new File(['take'], 'recording-2.flac', {type: 'audio/flac'});

function makeCaptureCallbacks() {
  return {
    recordAudio: vi.fn((_label: string | undefined) => Promise.resolve<File | null>(DIALOG_TAKE)),
    capturePhoto: vi.fn((_label: string | undefined) => Promise.resolve<File | null>(PHOTO)),
    startRecording: vi.fn((_maxSeconds: number) => Promise.resolve()),
    stopRecording: vi.fn(() => Promise.resolve(HEADLESS_TAKE)),
    discardRecording: vi.fn(),
    recordingStopped: vi.fn(),
  };
}
type CaptureCallbacks = ReturnType<typeof makeCaptureCallbacks>;

function makeAdapter(options: {
  api?: MockApi;
  permissions?: PluginPermission[];
  capabilities?: {comments: boolean; history: boolean; microphone?: boolean};
  confirmWrite?: (operation: PluginWriteOperation) => Promise<boolean>;
  writeMode?: 'live' | 'preview';
  storage?: PluginStorage;
  capture?: CaptureCallbacks;
} = {}) {
  const confirmWrite = options.confirmWrite ?? (() => Promise.resolve(true));
  const callbacks: PluginHostCallbacks = {
    confirmWrite,
    openEntry: vi.fn(),
    notify: vi.fn(),
    ...(options.capture ?? makeCaptureCallbacks()),
  };
  return new PluginApiAdapter(
    (options.api ?? makeApi()) as unknown as IMiniLcmJsInvokable,
    options.storage ?? new PluginStorage('test-project', 'test-plugin'),
    {
      permissions: options.permissions ?? ['edit'],
      capabilities: {microphone: true, ...(options.capabilities ?? {comments: true, history: true})},
      writeMode: options.writeMode,
    },
    callbacks,
  );
}

beforeEach(() => localStorage.clear());

describe('handle dispatch', () => {
  it('does not expose saveFile', async () => {
    const saveFile = vi.fn();
    const adapter = makeAdapter({api: makeApi({saveFile})});
    await expect(async () => await adapter.handle('saveFile', [new ArrayBuffer(1), {filename: 'a.webm', mimeType: 'audio/webm'}]))
      .rejects.toMatchObject({code: 'unknown-method'});
    expect(saveFile).not.toHaveBeenCalled();
  });

  it('rejects unknown methods', async () => {
    const adapter = makeAdapter();
    await expect(async () => await adapter.handle('dropAllTables', [])).rejects.toMatchObject({code: 'unknown-method'});
  });

  it('rejects malformed args via the decoder table', async () => {
    const adapter = makeAdapter();
    await expect(async () => await adapter.handle('getEntry', ['not-a-guid'])).rejects.toMatchObject({code: 'invalid-args'});
    await expect(async () => await adapter.handle('notify', [42])).rejects.toMatchObject({code: 'invalid-args'});
  });

  it('dispatches decoded calls to the typed implementation', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api});
    const entry = await adapter.handle('getEntry', [ENTRY_ID]) as {headword: string};
    expect(entry.headword).toBe('nyumba');
  });
});

describe('edit permission', () => {
  it('rejects every write method for plugins that did not declare edit', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api, permissions: []});
    for (const [method, args] of [
      ['createEntry', [{lexemeForm: {seh: 'x'}}]],
      ['updateEntry', [makeEntry(), makeEntry()]],
      ['applyChanges', [[]]],
    ] as const) {
      await expect(async () => await adapter.handle(method, [...args]), method).rejects.toMatchObject({code: 'permission-denied'});
    }
    expect(api.createEntry).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });

  it('read methods work without any permissions', async () => {
    const adapter = makeAdapter({permissions: []});
    await expect(adapter.handle('getEntry', [ENTRY_ID])).resolves.toBeTruthy();
  });
});

describe('capability gating', () => {
  it('rejects comment and history methods when the host lacks the feature', async () => {
    const adapter = makeAdapter({capabilities: {comments: false, history: false}});
    await expect(async () => await adapter.handle('getCommentThread', [ENTRY_ID])).rejects.toMatchObject({code: 'not-supported'});
    await expect(async () => await adapter.handle('getEntityHistory', [ENTRY_ID])).rejects.toMatchObject({code: 'not-supported'});
    await expect(async () => await adapter.handle('getActivity', [{}])).rejects.toMatchObject({code: 'not-supported'});
  });
});

describe('updateEntry compare-and-swap', () => {
  it('applies and summarizes the true diff when before matches the current entry', async () => {
    const api = makeApi();
    let confirmed: PluginWriteOperation | undefined;
    const adapter = makeAdapter({api, confirmWrite: op => ((confirmed = op), Promise.resolve(true))});

    const before = makeEntry();
    const after = makeEntry({lexemeForm: {seh: 'yumba'}});
    await adapter.handle('updateEntry', [before, after]);

    expect(api.updateEntry).toHaveBeenCalled();
    expect(confirmed?.summary.join('\n')).toContain('Word (seh): "nyumba" → "yumba"');
  });

  it('rejects with conflict when before does not match the current entry (fabricated or stale)', async () => {
    // DB actually holds "precious data"; the plugin claims before was "cat" to disguise the overwrite.
    const api = makeApi({getEntry: vi.fn(() => Promise.resolve(makeEntry({citationForm: {seh: 'precious data'}})))});
    const adapter = makeAdapter({api});

    const fabricatedBefore = makeEntry({citationForm: {seh: 'cat'}});
    const after = makeEntry({citationForm: {seh: 'dog'}});
    await expect(async () => await adapter.handle('updateEntry', [fabricatedBefore, after]))
      .rejects.toMatchObject({code: 'conflict'});
    expect(api.updateEntry).not.toHaveBeenCalled();
  });

  it('rejects with conflict when the entry was deleted', async () => {
    const api = makeApi({getEntry: vi.fn(() => Promise.resolve(null))});
    const adapter = makeAdapter({api});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({citationForm: {seh: 'x'}})]))
      .rejects.toMatchObject({code: 'conflict'});
  });

  it('skips the dialog and the write when nothing changed', async () => {
    const api = makeApi();
    const confirmWrite = vi.fn(() => Promise.resolve(true));
    const adapter = makeAdapter({api, confirmWrite});
    await adapter.handle('updateEntry', [makeEntry(), makeEntry()]);
    expect(confirmWrite).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });
});

describe('createEntry summary completeness', () => {
  it('surfaces every non-empty field, so nothing can be smuggled past the dialog', async () => {
    let confirmed: PluginWriteOperation | undefined;
    const adapter = makeAdapter({confirmWrite: op => ((confirmed = op), Promise.resolve(true))});

    await adapter.handle('createEntry', [{
      lexemeForm: {seh: 'nyumba'},
      note: {en: 'smuggled note'},
      literalMeaning: {en: 'house-place'},
      senses: [{gloss: {en: 'house'}, pictures: [{mediaUri: 'sil-media://x/1', caption: {}}]}],
    }]);

    const summary = confirmed!.summary.join('\n');
    expect(summary).toContain('Word (seh): "nyumba"');
    expect(summary).toContain('Note (en): "smuggled note"');
    expect(summary).toContain('Literal meaning (en): "house-place"');
    expect(summary).toContain('Sense 1 Gloss (en): "house"');
    expect(summary).toContain('Sense 1 Picture 1 File: "sil-media://x/1"');
  });

  it('declines reject with permission-denied and nothing is applied', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api, confirmWrite: () => Promise.resolve(false)});
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {seh: 'x'}}]))
      .rejects.toMatchObject({code: 'permission-denied'});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {seh: 'b'}})]))
      .rejects.toMatchObject({code: 'permission-denied'});
    await expect(async () => await adapter.handle('applyChanges', [[{type: 'createEntry', entry: {lexemeForm: {seh: 'c'}}}]]))
      .rejects.toMatchObject({code: 'permission-denied'});
    expect(api.createEntry).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });
});

describe('updateEntry summary of added, removed and referenced items', () => {
  function sense(overrides: Record<string, unknown> = {}) {
    return {id: SENSE_ID, entryId: ENTRY_ID, gloss: {en: 'house'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: [], ...overrides};
  }

  async function summarize(current: IEntry, after: IEntry): Promise<string[]> {
    let confirmed: PluginWriteOperation | undefined;
    const api = makeApi({getEntry: vi.fn(() => Promise.resolve(current))});
    const adapter = makeAdapter({api, confirmWrite: op => ((confirmed = op), Promise.resolve(true))});
    await adapter.handle('updateEntry', [current, after]);
    return confirmed!.summary;
  }

  it('lists the fields of a newly added example, in full, not its JSON', async () => {
    const current = makeEntry({senses: [sense()]});
    const long = 'Ndi nyumba yanga '.repeat(10).trim();
    const example = {
      id: crypto.randomUUID(), senseId: SENSE_ID, reference: {},
      sentence: {seh: {spans: [{text: long, ws: 'seh'}]}},
      translations: [{id: crypto.randomUUID(), text: {en: {spans: [{text: 'It is my house', ws: 'en'}]}}}],
    };
    const after = makeEntry({senses: [sense({exampleSentences: [example]})]});

    const summary = await summarize(current, after);

    expect(summary).toEqual([
      'Sense 1 Example 1: added',
      `Sense 1 Example 1 Sentence (seh): (empty) → "${long}"`,
      'Sense 1 Example 1 Translation 1 text (en): (empty) → "It is my house"',
    ]);
  });

  it('keeps rich text formatting and foreign-writing-system spans visible', async () => {
    function example(spans: unknown[]) {
      return {id: SENSE_ID, sentence: {seh: {spans}}, translations: []};
    }
    const current = makeEntry({senses: [sense({exampleSentences: [example([{text: 'a', ws: 'seh'}])]})]});
    const after = makeEntry({senses: [sense({exampleSentences: [example([{text: 'a', ws: 'seh', bold: 'On'}, {text: 'b', ws: 'en'}])]})]});
    const summary = (await summarize(current, after)).join('\n');
    expect(summary).toContain('bold');
    expect(summary).toContain('"en"');
  });

  it('lists the fields of a removed sense', async () => {
    const current = makeEntry({senses: [sense()]});
    const summary = await summarize(current, makeEntry({senses: []}));
    expect(summary).toEqual(['Sense 1: removed', 'Sense 1 Gloss (en): "house" → (empty)']);
  });

  it('shows a part of speech change as one line, named from the project list', async () => {
    const current = makeEntry({senses: [sense()]});
    const after = makeEntry({senses: [sense({partOfSpeechId: NOUN_ID, partOfSpeech: {id: NOUN_ID, name: {en: 'Noun'}}})]});
    expect(await summarize(current, after)).toEqual(['Sense 1 Part of speech: (empty) → "Noun"']);
  });

  it('names a part of speech set by id alone', async () => {
    const current = makeEntry({senses: [sense({partOfSpeechId: NOUN_ID, partOfSpeech: {id: NOUN_ID, name: {en: 'Noun'}}})]});
    const after = makeEntry({senses: [sense({partOfSpeechId: VERB_ID, partOfSpeech: {id: NOUN_ID, name: {en: 'Noun'}}})]});
    // The stale object disagrees with the id that gets saved, so both stay visible.
    expect((await summarize(current, after)).join('\n')).toContain(VERB_ID);

    const idOnly = makeEntry({senses: [sense({partOfSpeechId: VERB_ID})]});
    expect(await summarize(current, idOnly)).toEqual(['Sense 1 Part of speech: "Noun" → "Verb"']);
  });

  it('ignores a plugin-supplied part of speech name', async () => {
    const current = makeEntry({senses: [sense()]});
    const after = makeEntry({senses: [sense({partOfSpeechId: VERB_ID, partOfSpeech: {id: VERB_ID, name: {en: 'Noun'}}})]});
    expect(await summarize(current, after)).toEqual(['Sense 1 Part of speech: (empty) → "Verb"']);
  });

  it('keeps a change between two same-named parts of speech', async () => {
    const current = makeEntry({senses: [sense({partOfSpeechId: NOUN_ID})]});
    const after = makeEntry({senses: [sense({partOfSpeechId: VERB_ID})]});
    let confirmed: PluginWriteOperation | undefined;
    const api = makeApi({
      getEntry: vi.fn(() => Promise.resolve(current)),
      getPartsOfSpeech: vi.fn(() => Promise.resolve([
        {id: NOUN_ID, name: {en: 'Noun'}, predefined: true},
        {id: VERB_ID, name: {en: 'Noun'}, predefined: false},
      ])),
    });
    const adapter = makeAdapter({api, confirmWrite: op => ((confirmed = op), Promise.resolve(true))});
    await adapter.handle('updateEntry', [current, after]);
    expect(api.updateEntry).toHaveBeenCalledTimes(1);
    expect(confirmed!.summary).toEqual([`Sense 1 Part of speech: "Noun (${NOUN_ID})" → "Noun (${VERB_ID})"`]);
  });
});

describe('summary sanitization', () => {
  it('strips bidi override and control characters that could disguise a change', async () => {
    let confirmed: PluginWriteOperation | undefined;
    const adapter = makeAdapter({confirmWrite: op => ((confirmed = op), Promise.resolve(true))});
    await adapter.handle('createEntry', [{lexemeForm: {seh: 'evil‮txt.exe'}}]);
    const summary = confirmed!.summary.join('\n');
    expect(summary).not.toContain('‮');
    expect(summary).toContain('txt.exe');
  });
});

describe('applyChanges', () => {
  it('shows ONE dialog covering the whole batch and applies in order', async () => {
    const api = makeApi();
    const confirmWrite = vi.fn((op: PluginWriteOperation) => {
      expect(op.kind).toBe('batch');
      expect(op.kind === 'batch' && op.count).toBe(2);
      return Promise.resolve(true);
    });
    const adapter = makeAdapter({api, confirmWrite});

    const results = await adapter.handle('applyChanges', [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a'}}},
      {type: 'updateEntry', before: makeEntry(), after: makeEntry({lexemeForm: {seh: 'b'}})},
    ]]) as unknown[];

    expect(confirmWrite).toHaveBeenCalledTimes(1);
    expect(results).toHaveLength(2);
    expect(api.createEntry).toHaveBeenCalledTimes(1);
    expect(api.updateEntry).toHaveBeenCalledTimes(1);
  });

  it('fetches the parts of speech once per batch', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api});
    await adapter.handle('applyChanges', [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a'}, senses: [{partOfSpeechId: NOUN_ID}]}},
      {type: 'createEntry', entry: {lexemeForm: {seh: 'b'}, senses: [{partOfSpeechId: VERB_ID}]}},
    ]]);
    expect(api.getPartsOfSpeech).toHaveBeenCalledTimes(1);
  });

  it('heads each operation with its headword, taken from the stored entry for updates', async () => {
    let confirmed: PluginWriteOperation | undefined;
    const adapter = makeAdapter({confirmWrite: op => ((confirmed = op), Promise.resolve(true))});

    await adapter.handle('applyChanges', [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a\u202Eb'}}},
      {type: 'updateEntry', before: makeEntry(), after: makeEntry({lexemeForm: {seh: 'yumba'}})},
    ]]);

    expect(confirmed!.summary).toEqual([
      '1. Add entry “a b”:',
      '   Word (seh): "a b"',
      '2. Change entry “nyumba”:',
      '   Word (seh): "nyumba" → "yumba"',
    ]);
  });

  it('a conflict in ANY operation fails the batch before anything is applied', async () => {
    const api = makeApi({getEntry: vi.fn(() => Promise.resolve(makeEntry({citationForm: {seh: 'someone edited this'}})))});
    const adapter = makeAdapter({api});
    await expect(async () => await adapter.handle('applyChanges', [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a'}}},
      {type: 'updateEntry', before: makeEntry(), after: makeEntry({lexemeForm: {seh: 'b'}})},
    ]])).rejects.toMatchObject({code: 'conflict'});
    expect(api.createEntry).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });
});

describe('preview write mode', () => {
  function approve(_operation: PluginWriteOperation) {
    return Promise.resolve(true);
  }

  it('shows each write like a live run, then rejects with preview and applies nothing', async () => {
    const api = makeApi();
    const confirmWrite = vi.fn(approve);
    const adapter = makeAdapter({api, confirmWrite, writeMode: 'preview'});

    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {seh: 'a'}}]))
      .rejects.toMatchObject({code: 'preview'});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {seh: 'b'}})]))
      .rejects.toMatchObject({code: 'preview'});
    await expect(async () => await adapter.handle('applyChanges', [[{type: 'createEntry', entry: {lexemeForm: {seh: 'c'}}}]]))
      .rejects.toMatchObject({code: 'preview'});

    expect(confirmWrite).toHaveBeenCalledTimes(3);
    expect(confirmWrite.mock.calls.map(([op]) => op.kind)).toEqual(['createEntry', 'updateEntry', 'batch']);
    expect(api.createEntry).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });

  it('still enforces compare-and-swap, so the preview is honest about a conflict', async () => {
    const api = makeApi({getEntry: vi.fn(() => Promise.resolve(makeEntry({citationForm: {seh: 'someone edited this'}})))});
    const confirmWrite = vi.fn(approve);
    const adapter = makeAdapter({api, confirmWrite, writeMode: 'preview'});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {seh: 'b'}})]))
      .rejects.toMatchObject({code: 'conflict'});
    expect(confirmWrite).not.toHaveBeenCalled();
  });

  it('still requires the edit permission', async () => {
    const adapter = makeAdapter({permissions: [], writeMode: 'preview'});
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {seh: 'a'}}]))
      .rejects.toMatchObject({code: 'permission-denied'});
  });

  it('keeps plugin storage in memory, out of localStorage', async () => {
    const adapter = makeAdapter({
      writeMode: 'preview',
      storage: new PluginStorage('test-project', 'test-plugin', createMemoryStorageBackend()),
    });
    await adapter.handle('storageSet', ['progress', 3]);
    await expect(adapter.handle('storageGet', ['progress'])).resolves.toBe(3);
    expect(localStorage.length).toBe(0);
  });
});

describe('PluginApiException plumbing', () => {
  it('is an Error with a code', () => {
    const error = new PluginApiException('conflict', 'boom');
    expect(error).toBeInstanceOf(Error);
    expect(error.code).toBe('conflict');
  });
});

const AUDIO_WS = 'seh-Zxxx-x-audio';

describe('capture args', () => {
  it('rejects a non-string label and a bad maxSeconds', async () => {
    const adapter = makeAdapter({permissions: ['microphone']});
    await expect(async () => await adapter.handle('recordAudio', [{label: 42}])).rejects.toMatchObject({code: 'invalid-args'});
    await expect(async () => await adapter.handle('capturePhoto', ['label'])).rejects.toMatchObject({code: 'invalid-args'});
    await expect(async () => await adapter.handle('startRecording', [{maxSeconds: 0}])).rejects.toMatchObject({code: 'invalid-args'});
    await expect(async () => await adapter.handle('startRecording', [{maxSeconds: '5'}])).rejects.toMatchObject({code: 'invalid-args'});
  });

  it('passes the label to the dialog, trimmed and capped', async () => {
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({capture});
    await adapter.handle('recordAudio', [{label: `  ${'a'.repeat(300)}  `}]);
    await adapter.handle('capturePhoto', [{}]);
    expect(capture.recordAudio).toHaveBeenCalledWith('a'.repeat(200));
    expect(capture.capturePhoto).toHaveBeenCalledWith(undefined);
  });

  it('caps maxSeconds at 60 and defaults to it', async () => {
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    await adapter.handle('startRecording', [{maxSeconds: 600}]);
    await adapter.handle('stopRecording', []);
    await adapter.handle('startRecording', [{}]);
    await adapter.handle('stopRecording', []);
    await adapter.handle('startRecording', [{maxSeconds: 5}]);
    expect(capture.startRecording.mock.calls).toEqual([[60], [60], [5]]);
  });
});

describe('recordAudio and capturePhoto', () => {
  it('resolve to a pending capture with the bytes and save nothing', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api, permissions: []});
    const audio = await adapter.handle('recordAudio', [{}]) as PendingCapture;
    const photo = await adapter.handle('capturePhoto', [{}]) as PendingCapture;

    expect(audio.id).toMatch(/^pending-capture:audio:/);
    expect(audio.mimeType).toBe('audio/flac');
    expect(await audio.data.text()).toBe('take');
    expect(photo.id).toMatch(/^pending-capture:picture:/);
    expect(photo.mimeType).toBe('image/jpeg');
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('resolves to null when the user closes the dialog', async () => {
    const capture = makeCaptureCallbacks();
    capture.recordAudio.mockResolvedValue(null);
    capture.capturePhoto.mockResolvedValue(null);
    const api = makeApi();
    const adapter = makeAdapter({api, capture});
    expect(await adapter.handle('recordAudio', [{}])).toBeNull();
    expect(await adapter.handle('capturePhoto', [{}])).toBeNull();
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('allows one capture dialog at a time', async () => {
    const capture = makeCaptureCallbacks();
    capture.recordAudio.mockReturnValue(new Promise(() => {}));
    const adapter = makeAdapter({capture});
    void adapter.handle('recordAudio', [{}]);
    await expect(async () => await adapter.handle('capturePhoto', [{}])).rejects.toMatchObject({code: 'invalid-state'});
  });

  it('getMedia returns a pending capture\'s bytes without fetching', async () => {
    const getFileStream = vi.fn();
    const adapter = makeAdapter({api: makeApi({getFileStream})});
    const audio = await adapter.handle('recordAudio', [{}]) as PendingCapture;
    const media = await adapter.handle('getMedia', [audio.id]) as {data: ArrayBuffer; mimeType?: string};
    expect(new TextDecoder().decode(media.data)).toBe('take');
    expect(media.mimeType).toBe('audio/flac');
    expect(getFileStream).not.toHaveBeenCalled();
  });
});

describe('startRecording and stopRecording', () => {
  afterEach(() => vi.useRealTimers());

  it('needs the microphone permission', async () => {
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({permissions: ['edit'], capture});
    await expect(async () => await adapter.handle('startRecording', [{}])).rejects.toMatchObject({code: 'permission-denied'});
    expect(capture.startRecording).not.toHaveBeenCalled();
  });

  it('is not supported where the device cannot record', async () => {
    const adapter = makeAdapter({permissions: ['microphone'], capabilities: {comments: true, history: true, microphone: false}});
    await expect(async () => await adapter.handle('startRecording', [{}])).rejects.toMatchObject({code: 'not-supported'});
  });

  it('rejects a second start while recording, and a stop with nothing recording', async () => {
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    await expect(async () => await adapter.handle('stopRecording', [])).rejects.toMatchObject({code: 'invalid-state'});
    await adapter.handle('startRecording', [{}]);
    await expect(async () => await adapter.handle('startRecording', [{}])).rejects.toMatchObject({code: 'invalid-state'});
    await expect(async () => await adapter.handle('recordAudio', [{}])).rejects.toMatchObject({code: 'invalid-state'});
    expect(capture.startRecording).toHaveBeenCalledTimes(1);
  });

  it('stop resolves to a pending capture and saves nothing', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api, permissions: ['microphone']});
    await adapter.handle('startRecording', [{}]);
    const take = await adapter.handle('stopRecording', []) as PendingCapture;
    expect(take.id).toMatch(/^pending-capture:audio:/);
    expect(api.saveFile).not.toHaveBeenCalled();
    await expect(async () => await adapter.handle('stopRecording', [])).rejects.toMatchObject({code: 'invalid-state'});
  });

  it('a denied microphone rejects with permission-denied and allows another try', async () => {
    const capture = makeCaptureCallbacks();
    capture.startRecording.mockRejectedValueOnce(new DOMException('denied', 'NotAllowedError'));
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    await expect(async () => await adapter.handle('startRecording', [{}])).rejects.toMatchObject({code: 'permission-denied'});
    await expect(adapter.handle('startRecording', [{}])).resolves.toBeUndefined();
  });

  it('ends at the time limit, tells the plugin, and stopRecording still returns the take', async () => {
    vi.useFakeTimers();
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    await adapter.handle('startRecording', [{maxSeconds: 5}]);
    await vi.advanceTimersByTimeAsync(4_999);
    expect(capture.stopRecording).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1);
    expect(capture.recordingStopped).toHaveBeenCalledWith('limit');
    expect(capture.stopRecording).toHaveBeenCalledTimes(1);

    const take = await adapter.handle('stopRecording', []) as PendingCapture;
    expect(take.id).toMatch(/^pending-capture:audio:/);
    expect(capture.stopRecording).toHaveBeenCalledTimes(1);
  });

  it('the app can end a recording from the badge; the plugin may then start a new one', async () => {
    const capture = makeCaptureCallbacks();
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    await adapter.handle('startRecording', [{}]);
    adapter.stopActiveRecording('user');
    await vi.waitFor(() => expect(capture.recordingStopped).toHaveBeenCalledWith('user'));
    await expect(adapter.handle('startRecording', [{}])).resolves.toBeUndefined();
    expect(capture.startRecording).toHaveBeenCalledTimes(2);
  });

  it('a hidden view stops the recording and can\'t start another until it is visible again', async () => {
    const hidden = vi.spyOn(document, 'hidden', 'get');
    try {
      const capture = makeCaptureCallbacks();
      const adapter = makeAdapter({permissions: ['microphone'], capture});
      await adapter.handle('startRecording', [{}]);
      hidden.mockReturnValue(true);
      adapter.stopActiveRecording('hidden');
      await vi.waitFor(() => expect(capture.recordingStopped).toHaveBeenCalledWith('hidden'));
      await expect(async () => await adapter.handle('startRecording', [{}])).rejects.toMatchObject({code: 'invalid-state'});
      expect(capture.startRecording).toHaveBeenCalledTimes(1);

      hidden.mockReturnValue(false);
      await expect(adapter.handle('startRecording', [{}])).resolves.toBeUndefined();
      expect(capture.startRecording).toHaveBeenCalledTimes(2);
    } finally {
      hidden.mockRestore();
    }
  });

  it('starts the next take only after the app was told to stop the last one, and keeps the last take', async () => {
    const capture = makeCaptureCallbacks();
    const calls: string[] = [];
    let finishFirstStart!: () => void;
    capture.startRecording
      .mockImplementationOnce(() => new Promise<void>(resolve => finishFirstStart = () => {
        calls.push('start');
        resolve();
      }))
      .mockImplementation(() => {
        calls.push('start');
        return Promise.resolve();
      });
    capture.stopRecording.mockImplementation(() => {
      calls.push('stop');
      return Promise.resolve(HEADLESS_TAKE);
    });
    const adapter = makeAdapter({permissions: ['microphone', 'edit'], capture});

    const firstStart = adapter.handle('startRecording', [{}]);
    await vi.waitFor(() => expect(capture.startRecording).toHaveBeenCalledTimes(1));
    const firstTake = adapter.handle('stopRecording', []) as Promise<PendingCapture>;
    const secondStart = adapter.handle('startRecording', [{}]);
    finishFirstStart();
    await firstStart;
    await secondStart;

    expect(calls).toEqual(['start', 'stop', 'start']);
    const take = await firstTake;
    await expect(adapter.handle('getMedia', [take.id])).resolves.toMatchObject({mimeType: 'audio/flac'});
  });

  it('closing the view discards a running recording, stops the timer and forgets captures', async () => {
    vi.useFakeTimers();
    const capture = makeCaptureCallbacks();
    const api = makeApi();
    const adapter = makeAdapter({api, permissions: ['microphone', 'edit'], capture});
    const audio = await adapter.handle('recordAudio', [{}]) as PendingCapture;
    await adapter.handle('startRecording', [{}]);
    adapter.dispose();
    expect(capture.discardRecording).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(60_000);
    expect(capture.stopRecording).not.toHaveBeenCalled();
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {[AUDIO_WS]: audio.id}}]))
      .rejects.toThrow(/expired/);
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('closing the view while the app is still starting leaves no timer or recording behind', async () => {
    vi.useFakeTimers();
    const capture = makeCaptureCallbacks();
    let finishStart!: () => void;
    capture.startRecording.mockReturnValue(new Promise<void>(resolve => finishStart = resolve));
    const adapter = makeAdapter({permissions: ['microphone'], capture});
    const started = adapter.handle('startRecording', [{}]);
    await vi.waitFor(() => expect(capture.startRecording).toHaveBeenCalled());
    adapter.dispose();
    finishStart();
    await started;
    await vi.advanceTimersByTimeAsync(60_000);
    expect(capture.recordingStopped).not.toHaveBeenCalled();
    expect(capture.stopRecording).not.toHaveBeenCalled();
  });
});

describe('writes that attach a pending capture', () => {
  async function adapterWithCapture(options: Parameters<typeof makeAdapter>[0] = {}) {
    const api = options.api ?? makeApi();
    const adapter = makeAdapter({...options, api});
    const audio = await adapter.handle('recordAudio', [{}]) as PendingCapture;
    return {api, adapter, audio};
  }

  it('saves the capture once the write is approved and stores its media reference', async () => {
    let confirmed: PluginWriteOperation | undefined;
    const {api, adapter, audio} = await adapterWithCapture({confirmWrite: op => {
      confirmed = op;
      expect(api.saveFile).not.toHaveBeenCalled();
      return Promise.resolve(true);
    }});
    await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {seh: 'nyumba', [AUDIO_WS]: audio.id}})]);

    expect(confirmed?.summary.join('\n')).toContain(`Word (${AUDIO_WS}): (empty) → (new recording)`);
    expect(api.saveFile).toHaveBeenCalledTimes(1);
    expect(api.saveFile).toHaveBeenCalledWith(audio.data, {filename: DIALOG_TAKE.name, mimeType: DIALOG_TAKE.type, extraFields: {}});
    expect(api.updateEntry.mock.calls[0][1].lexemeForm[AUDIO_WS]).toBe(`saved/${DIALOG_TAKE.name}`);
  });

  it('replaces a capture used as a picture in a created entry', async () => {
    const api = makeApi();
    const adapter = makeAdapter({api});
    const photo = await adapter.handle('capturePhoto', [{}]) as PendingCapture;
    await adapter.handle('createEntry', [{lexemeForm: {seh: 'x'}, senses: [{pictures: [{mediaUri: photo.id, caption: {}}]}]}]);
    expect(api.createEntry.mock.calls[0][0].senses[0].pictures[0].mediaUri).toBe(`saved/${PHOTO.name}`);
  });

  it('saves nothing when the write is declined', async () => {
    const {api, adapter, audio} = await adapterWithCapture({confirmWrite: () => Promise.resolve(false)});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {[AUDIO_WS]: audio.id}})]))
      .rejects.toMatchObject({code: 'permission-denied'});
    expect(api.saveFile).not.toHaveBeenCalled();
    expect(api.updateEntry).not.toHaveBeenCalled();
  });

  it('saves nothing in preview', async () => {
    const {api, adapter, audio} = await adapterWithCapture({writeMode: 'preview'});
    await expect(async () => await adapter.handle('updateEntry', [makeEntry(), makeEntry({lexemeForm: {[AUDIO_WS]: audio.id}})]))
      .rejects.toMatchObject({code: 'preview'});
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('saves a capture once when a batch uses it twice', async () => {
    const {api, adapter, audio} = await adapterWithCapture();
    await adapter.handle('applyChanges', [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a', [AUDIO_WS]: audio.id}}},
      {type: 'createEntry', entry: {lexemeForm: {seh: 'b', [AUDIO_WS]: audio.id}}},
    ]]);
    expect(api.saveFile).toHaveBeenCalledTimes(1);
    expect(api.createEntry.mock.calls.map(([entry]) => entry.lexemeForm[AUDIO_WS])).toEqual([`saved/${DIALOG_TAKE.name}`, `saved/${DIALOG_TAKE.name}`]);
  });

  it('rejects an unknown capture id before asking the user', async () => {
    const confirmWrite = vi.fn(() => Promise.resolve(true));
    const api = makeApi();
    const adapter = makeAdapter({api, confirmWrite});
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {[AUDIO_WS]: 'pending-capture:audio:made-up'}}]))
      .rejects.toMatchObject({code: 'invalid-args'});
    expect(confirmWrite).not.toHaveBeenCalled();
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('applies nothing when a later operation\'s upload fails, and a retry uploads again', async () => {
    const saveFile = vi.fn()
      .mockResolvedValueOnce({result: UploadFileResult.SavedLocally, mediaUri: 'saved/first'})
      .mockResolvedValueOnce({result: UploadFileResult.TooBig})
      .mockResolvedValue({result: UploadFileResult.SavedLocally, mediaUri: 'saved/second'});
    const {api, adapter, audio} = await adapterWithCapture({api: makeApi({saveFile})});
    const photo = await adapter.handle('capturePhoto', [{}]) as PendingCapture;
    const batch = [[
      {type: 'createEntry', entry: {lexemeForm: {seh: 'a', [AUDIO_WS]: audio.id}}},
      {type: 'createEntry', entry: {lexemeForm: {seh: 'b'}, senses: [{pictures: [{mediaUri: photo.id, caption: {}}]}]}},
    ]];
    await expect(async () => await adapter.handle('applyChanges', batch)).rejects.toMatchObject({code: 'invalid-args'});
    expect(api.createEntry).not.toHaveBeenCalled();

    await adapter.handle('applyChanges', batch);
    expect(saveFile).toHaveBeenCalledTimes(3);
    expect(api.createEntry.mock.calls.map(([entry]) => entry.lexemeForm[AUDIO_WS])).toEqual(['saved/first', undefined]);
    expect(api.createEntry.mock.calls[1][0].senses[0].pictures[0].mediaUri).toBe('saved/second');
  });

  it('still serves a capture through getMedia after it was saved', async () => {
    const getFileStream = vi.fn(() => Promise.resolve({stream: {arrayBuffer: () => Promise.resolve(new ArrayBuffer(3))}, fileName: 'x.flac'}));
    const {adapter, audio} = await adapterWithCapture({api: makeApi({getFileStream})});
    await adapter.handle('createEntry', [{lexemeForm: {[AUDIO_WS]: audio.id}}]);
    await expect(adapter.handle('getMedia', [audio.id])).resolves.toMatchObject({mimeType: 'audio/flac'});
    expect(getFileStream).toHaveBeenCalledWith(`saved/${DIALOG_TAKE.name}`, true);
  });

  it('rejects a picture used as audio and a recording used as a picture', async () => {
    const confirmWrite = vi.fn(() => Promise.resolve(true));
    const {api, adapter, audio} = await adapterWithCapture({confirmWrite});
    const photo = await adapter.handle('capturePhoto', [{}]) as PendingCapture;
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {[AUDIO_WS]: photo.id}}]))
      .rejects.toMatchObject({code: 'invalid-args'});
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {seh: 'x'}, senses: [{pictures: [{mediaUri: audio.id, caption: {}}]}]}]))
      .rejects.toMatchObject({code: 'invalid-args'});
    expect(confirmWrite).not.toHaveBeenCalled();
    expect(api.saveFile).not.toHaveBeenCalled();
  });

  it('reports a file the server refuses, and the write does not run', async () => {
    const {api, adapter, audio} = await adapterWithCapture({api: makeApi({saveFile: vi.fn(() => Promise.resolve({result: UploadFileResult.TooBig}))})});
    await expect(async () => await adapter.handle('createEntry', [{lexemeForm: {[AUDIO_WS]: audio.id}}]))
      .rejects.toMatchObject({code: 'invalid-args', message: 'The file is too big to save'});
    expect(api.createEntry).not.toHaveBeenCalled();
  });
});
