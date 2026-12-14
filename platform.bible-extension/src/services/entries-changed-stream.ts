import papi, { logger } from '@papi/backend';
import { createParser } from 'eventsource-parser';
import type { LexiconEntriesChanged } from 'lexicon';
import { getErrorMessage, wait } from 'platform-bible-utils';

/** How long to wait before reconnecting, e.g. while FW Lite is still starting. */
const RECONNECT_DELAY_MS = 2000;

/** The parts of an FW Lite `ProjectEvent` wrapping an `EntriesChangedEvent` that are read here. */
interface FwLiteEntriesChangedEvent {
  project: { name: string; dataFormat: number };
  event: { changedEntryIds: string[]; deletedEntryIds: string[] };
}

/** FW Lite's `ProjectDataFormat`, which it sends as a number. */
const lexiconTypeByDataFormat = ['Harmony', 'FwData'] as const;

/**
 * Follows FW Lite's event stream until `signal` aborts, calling `onChange` for each entry change.
 * Reconnects whenever the stream fails or ends; changes made while disconnected are not reported.
 */
export async function followEntriesChanged(
  baseUrl: string,
  onChange: (change: LexiconEntriesChanged) => void,
  signal: AbortSignal,
): Promise<void> {
  while (!signal.aborted) {
    // One connection at a time, so each is meant to finish before the next starts.
    // eslint-disable-next-line no-await-in-loop
    await followOnce(baseUrl, onChange, signal);
    // eslint-disable-next-line no-await-in-loop
    if (!signal.aborted) await wait(RECONNECT_DELAY_MS);
  }
}

/** Follows one connection to the stream until it fails or ends. */
async function followOnce(
  baseUrl: string,
  onChange: (change: LexiconEntriesChanged) => void,
  signal: AbortSignal,
): Promise<void> {
  let reader: ReadableStreamDefaultReader<Uint8Array> | undefined;
  try {
    const response = await papi.fetch(`${baseUrl}/api/events`, { signal });
    if (!response.ok || !response.body) {
      throw new Error(`FW Lite answered ${response.status} ${response.statusText}`);
    }
    const parser = createParser({
      onEvent: ({ event, data }) => {
        if (event !== 'EntriesChanged') return;
        const change = parseEntriesChanged(data);
        if (change) onChange(change);
      },
    });
    reader = response.body.getReader();
    const decoder = new TextDecoder();
    for (;;) {
      // Chunks arrive in order, each after the one before.
      // eslint-disable-next-line no-await-in-loop
      const { done, value } = await reader.read();
      if (done) return;
      parser.feed(decoder.decode(value, { stream: true }));
    }
  } catch (e) {
    if (!signal.aborted) logger.debug('Not following FW Lite entry changes:', getErrorMessage(e));
  } finally {
    // Closes the connection when an error left it open.
    reader?.cancel().catch(() => {});
  }
}

function parseEntriesChanged(data: string): LexiconEntriesChanged | undefined {
  try {
    // eslint-disable-next-line no-type-assertion/no-type-assertion
    const { project, event } = JSON.parse(data) as FwLiteEntriesChangedEvent;
    return {
      lexiconCode: project.name,
      lexiconType: lexiconTypeByDataFormat[project.dataFormat],
      changedEntryIds: event.changedEntryIds,
      deletedEntryIds: event.deletedEntryIds,
    };
  } catch (e) {
    logger.warn('Unreadable FW Lite entry change:', getErrorMessage(e));
    return undefined;
  }
}
