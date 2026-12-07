<script lang="ts">
  import Button from '$lib/components/ui/button/button.svelte';
  import {t} from 'svelte-i18n-lingui';

  let {
    direction,
    onShow,
    findSelectedRow,
  }: {
    direction: 'above' | 'below';
    onShow: () => Promise<boolean>;
    findSelectedRow: () => HTMLElement | null | undefined;
  } = $props();

  async function onclick() {
    if (!await onShow()) return;
    // This button unmounts, so hand focus to the row rather than letting it drop to <body>.
    // The row may first render as a skeleton until its batch loads, so wait for it.
    const deadline = performance.now() + 2000;
    function focusSelectedRow() {
      // the user has put focus somewhere else meanwhile
      if (document.activeElement && document.activeElement !== document.body) return;
      const row = findSelectedRow();
      if (row) row.focus({preventScroll: true});
      else if (performance.now() < deadline) requestAnimationFrame(focusSelectedRow);
    }
    requestAnimationFrame(focusSelectedRow);
  }
</script>

<Button variant="outline"
        size="sm"
        class="rounded-full bg-popover dark:bg-popover hover:bg-accent dark:hover:bg-accent shadow-lg"
        icon={direction === 'above' ? 'i-mdi-arrow-up' : 'i-mdi-arrow-down'}
        {onclick}>
  {$t`Show selected`}
</Button>
