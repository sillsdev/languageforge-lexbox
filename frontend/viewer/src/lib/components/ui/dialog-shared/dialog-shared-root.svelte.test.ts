import {flushSync, mount, unmount} from 'svelte';
import {afterEach, describe, expect, it} from 'vitest';
import TwoLayersHost from './test/TwoLayersHost.svelte';

// A layer that unmounts while open leaves the stack in a teardown, which reads state as it was before the
// flush's writes. An earlier layer opening or closing in the same flush must not be undone by it.
describe('DialogSharedRoot layer stack', () => {
  let app: ReturnType<typeof mount> | undefined;

  afterEach(async () => {
    if (app) await unmount(app);
    app = undefined;
    document.body.innerHTML = '';
  });

  function mountLayers(layers: {firstOpen: boolean; showSecond: boolean}) {
    const target = document.createElement('div');
    document.body.append(target);
    app = mount(TwoLayersHost, {target, props: {layers}});
    flushSync();
  }

  function openLayerCount() {
    return (app as {openLayerCount: () => number}).openLayerCount();
  }

  it('is empty after one layer closes while a later one unmounts open, in the same flush', () => {
    const layers = $state({firstOpen: true, showSecond: true});
    mountLayers(layers);
    expect(openLayerCount()).toBe(2);

    layers.firstOpen = false;
    layers.showSecond = false;
    flushSync();
    expect(openLayerCount()).toBe(0);
  });

  it('keeps a layer that opens while a later one unmounts open, in the same flush, uncovered', () => {
    const layers = $state({firstOpen: false, showSecond: true});
    mountLayers(layers);
    expect(openLayerCount()).toBe(1);

    layers.firstOpen = true;
    layers.showSecond = false;
    flushSync();
    expect(openLayerCount()).toBe(1);
    const hosts = document.querySelectorAll('[data-slot=layer-host]');
    expect(hosts).toHaveLength(1);
    expect(hosts[0].hasAttribute('data-covered')).toBe(false);
  });
});
