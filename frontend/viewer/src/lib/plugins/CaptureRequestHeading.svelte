<script lang="ts">
  import {t} from 'svelte-i18n-lingui';

  interface Props {
    pluginName: string;
    /** Supplied by the plugin, so shown as plain text and never in the dialog's title. */
    label?: string;
  }

  const {pluginName, label}: Props = $props();
</script>

<div class="space-y-1">
  {#if label}
    <p class="text-lg font-semibold break-words line-clamp-3" dir="auto" data-testid="capture-label">{label}</p>
  {/if}
  <p class="text-sm text-muted-foreground">{$t`Requested by ${pluginName}`}</p>
</div>
