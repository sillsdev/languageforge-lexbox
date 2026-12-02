const USER_SCROLL_INPUT_EVENTS = ['wheel', 'touchstart', 'pointerdown', 'keydown'] as const;

/**
 * Tells the user's scrolls apart from ours. A scroll event doesn't say who caused it, and virtua also
 * scrolls on its own when rows get measured, so a scroll only counts as the user's
 * when input that can scroll came before it.
 */
export class ScrollOrigin {
  #userIntent = false;
  #userInputCount = 0;
  #ownScrollPending = false;

  listenForUserInput(elem: HTMLElement): () => void {
    const onInput = () => {
      this.#userIntent = true;
      this.#userInputCount++;
    };
    for (const event of USER_SCROLL_INPUT_EVENTS) elem.addEventListener(event, onInput, {passive: true});
    return () => {
      for (const event of USER_SCROLL_INPUT_EVENTS) elem.removeEventListener(event, onInput);
    };
  }

  /** Compare before and after an await: if it changed, the user acted meanwhile and an automatic scroll should back off. */
  get userInputCount(): number {
    return this.#userInputCount;
  }

  get scrollInProgress(): boolean {
    return this.#userIntent || this.#ownScrollPending;
  }

  /** For input that turned out not to be a scroll, e.g. the click that selected an entry. */
  discardUserIntent(): void {
    this.#userIntent = false;
  }

  /** Only call when the offset will really change: without a scroll there is no scroll end to clear this. */
  ownScrollStarted(): void {
    this.#userIntent = false;
    this.#ownScrollPending = true;
  }

  /** Returns whether the scroll that just ended was the user's. */
  scrollEnded(): boolean {
    this.#ownScrollPending = false;
    const byUser = this.#userIntent;
    this.#userIntent = false;
    return byUser;
  }
}
