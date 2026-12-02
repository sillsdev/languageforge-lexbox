/* eslint-disable */
// @ts-nocheck — injected verbatim into plugin iframes, not app code.
// FW Lite plugin SDK. This file is injected verbatim (via ?raw import) into every plugin's
// sandboxed iframe, so it must stay plain, dependency-free, widely-supported JavaScript.
// It talks to the host app exclusively through postMessage; see plugin-api-types.ts for the protocol.
(function () {
  'use strict';
  if (window.fwlite) return;

  var pending = new Map();
  var nextId = 1;
  var context = null;
  var launchContext = {};
  var recordingStoppedListeners = [];
  var defaultCapabilities = {openEntryModes: [], comments: false, history: false, recordAudio: false, microphone: false, capturePhoto: false};
  var initResolve;
  var ready = new Promise(function (resolve) { initResolve = resolve; });

  window.addEventListener('message', function (event) {
    if (event.source !== window.parent) return;
    var data = event.data;
    if (!data || data.source !== 'fwlite-plugin-host') return;
    if (data.kind === 'init') {
      if (context) return;
      launchContext = data.context || {};
      context = {
        apiVersion: data.apiVersion,
        project: data.project,
        theme: data.theme,
        permissions: data.permissions,
        capabilities: data.capabilities || defaultCapabilities,
      };
      initResolve(context);
      return;
    }
    if (data.kind === 'event') {
      if (data.event === 'recordingStopped') {
        recordingStoppedListeners.slice().forEach(function (listener) {
          try { listener({reason: data.reason}); } catch (error) { setTimeout(function () { throw error; }); }
        });
      }
      return;
    }
    if (data.kind === 'response') {
      var handler = pending.get(data.id);
      if (!handler) return;
      pending.delete(data.id);
      if (data.ok) {
        handler.resolve(data.result);
      } else {
        var error = new Error((data.error && data.error.message) || 'Unknown plugin API error');
        error.code = (data.error && data.error.code) || 'internal';
        handler.reject(error);
      }
    }
  });

  function call(method, args) {
    return ready.then(function () {
      return new Promise(function (resolve, reject) {
        var id = nextId++;
        pending.set(id, {resolve: resolve, reject: reject});
        window.parent.postMessage({source: 'fwlite-plugin', v: 1, kind: 'request', id: id, method: method, args: args}, '*');
      });
    });
  }

  window.fwlite = {
    apiVersion: 1,
    /** Resolves once the host has connected. All API calls implicitly wait for this. */
    ready: ready,
    get project() { return context && context.project; },
    get theme() { return context && context.theme; },
    /** The permissions this plugin declared (e.g. 'edit', 'internet'), as granted by the host. */
    get permissions() { return (context && context.permissions) || []; },
    /**
     * What this host supports, so you can feature-detect:
     * {openEntryModes, comments, history, recordAudio, microphone, capturePhoto}.
     * Hosts without comments/history reject those calls with code 'not-supported'.
     */
    get capabilities() { return (context && context.capabilities) || defaultCapabilities; },
    /** Launch context; `context.entryId` is set when the user opened this plugin from an entry, else absent. */
    get context() { return launchContext; },

    getWritingSystems: function () { return call('getWritingSystems', []); },
    getEntries: function (query) { return call('getEntries', [query || {}]); },
    countEntries: function (query) { return call('countEntries', [query || {}]); },
    getEntry: function (id) { return call('getEntry', [id]); },
    getPartsOfSpeech: function () { return call('getPartsOfSpeech', []); },
    getSemanticDomains: function () { return call('getSemanticDomains', []); },

    /**
     * Fetches the bytes for a media reference — an audio writing-system value (from an audio ws in
     * lexemeForm/citationForm/example, etc.) or a sense picture's `mediaUri`. The app downloads the
     * file automatically on first use, so this can take a moment and can fail when offline.
     * Resolves to {data: ArrayBuffer, fileName, mimeType} or null (offline / not found).
     * Turn it into something playable/showable in your iframe, e.g.:
     *   var m = await fwlite.getMedia(uri);
     *   if (m) audio.src = URL.createObjectURL(new Blob([m.data], {type: m.mimeType || ''}));
     */
    getMedia: function (mediaUri) { return call('getMedia', [mediaUri]); },

    /**
     * Writing requires <meta name="fwlite-plugin-permissions" content="edit"> in your <head>;
     * without it these calls reject with code 'permission-denied' before the user is even asked.
     * updateEntry(before, after): 'before' must match the entry's CURRENT state — if someone
     * edited it since you fetched it, the call rejects with code 'conflict'; re-fetch and retry.
     * While a plugin is being previewed, writes are shown but not saved, and reject
     * with code 'preview'; tell the user nothing was saved (it is not a decline).
     */
    createEntry: function (entry) { return call('createEntry', [entry]); },
    updateEntry: function (before, after) { return call('updateEntry', [before, after]); },

    /**
     * Applies several changes behind a SINGLE approval dialog (instead of one dialog per write).
     * Pass an array of {type:'createEntry', entry} and/or {type:'updateEntry', before, after}.
     * Resolves to the resulting entries in order; rejects with code 'permission-denied' if the user declines.
     */
    applyChanges: function (operations) { return call('applyChanges', [operations]); },

    /**
     * Opens an entry. options.mode: 'view' (default, read-only dialog), 'edit' (editable dialog),
     * 'window' (separate window; falls back to 'view' where unsupported), or 'navigate' (leaves the
     * plugin — loses plugin state). 'view'/'edit'/'window' keep your plugin running underneath.
     */
    openEntry: function (entryId, options) { return call('openEntry', [entryId, options || {}]); },
    notify: function (message) { return call('notify', [message]); },

    /**
     * Capturing audio and pictures. The app records or takes the picture with its own UI and
     * resolves to a PENDING capture {id, mimeType, data: Blob}; nothing is saved yet. Play or show
     * `data` (URL.createObjectURL), and if the user keeps it, put `id` where a media reference goes
     * in createEntry/updateEntry (an audio writing-system value, or a picture's mediaUri). The app
     * saves the file only when that write is approved. Captures are dropped when the plugin closes.
     * recordAudio({label}) / capturePhoto({label}) open an app dialog; resolve to null if closed.
     */
    recordAudio: function (options) { return call('recordAudio', [options || {}]); },
    capturePhoto: function (options) { return call('capturePhoto', [options || {}]); },
    /**
     * Records with your own UI (needs <meta name="fwlite-plugin-permissions" content="microphone">).
     * Resolves once recording has started; the app shows a Recording badge with a Stop button.
     * Recording ends after options.maxSeconds (default and max 60), when the user presses Stop on
     * the badge, or when the plugin is hidden; onRecordingStopped then fires and stopRecording()
     * still resolves to the take. Starting while recording rejects with code 'invalid-state'.
     */
    startRecording: function (options) { return call('startRecording', [options || {}]); },
    stopRecording: function () { return call('stopRecording', []); },
    /** callback({reason: 'limit' | 'user' | 'hidden'}) when the app ends a recording. Returns an unsubscribe function. */
    onRecordingStopped: function (callback) {
      recordingStoppedListeners.push(callback);
      return function () {
        var index = recordingStoppedListeners.indexOf(callback);
        if (index >= 0) recordingStoppedListeners.splice(index, 1);
      };
    },

    /**
     * Comments (read-only). subjectType is 'Entry' | 'Sense' | 'ExampleSentence'.
     * Not every host supports comments — check fwlite.capabilities.comments, and declare
     * <meta name="fwlite-plugin-requires" content="comments"> if your plugin can't work without them.
     * getUnreadComments()/countUnreadComments() with no threadId cover the whole project (read
     * status is per-device). A thread groups comments about one subject; getUserComments lists them.
     */
    getCommentThreads: function (options) { return call('getCommentThreads', [options]); },
    getCommentThread: function (threadId) { return call('getCommentThread', [threadId]); },
    getUserComments: function (threadId) { return call('getUserComments', [threadId]); },
    getUnreadComments: function (options) { return call('getUnreadComments', [options || {}]); },
    getUnreadCommentsForSubject: function (options) { return call('getUnreadCommentsForSubject', [options]); },
    countUnreadComments: function (options) { return call('countUnreadComments', [options || {}]); },

    /**
     * Activity / history (read-only). getActivity is the project-wide change feed (newest first);
     * getEntityHistory(entityId) is one entry's timeline. Not every host supports history — check
     * fwlite.capabilities.history (calls reject with code 'not-supported' where missing), and
     * declare <meta name="fwlite-plugin-requires" content="history"> if you can't work without it.
     */
    getActivity: function (query) { return call('getActivity', [query || {}]); },
    getEntityHistory: function (entityId) { return call('getEntityHistory', [entityId]); },
    getChangeContext: function (options) { return call('getChangeContext', [options]); },
    getObjectAtCommit: function (options) { return call('getObjectAtCommit', [options]); },
    listActivityAuthors: function () { return call('listActivityAuthors', []); },
    listActivityChangeTypes: function () { return call('listActivityChangeTypes', []); },

    storage: {
      get: function (key) { return call('storageGet', [key]); },
      set: function (key, value) { return call('storageSet', [key, value]); },
      remove: function (key) { return call('storageRemove', [key]); },
    },

    /** Flattens a rich string ({spans: [{text}]}) or plain string to text. */
    asText: function (value) {
      if (value == null) return '';
      if (typeof value === 'string') return value;
      if (Array.isArray(value.spans)) {
        return value.spans.map(function (span) { return span.text || ''; }).join('');
      }
      return '';
    },

    /**
     * The entry's headword the way FW Lite shows it: citation form, else the lexeme form with the
     * morph type's affix markers (e.g. "-s", "un-"). Computed by the app and attached to every
     * entry you receive — use this instead of reading citationForm/lexemeForm yourself.
     */
    headword: function (entry) {
      return (entry && typeof entry.headword === 'string') ? entry.headword : '';
    },

    /** Picks the first non-empty value from a multistring, preferring the given writing systems. */
    firstValue: function (multiString, preferredWs) {
      if (!multiString) return '';
      var wsList = (preferredWs || []).concat(Object.keys(multiString));
      for (var i = 0; i < wsList.length; i++) {
        var text = window.fwlite.asText(multiString[wsList[i]]);
        if (text) return text;
      }
      return '';
    },
  };

  window.parent.postMessage({source: 'fwlite-plugin', v: 1, kind: 'sdk-ready'}, '*');
})();
