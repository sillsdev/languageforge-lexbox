import {afterEach, beforeEach, describe, expect, it} from 'vitest';

import {StompGuard} from './stomp-guard.svelte';
import {tick} from 'svelte';
import {watch} from 'runed';

describe('StompGuard', () => {
  let stompGuard: StompGuard<number>;
  let parentValue = $state(42);
  let cleanup: () => void;

  beforeEach(() => {
    cleanup = $effect.root(() => {
      stompGuard = new StompGuard(
        () => parentValue,
        (value) => (parentValue = value),
      );
    });
  });

  afterEach(() => {
    cleanup();
  });

  it('initializes with the parent value', () => {
    expect(stompGuard.value).toBe(parentValue);
  });

  it('accepts parent values when not dirty', () => {
    parentValue = 100; // parent change
    expect(stompGuard.value).toBe(100); // was accepted
  });

  it('pushs changes to parent', () => {
    stompGuard.value = 100; // make dirty
    expect(stompGuard.value).toBe(100);
    expect(parentValue).toBe(100); // parent was updated
  });

  it('ignores parent values when dirty', () => {
    stompGuard.value = 100; // make dirty
    expect(stompGuard.value).toBe(100);
    parentValue = 200; // parent change
    expect(stompGuard.value).toBe(100); // was ignored
  });

  it('reverts new parent values when ignored', async () => {
    stompGuard.value = 100; // make dirty
    parentValue = 200; // parent change
    expect(stompGuard.value).toBe(100); // was ignored
    await tick();
    expect(parentValue).toBe(100); // parent was reverted
  });

  it('starts accepting parent changes again after a flush', () => {
    stompGuard.value = 100; // make dirty
    stompGuard.commitAndUnlock();
    parentValue = 200; // parent change
    expect(stompGuard.value).toBe(200); // was accepted
  });

  it("does NOT guard against stomping deep changes, because StompGuard can't detect them", async () => {
    let parentObjValue = $state({value: 42});
    let objStompGuard: StompGuard<{value: number}>;
    const cleanup = $effect.root(() => {
      objStompGuard = new StompGuard(
        () => parentObjValue,
        (value) => (parentObjValue = value),
      );
    });
    objStompGuard!.value.value = 100; // deep change from child
    expect(objStompGuard!.value.value).toBe(100);
    await tick();
    // svelte-ignore state_referenced_locally -- mutating the proxy in place is the point of this test
    parentObjValue.value = 200; // parent change
    expect(objStompGuard!.value.value).toBe(200); // stomped the deep change
    cleanup();
  });

  it('redoes the local changes on top of each parent change when given a rebase', async () => {
    let parentList = $state.raw([1, 2]);
    function parent() {
      return parentList;
    }
    let listGuard: StompGuard<number[]>;
    const cleanup = $effect.root(() => {
      listGuard = new StompGuard(
        parent,
        (value) => (parentList = value),
        (incoming, local, base) => [
          ...incoming.filter((n) => local.includes(n) || !base.includes(n)),
          ...local.filter((n) => !base.includes(n)),
        ],
      );
    });
    listGuard!.value = [2, 3]; // removed 1, added 3
    parentList = [1, 2, 4]; // parent added 4
    await tick();
    expect(parent()).toEqual([2, 4, 3]);
    expect(listGuard!.value).toEqual([2, 4, 3]);

    parentList = [1, 2, 4, 5]; // parent, still without the local changes, added 5
    await tick();
    expect(parent()).toEqual([2, 4, 5, 3]);
    listGuard!.commitAndUnlock();
    cleanup();
  });

  it('keeps subscribers up to date when it becomes dirty', async () => {
    const parentValue = $state(42);
    let stompGuard: StompGuard<number>;
    let derivedValue: number | undefined = undefined;
    const cleanup = $effect.root(() => {
      stompGuard = new StompGuard(
        () => parentValue,
        /* no-op to ensure subscribers are actually using the guarded value */
        (_value) => {},
      );
      watch(
        () => stompGuard.value,
        (newValue) => {
          derivedValue = newValue;
        },
      );
    });
    await tick(); // let effects run
    expect(derivedValue).toBe(42); // Ensure the derived value is subscribed

    stompGuard!.value = 100; // make dirty/update
    await tick();
    expect(derivedValue).toBe(100); // derived value is listening to the guard value
    cleanup();
  });
});
