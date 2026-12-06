import type {IEntry} from '$lib/dotnet-types';
import {useProjectEventBus} from '$lib/services/event-bus';
import {useMiniLcmApi} from '$lib/services/service-provider';
import {SvelteMap} from 'svelte/reactivity';

/**
 * The entries an entry links to, loaded beside it so they never enter the edited entry and its update diff.
 * An entry is undefined until it has loaded and after it is deleted; callers fall back to the link's own headword.
 * Call during component init.
 */
export function useLinkedEntries(getIds: () => string[]): {get(id: string): IEntry | undefined} {
  const api = useMiniLcmApi();
  const eventBus = useProjectEventBus();
  const entries = new SvelteMap<string, IEntry>();
  // eslint-disable-next-line svelte/prefer-svelte-reactivity -- the effect below reads and writes it, so it mustn't be reactive
  const requested = new Set<string>();

  async function load(ids: string[]): Promise<void> {
    if (!ids.length) return;
    for (const entry of await api.getEntriesByIds(ids)) {
      // a link removed mid-load is no longer wanted
      if (requested.has(entry.id)) entries.set(entry.id, entry);
    }
  }

  $effect(() => {
    const ids = getIds();
    for (const id of [...requested].filter(id => !ids.includes(id))) {
      requested.delete(id);
      entries.delete(id);
    }
    const missing = ids.filter(id => !requested.has(id));
    missing.forEach(id => requested.add(id));
    void load(missing);
  });

  eventBus.onEntriesChanged(event => {
    event.deletedEntryIds.forEach(id => entries.delete(id));
    void load(event.changedEntryIds.filter(id => requested.has(id)));
  });

  return {get: id => entries.get(id)};
}
