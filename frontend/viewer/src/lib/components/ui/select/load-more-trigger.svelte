<script lang="ts">
  import {useIntersectionObserver, watch} from 'runed';

  /**
   * Option rows are slow to mount (hundreds of ms per 100 on a phone), so long selects render a page at a time and
   * put this after the last rendered row to load the next page once it scrolls near view.
   */
  let {
    root,
    rendered,
    highlighted = $bindable(),
    onLoadMore,
  }: {root: HTMLElement | null; rendered: number; highlighted: string; onLoadMore: () => void} = $props();

  let element = $state<HTMLElement | null>(null);

  // bits-ui highlights the first item whenever items register, then a tick later scrolls to whatever is
  // highlighted. Only that reset is undone: the highlight as soon as it happens, the scroll position after
  // bits-ui's scroll. Both expire after a frame, leaving the user's own key presses alone.
  let undo: {highlighted: string; scrollTop: number; reset: boolean} | undefined;
  function loadMore() {
    const saved = (undo = {highlighted, scrollTop: root?.scrollTop ?? 0, reset: false});
    onLoadMore();
    requestAnimationFrame(() => {
      if (saved.reset && root) root.scrollTop = saved.scrollTop;
      if (undo === saved) undo = undefined;
    });
  }
  watch(
    () => highlighted,
    () => {
      if (!undo || undo.reset || highlighted === undo.highlighted) return;
      undo.reset = true;
      if (undo.highlighted) highlighted = undo.highlighted;
    },
  );

  // The margin also loads when arrowing down to the last row.
  useIntersectionObserver(
    () => element,
    (entries) => {
      if (entries.some((entry) => entry.isIntersecting)) loadMore();
    },
    {root: () => root, rootMargin: '0px 0px 150px 0px'},
  );
</script>

<!-- A new element per page gets a fresh observer, which reports right away if it's still in view -->
{#key rendered}
  <div bind:this={element} aria-hidden="true" class="h-px"></div>
{/key}
