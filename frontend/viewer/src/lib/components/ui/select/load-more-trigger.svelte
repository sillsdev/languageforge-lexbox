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

  // bits-ui highlights (and scrolls to) the first item whenever items register. Only that change is undone,
  // so the undo expires after a frame and leaves the user's own key presses alone.
  let undo: {highlighted: string; scrollTop: number} | undefined;
  function loadMore() {
    undo = {highlighted, scrollTop: root?.scrollTop ?? 0};
    onLoadMore();
    requestAnimationFrame(() => (undo = undefined));
  }
  watch(
    () => highlighted,
    () => {
      if (!undo || highlighted === undo.highlighted) return;
      if (undo.highlighted) highlighted = undo.highlighted;
      if (root) root.scrollTop = undo.scrollTop;
      undo = undefined;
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
