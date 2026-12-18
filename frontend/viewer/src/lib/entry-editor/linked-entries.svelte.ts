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
  const newestLoad = new Map<string, number>();
  let loadCount = 0;

  async function load(ids: string[]): Promise<void> {
    if (!ids.length) return;
    const loadNumber = ++loadCount;
    ids.forEach(id => newestLoad.set(id, loadNumber));
    for (const entry of await api.getEntriesByIds(ids)) {
      // skip a link removed mid-load and a reply that a newer load or a delete has overtaken
      if (newestLoad.get(entry.id) === loadNumber) entries.set(entry.id, entry);
    }
  }

  $effect(() => {
    const ids = getIds();
    for (const id of [...newestLoad.keys()].filter(id => !ids.includes(id))) {
      newestLoad.delete(id);
      entries.delete(id);
    }
    void load(ids.filter(id => !newestLoad.has(id)));
  });

  eventBus.onEntriesChanged(event => {
    for (const id of event.deletedEntryIds.filter(id => newestLoad.has(id))) {
      newestLoad.set(id, ++loadCount);
      entries.delete(id);
    }
    void load(event.changedEntryIds.filter(id => newestLoad.has(id)));
  });

  return {get: id => entries.get(id)};
}
