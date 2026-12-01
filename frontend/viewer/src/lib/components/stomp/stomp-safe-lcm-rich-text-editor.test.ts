import {afterEach, beforeAll, describe, expect, it, vi} from 'vitest';
import {flushSync, mount, unmount, type Component} from 'svelte';
import {writable} from 'svelte/store';
import type {useLocation} from 'svelte-routing';

type RootLocation = ReturnType<typeof useLocation>;
type RouteLocation = Parameters<Parameters<RootLocation['subscribe']>[0]>[0];

vi.stubGlobal('matchMedia', (query: string) => ({
  matches: false,
  media: query,
  onchange: null,
  addEventListener: () => {},
  removeEventListener: () => {},
  addListener: () => {},
  removeListener: () => {},
  dispatchEvent: () => false,
}));

function countingLocation() {
  const store = writable<RouteLocation>({pathname: '/', search: '', state: {}});
  let subscribers = 0;
  return {
    get subscribers() {
      return subscribers;
    },
    subscribe(run: Parameters<RootLocation['subscribe']>[0]) {
      subscribers++;
      const unsubscribe = store.subscribe(run);
      return () => {
        subscribers--;
        unsubscribe();
      };
    },
  } satisfies RootLocation & {subscribers: number};
}

describe('StompSafeLcmRichTextEditor', () => {
  let app: ReturnType<typeof mount> | undefined;
  let host: Component<{location: RootLocation; onchange: () => void}>;
  // Imported after the matchMedia stub: the editor reads it when its module loads
  beforeAll(async () => {
    host = (await import('./test/StompRichTextEditorHost.svelte')).default;
  }, 60_000);
  afterEach(async () => {
    if (app) await unmount(app);
    app = undefined;
    document.body.innerHTML = '';
  });

  it('leaves no location subscription behind once destroyed', async () => {
    const location = countingLocation();
    const target = document.createElement('div');
    document.body.appendChild(target);
    app = mount(host, {target, props: {location, onchange: () => {}}});
    flushSync();

    await unmount(app);
    app = undefined;

    // A subscription left on the app-wide location store keeps the destroyed editor (and its entry view) alive
    expect(location.subscribers).toBe(0);
  });
});
