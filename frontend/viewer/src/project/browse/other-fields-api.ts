import type {IMiniLcmJsInvokable} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IMiniLcmJsInvokable';

/**
 * PROTOTYPE. A view of the API for the "In definitions and examples" section: its counts and pages are the
 * backend's background queries, which the backend stops whenever any other entry read arrives (the core search,
 * most of all). A stopped query answers nothing. This asks again while the search is still the one it was asked
 * for, and gives up, by throwing, once it is not. Asking again costs nothing while the other read runs: the
 * backend holds the new request until that read is done.
 */
export function otherFieldsApi(api: IMiniLcmJsInvokable, currentSearch: () => string): IMiniLcmJsInvokable {
  // a stopped query arrives as null; the generated types call that undefined, or leave it out for arrays
  async function answered<T>(query: string | undefined, ask: () => Promise<T | null | undefined>): Promise<T> {
    for (;;) {
      const answer = await ask();
      if (answer !== null && answer !== undefined) return answer;
      if (query !== currentSearch()) throw new Error('The search moved on');
    }
  }

  return new Proxy(api, {
    get(target, property) {
      if (property === 'countEntries') {
        const count: IMiniLcmJsInvokable['countEntries'] = (query, options) =>
          answered(query, () => target.countOtherFields(query ?? '', options));
        return count;
      }
      if (property === 'searchEntries') {
        const search: IMiniLcmJsInvokable['searchEntries'] = (query, options) =>
          answered(query, () => target.searchOtherFields(query, options));
        return search;
      }
      const value: unknown = Reflect.get(target, property, target);
      if (typeof value !== 'function') return value;
      const bound: unknown = value.bind(target);
      return bound;
    },
  });
}
