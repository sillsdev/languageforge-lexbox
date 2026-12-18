import {untrack} from 'svelte';

interface DelayedIndicatorOptions {
  /** How long `active` must last before the indicator shows. */
  showDelay: number;
  /** Once shown, the indicator stays at least this long so it doesn't blink. */
  minVisible: number;
}

/** A "this is taking a while" flag: quick work never shows it, slow work shows it without flicker. */
export function useDelayedIndicator(active: () => boolean, {showDelay, minVisible}: DelayedIndicatorOptions): {readonly visible: boolean} {
  let visible = $state(false);
  let shownAt = 0;

  $effect(() => {
    if (active()) {
      if (untrack(() => visible)) return;
      const timer = setTimeout(() => {
        visible = true;
        shownAt = Date.now();
      }, showDelay);
      return () => clearTimeout(timer);
    }
    const timer = setTimeout(() => visible = false, Math.max(0, shownAt + minVisible - Date.now()));
    return () => clearTimeout(timer);
  });

  return {
    get visible() {
      return visible;
    },
  };
}
