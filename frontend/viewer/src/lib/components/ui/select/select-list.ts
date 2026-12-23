/** From this many options a select gets a filter box and, on phones, a drawer instead of a popover */
export const LONG_LIST = 10;

/** Row height shared by every select and multi-select option */
export const OPTION_ROW = 'min-h-12 md:min-h-9';

/** Marks the trigger of an open select; focus is in the list by then, so the focus ring is gone */
export const OPEN_TRIGGER = 'aria-expanded:border-primary aria-expanded:ring-[3px] aria-expanded:ring-primary/20';

/** Tints the trigger of an open multi-select, whose list stays open after a pick */
export const OPEN_MULTI_TRIGGER =
  'aria-expanded:bg-primary/10 aria-expanded:hover:bg-primary/20 dark:aria-expanded:bg-primary/15 dark:aria-expanded:hover:bg-primary/25';

/** The chevron of an open select points up, as it does on the app's other expandable triggers */
export const OPEN_CHEVRON = 'transition-transform motion-reduce:transition-none';

/** Plain primary fails 4.5:1 as text on the tinted trigger in several themes, so it's pushed away from the background */
export const DONE_LABEL =
  'items-center gap-0.5 font-semibold text-[color-mix(in_oklab,var(--primary)_70%,black)] dark:text-[color-mix(in_oklab,var(--primary)_70%,white)] group-hover:underline';

/**
 * Short lists have no filter input, so focus goes to the listbox itself, and screen readers need
 * aria-activedescendant there to announce the option bits-ui highlights (it only sets it on the input).
 */
export function trackActiveDescendant(list: HTMLElement): () => void {
  function update() {
    const id = list.querySelector('[role="option"][aria-selected="true"]')?.id;
    if (id) list.setAttribute('aria-activedescendant', id);
    else list.removeAttribute('aria-activedescendant');
  }
  const observer = new MutationObserver(update);
  observer.observe(list, {subtree: true, childList: true, attributes: true, attributeFilter: ['aria-selected']});
  update();
  return () => observer.disconnect();
}

/**
 * Moves focus between the filter input and its clear button on Tab, before Tab leaves the list.
 * Done by hand because Safari skips buttons on Tab unless full keyboard access is on.
 */
export function tabWithinFilter(e: KeyboardEvent): boolean {
  const wrapper = (e.target as Element).closest('[data-slot="command-input-wrapper"]');
  if (!wrapper) return false;
  const focusables = [...wrapper.querySelectorAll<HTMLElement>('input, button')];
  const next = focusables[focusables.indexOf(e.target as HTMLElement) + (e.shiftKey ? -1 : 1)];
  if (!next) return false;
  e.preventDefault();
  e.stopPropagation();
  next.focus();
  return true;
}
