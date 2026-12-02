<!--
	Delayed loading component that checks cache first, then delays actual loading.
	Useful for virtual scrolling where items might be destroyed before loading completes.

	Usage:
	<Delayed
		load={() => fetchEntry(id)}
		getCached={() => cache.get(id)}
		delay={150}
	>
		{#snippet children(state)}
			{#if state.loading}
				<Skeleton />
			{:else if state.error}
				<ErrorDisplay error={state.error} />
			{:else}
				<EntryView entry={state.current} />
			{/if}
		{/snippet}
	</Delayed>
-->
<script lang="ts" generics="T">
  import {untrack, type Snippet} from 'svelte';
  import {watch} from 'runed';

  type DelayedState<T> = {
    loading: boolean;
    current: T | undefined;
    error: unknown | undefined;
  };

  interface Props<T> {
    load: () => Promise<T> | undefined;
    getCached?: () => T | undefined;
    delay?: number;
    children: Snippet<[state: DelayedState<T>]>;
  }

  let {load, getCached, delay = 150, children}: Props<T> = $props();

  const LOADING: DelayedState<T> = {loading: true, current: undefined, error: undefined};

  function cachedState(): DelayedState<T> | undefined {
    const cached = getCached?.();
    return cached === undefined ? undefined : {loading: false, current: cached, error: undefined};
  }

  // Read the cache up front so a cached item never renders its loading state for a frame.
  let state = $state<DelayedState<T>>(untrack(cachedState) ?? LOADING);
  // Bumped whenever a load is started or cancelled, so a stale load can't overwrite newer state.
  let runId = 0;

  watch(
    () => [load, getCached],
    () => {
      const cached = cachedState();
      state = cached ?? LOADING;
      if (cached) return;

      const currentRun = ++runId;
      const timeoutId = setTimeout(() => void doLoad(currentRun), delay);
      return () => {
        clearTimeout(timeoutId);
        runId++;
      };
    },
  );

  async function doLoad(currentRun: number) {
    let loaded: DelayedState<T>;
    try {
      loaded = {loading: false, current: await load?.(), error: undefined};
    } catch (error) {
      loaded = {loading: false, current: undefined, error};
    }
    if (currentRun === runId) state = loaded;
  }
</script>

{@render children(state)}
