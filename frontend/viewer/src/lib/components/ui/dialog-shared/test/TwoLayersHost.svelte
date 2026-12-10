<script lang="ts">
  import DialogSharedRoot, {getOpenDialogCount} from '../dialog-shared-root.svelte';

  let {layers}: {layers: {firstOpen: boolean; showSecond: boolean}} = $props();

  export function openLayerCount(): number {
    return getOpenDialogCount();
  }
</script>

<DialogSharedRoot open={layers.firstOpen} />
{#if layers.showSecond}
  <DialogSharedRoot open={true} />
{/if}
