import papi, { logger } from '@papi/backend';
import { getErrorMessage } from 'platform-bible-utils';

/** How long to wait before reconnecting, e.g. while FW Lite is still starting. */
const RECONNECT_DELAY_MS = 2000;

/** The data of one `entries-changed` event that FW Lite sends. */
export interface FwLiteEntriesChanged {
  projectCode: string;
  changedEntryIds: string[];
  deletedEntryIds: string[];
}

/** What following FW Lite's entry changes reports. */
export interface EntriesChangedListener {
  /** Called for each change FW Lite reports. */
  onChange: (change: FwLiteEntriesChanged) => void;
  /**
   * Called each time the stream connects, since changes made before then, or while it was
   * disconnected, were not reported.
   */
  onConnect: () => void;
}

/**
 * Follows FW Lite's stream of entry changes until `signal` aborts. Reconnects whenever the stream
 * fails or ends, as FW Lite ends it for a reader that falls behind.
 */
export async function followEntriesChanged(
  baseUrl: string,
  listener: EntriesChangedListener,
  signal: AbortSignal,
): Promise<void> {
  while (!signal.aborted) {
    // One connection at a time, so each is meant to finish before the next starts.
    // eslint-disable-next-line no-await-in-loop
    await followOnce(baseUrl, listener, signal);
  }
}

/** Follows one connection to the stream until it fails or ends, then waits before returning. */
async function followOnce(
  baseUrl: string,
  { onChange, onConnect }: EntriesChangedListener,
  signal: AbortSignal,
): Promise<void> {
  try {
    const response = await papi.fetch(`${baseUrl}/api/events/entries-changed`, { signal });
    if (!response.ok || !response.body) {
      throw new Error(`FW Lite answered ${response.status} ${response.statusText}`);
    }
    onConnect();
    await readEvents(response.body, onChange);
  } catch (e) {
    if (signal.aborted) return;
    logger.debug('Not following FW Lite entry changes:', getErrorMessage(e));
  }
  await delay(RECONNECT_DELAY_MS, signal);
}

/** Reads server-sent events from `body` until it ends, calling `onChange` for each change. */
async function readEvents(
  body: ReadableStream<Uint8Array>,
  onChange: (change: FwLiteEntriesChanged) => void,
): Promise<void> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let buffered = '';
  for (;;) {
    // Chunks arrive in order, each after the one before.
    // eslint-disable-next-line no-await-in-loop
    const { done, value } = await reader.read();
    if (done) return;
    buffered += decoder.decode(value, { stream: true }).replace(/\r\n?/g, '\n');
    let end = buffered.indexOf('\n\n');
    while (end >= 0) {
      dispatch(buffered.slice(0, end), onChange);
      buffered = buffered.slice(end + 2);
      end = buffered.indexOf('\n\n');
    }
  }
}

/** Calls `onChange` for one event block when it is an entry change. */
function dispatch(block: string, onChange: (change: FwLiteEntriesChanged) => void): void {
  let eventType = 'message';
  const data: string[] = [];
  block.split('\n').forEach((line) => {
    const colon = line.indexOf(':');
    const field = colon < 0 ? line : line.slice(0, colon);
    const value = colon < 0 ? '' : line.slice(colon + 1).replace(/^ /, '');
    if (field === 'event') eventType = value;
    else if (field === 'data') data.push(value);
  });
  if (eventType !== 'entries-changed' || !data.length) return;
  let change: FwLiteEntriesChanged;
  try {
    // eslint-disable-next-line no-type-assertion/no-type-assertion
    change = JSON.parse(data.join('\n')) as FwLiteEntriesChanged;
  } catch (e) {
    logger.warn('Unreadable FW Lite entry change:', getErrorMessage(e));
    return;
  }
  onChange(change);
}

function delay(ms: number, signal: AbortSignal): Promise<void> {
  return new Promise((resolve) => {
    const timeout = setTimeout(() => {
      signal.removeEventListener('abort', onAbort);
      resolve();
    }, ms);
    function onAbort() {
      clearTimeout(timeout);
      resolve();
    }
    signal.addEventListener('abort', onAbort, { once: true });
  });
}
