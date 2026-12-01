import {watch, type Getter} from 'runed';

export class StompGuard<T> {
  private _dirty = $state(false);
  private _value: T = $state<T>()!;
  // What the parent held when the local changes began.
  private base: T;

  constructor(
    private readonly parentGetter: Getter<T>,
    private readonly parentSetter: (value: T) => void,
    /** Lets a parent change that arrives while dirty be kept, with the local changes redone on top of it. */
    private readonly rebase?: (incoming: T, local: T, base: T) => T,
  ) {
    this._value = this.base = parentGetter();
    watch(parentGetter, (newParentValue) => {
      if (!this._dirty) {
        // accept parent changes
        this._value = newParentValue;
      } else if (newParentValue !== this._value) {
        if (this.rebase) {
          this._value = this.rebase(newParentValue, this._value, this.base);
          this.base = newParentValue;
        }
        // revert parent changes, or hand back the rebased value
        parentSetter(this._value);
      }
    });
  }

  get value(): T {
    if (this._dirty) {
      return this._value;
    }
    // we could always return this._value, but this saves us a tick
    return this.parentGetter();
  }

  set value(newValue: T) {
    if (!this._dirty) this.base = this.parentGetter();
    this._dirty = true;
    this._value = newValue;
    this.parentSetter(this._value);
  }

  get isDirty(): boolean {
    return this._dirty;
  }

  commitAndUnlock(): void {
    this.assertMatchesParent();
    this._dirty = false;
  }

  private assertMatchesParent(): void {
    const parentValue = this.parentGetter();
    if (parentValue !== this._value) {
      const p = $state.snapshot(parentValue);
      const v = $state.snapshot(this._value);
      if (import.meta.env.DEV) {
        throw new Error(
          `Expected parent value to match the guard value. (${JSON.stringify(p)}) (${JSON.stringify(v)})`,
        );
      } else {
        console.error('Expected parent value to match the guard value', p, v);
        this.parentSetter(this._value); // revert to guard value
      }
    }
  }
}
