<script lang="ts">
  import {IsMobile} from '$lib/hooks/is-mobile.svelte';
  import {useBackHandler} from '$lib/utils/back-handler.svelte';
  import {watch} from 'runed';
  import {tick} from 'svelte';
  import {Drawer as DrawerPrimitive} from 'vaul-svelte';
  import DialogSharedRoot from '../dialog-shared/dialog-shared-root.svelte';

  let {
    shouldScaleBackground = true,
    open = $bindable(false),
    activeSnapPoint = $bindable(null),
    disableBackHandler = false,
    ...restProps
  }: DrawerPrimitive.RootProps & {
    disableBackHandler?: boolean;
  } = $props();

  const snapPoints = $derived(restProps.snapPoints);

  useBackHandler({
    addToStack: () => open && IsMobile.value && !disableBackHandler,
    onBack: () => (open = false),
    key: 'drawer',
  });

  // Workaround for vaul-svelte + Svelte 5: bind:activeSnapPoint is ignored on open
  // (drawer lands on snapPoints[0] until interaction). Re-apply after mount/tick.
  // https://github.com/huntabyte/vaul-svelte/issues/129
  watch(
    () => open,
    (isOpen) => {
      if (!isOpen || !snapPoints?.length || activeSnapPoint == null) return;
      const target = activeSnapPoint;
      void tick().then(async () => {
        activeSnapPoint = null;
        await tick();
        if (open) activeSnapPoint = target;
      });
    },
  );
</script>

<DialogSharedRoot {open}>
  {#snippet children(stacked)}
    <!-- nested: vaul puts back the body style it found when it opened, 500ms after it closes. Over another layer that is
      the other layer's scroll lock, which would then outlive both and leave the page dead. -->
    <DrawerPrimitive.Root {shouldScaleBackground} nested={stacked} bind:open bind:activeSnapPoint {...restProps} />
  {/snippet}
</DialogSharedRoot>
