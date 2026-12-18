<script lang="ts">
  import type {Snippet} from 'svelte';
  import {t} from 'svelte-i18n-lingui';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {pt} from '$lib/views/view-text';

  let {
    showDiacriticsHint,
    onIgnoreDiacritics,
    children,
  }: {
    showDiacriticsHint: boolean;
    onIgnoreDiacritics: () => void;
    children?: Snippet;
  } = $props();

  const viewService = useViewService();
</script>

<div class="flex flex-col items-center justify-center h-full gap-4 px-4">
  <div class="flex flex-col items-center gap-1 text-center" role="status">
    <p class="text-muted-foreground">{pt($t`No entries found`, $t`No words found`, viewService.currentView)}</p>
    {#if showDiacriticsHint}
      <p class="text-sm text-muted-foreground">
        {$t`Diacritics must match exactly.`}
        <button type="button" class="underline hover:text-foreground" onclick={onIgnoreDiacritics}>{$t`Ignore diacritics`}</button>
      </p>
    {/if}
  </div>

  {@render children?.()}
</div>
