<script lang="ts">
  import {t} from 'svelte-i18n-lingui';
  import {cn} from '$lib/utils';
  import {useViewService} from '$lib/views/view-service.svelte';
  import {pt} from '$lib/views/view-text';

  let {
    showDiacriticsHint,
    onIgnoreDiacritics,
    showFiltersHint = false,
    onClearFilters = undefined,
    class: className = undefined,
  }: {
    showDiacriticsHint: boolean;
    onIgnoreDiacritics: () => void;
    showFiltersHint?: boolean;
    onClearFilters?: () => void;
    class?: string;
  } = $props();

  const viewService = useViewService();
</script>

<div class={cn('text-muted-foreground', className)} role="status">
  <p>{pt($t`No entries found`, $t`No words found`, viewService.currentView)}</p>
  <!-- Only what the user can undo: each line names a setting that narrows the list, and the way out of it. -->
  {#if showDiacriticsHint}
    <p class="mt-1 text-sm">
      {$t`Diacritics must match exactly.`}
      <button type="button" class="underline hover:text-foreground" onclick={onIgnoreDiacritics}>{$t`Ignore diacritics`}</button>
    </p>
  {/if}
  {#if showFiltersHint && onClearFilters}
    <p class="mt-1 text-sm">
      {$t`Filters are on.`}
      <button type="button" class="underline hover:text-foreground" onclick={onClearFilters}>{$t`Clear filters`}</button>
    </p>
  {/if}
</div>
