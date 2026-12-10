<script lang="ts">
  import {Dialog as SheetPrimitive} from 'bits-ui';
  import DialogSharedRoot from '../dialog-shared/dialog-shared-root.svelte';

  let {open = $bindable(false), ...restProps}: SheetPrimitive.RootProps = $props();
</script>

<DialogSharedRoot {open}>
  <SheetPrimitive.Root bind:open {...restProps} />
</DialogSharedRoot>
