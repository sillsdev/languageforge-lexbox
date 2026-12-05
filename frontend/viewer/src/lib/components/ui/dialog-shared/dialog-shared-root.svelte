<script module lang="ts">
  /** Open dialogs, alert dialogs and drawers, in the order they opened. */
  let openLayers = $state.raw<object[]>([]);

  type DialogSharedRootStateProps = {
    /** Portal target of this layer. It moves to the end of <body> whenever the layer opens, so DOM order is open order. */
    portalHost: HTMLElement;
  };

  const dialogSharedRootContext = new Context<DialogSharedRootStateProps>('Dialog.Shared.Root');

  export function useDialogSharedRoot(): DialogSharedRootStateProps {
    return dialogSharedRootContext.get();
  }

  /** Module-level dialog count for callers outside dialog context (e.g. global hotkeys). */
  export function getOpenDialogCount(): number {
    return openLayers.length;
  }
</script>

<script lang="ts">
  import {Context, watch} from 'runed';
  import {onDestroy, type Snippet} from 'svelte';

  type Props = {
    open: boolean;
    children?: Snippet;
  };

  let {open, children}: Props = $props();

  const layer = {};
  // bits-ui portals mount when the component mounts, not when the layer opens, so without this a layer
  // that was mounted first renders below one that was mounted later, whichever opened last.
  const portalHost = document.createElement('div');
  portalHost.dataset.slot = 'layer-host';
  portalHost.style.display = 'contents';

  // pre: the host has to be in place before the opened content renders into it
  watch.pre(
    () => open,
    (curr, prev) => onOpenChange(!!prev, !!curr),
  );

  // app.css lightens the overlay of a covered layer, so that stacked overlays dim like one.
  // A closing layer keeps what it had: retargeting its overlay mid-exit makes the dim jump.
  watch.pre([() => open, () => openLayers.at(-1)], ([isOpen, top]) => {
    if (isOpen) portalHost.toggleAttribute('data-covered', top !== layer);
  });

  onDestroy(() => {
    onOpenChange(!!open, false);
    portalHost.remove();
  });

  function onOpenChange(prev: boolean, curr: boolean) {
    if (curr === prev) return;
    if (curr) {
      openLayers = [...openLayers, layer];
      document.body.append(portalHost);
    } else {
      openLayers = openLayers.filter((l) => l !== layer);
    }
  }

  dialogSharedRootContext.set({portalHost});
</script>

{@render children?.()}
