<script module lang="ts">
  /** Portal hosts of the open dialogs, alert dialogs and drawers, in the order they opened. */
  let openLayers = $state.raw<HTMLElement[]>([]);
  // The same list outside of Svelte, for the updates to read: onDestroy runs as a teardown, which sees state as it was
  // before the current flush's writes, so reading openLayers there could undo another layer opening or closing.
  let currentLayers: HTMLElement[] = [];

  function setOpenLayers(layers: HTMLElement[]) {
    currentLayers = layers;
    openLayers = layers;
  }

  /** Module-level dialog count for callers outside dialog context (e.g. global hotkeys). */
  export function getOpenDialogCount(): number {
    return openLayers.length;
  }
</script>

<script lang="ts">
  import {BitsConfig} from 'bits-ui';
  import {watch} from 'runed';
  import {onDestroy, type Snippet} from 'svelte';

  type Props = {
    open: boolean;
    /** stacked: whether another layer is open besides this one */
    children?: Snippet<[stacked: boolean]>;
  };

  let {open, children}: Props = $props();

  // bits-ui portals mount when the component mounts, not when the layer opens, so without this a layer
  // that was mounted first renders below one that was mounted later, whichever opened last.
  // The layer and what opens from inside it (popovers, selects, menus) portal into this host instead,
  // and the host moves to the end of <body> whenever the layer opens, so DOM order is open order.
  const portalHost = document.createElement('div');
  portalHost.dataset.slot = 'layer-host';
  portalHost.style.display = 'contents';

  const stacked = $derived(openLayers.some((l) => l !== portalHost));

  // pre: the host has to be in place before the opened content renders into it
  watch.pre(
    () => open,
    (curr, prev) => onOpenChange(!!prev, !!curr),
  );

  // app.css lightens the overlay of a covered layer, so that stacked overlays dim like one.
  // A closing layer keeps what it had: retargeting its overlay mid-exit makes the dim jump.
  watch.pre([() => open, () => openLayers.at(-1)], ([isOpen, top]) => {
    if (isOpen) portalHost.toggleAttribute('data-covered', top !== portalHost);
  });

  /** Whether the layer closed during the current Svelte flush, i.e. too recently to have animated out */
  let closedThisFlush = false;

  onDestroy(() => {
    // (not `open`: a teardown sees it from before the flush too)
    onOpenChange(currentLayers.includes(portalHost), false);
    // Closed and unmounted in one go (e.g. inside an {#if open}): its overlay vanishes without fading out,
    // so the layer below has to darken at once too, or the dim drops to the covered strength and fades back.
    if (closedThisFlush) {
      const below = currentLayers.at(-1);
      below?.setAttribute('data-uncover-instantly', '');
      requestAnimationFrame(() => requestAnimationFrame(() => below?.removeAttribute('data-uncover-instantly')));
    }
    portalHost.remove();
  });

  function onOpenChange(prev: boolean, curr: boolean) {
    if (curr === prev) return;
    if (curr) {
      setOpenLayers([...currentLayers, portalHost]);
      document.body.append(portalHost);
    } else {
      setOpenLayers(currentLayers.filter((l) => l !== portalHost));
      closedThisFlush = true;
      queueMicrotask(() => (closedThisFlush = false));
    }
  }
</script>

<BitsConfig defaultPortalTo={portalHost}>
  {@render children?.(stacked)}
</BitsConfig>
