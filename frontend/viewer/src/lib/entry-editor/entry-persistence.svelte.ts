import {type Props} from './object-editors/EntryEditor.svelte';
import {useMiniLcmApi} from '$lib/services/service-provider';
import {useSaveHandler} from '$lib/services/save-event-service.svelte';
import {type Getter, watch} from 'runed';
import type {IEntry, IExampleSentence, ISense} from '$lib/dotnet-types';
import type {ReadonlyDeep, WritableDeep} from 'type-fest';

export function copy<T>(value: T): WritableDeep<T> {
  return JSON.parse(JSON.stringify(value)) as WritableDeep<T>;
}

export class EntryPersistence {
  api = useMiniLcmApi();
  saveHandler = useSaveHandler();
  initialEntry: ReadonlyDeep<IEntry> | undefined = undefined;
  // Saves diff against initialEntry, which only moves on when a save returns, so they run one at a time.
  private lastSave: Promise<unknown> = Promise.resolve();
  constructor(private entryGetter: Getter<ReadonlyDeep<IEntry> | undefined | null>, private onUpdated: () => void = () => { }) {
    watch(entryGetter, (entry) => {
      this.updateInitialEntry(entry);
    });
  }

  get entryEditorProps(): Partial<Props> {
    return {
      onchange: async (changed: { entry: IEntry }) => {
        await this.updateEntry(changed.entry);
      },
      ondelete: async (e: { entry: IEntry, example?: IExampleSentence, sense?: ISense }) => {
        if (e.example !== undefined && e.sense !== undefined) {
          await this.saveHandler.handleSave(() => this.api.deleteExampleSentence(e.entry.id, e.sense!.id, e.example!.id));
        } else if (e.sense !== undefined) {
          await this.saveHandler.handleSave(() => this.api.deleteSense(e.entry.id, e.sense!.id));
        } else {
          await this.saveHandler.handleSave(() => this.api.deleteEntry(e.entry.id));
          this.onUpdated();
          return;
        }
        //it's ok to use entry getter here because it's probably already been updated before this was called
        this.updateInitialEntry(this.entryGetter());
      }
    };
  }

  private queue<T>(save: () => Promise<T>): Promise<T> {
    const result = this.lastSave.then(save);
    this.lastSave = result.catch(() => undefined);
    return result;
  }

  public updateEntry(entry: IEntry): Promise<IEntry> {
    if (this.initialEntry === undefined) throw new Error('Not sure what to compare against');
    if (this.initialEntry.id != entry.id) throw new Error('Entry id mismatch');
    const callBase = this.initialEntry;
    const snapshot = $state.snapshot(entry);
    return this.queue(async () => {
      // The view may have moved to another entry while earlier saves ran.
      const base = this.initialEntry?.id === entry.id ? this.initialEntry : callBase;
      const updatedEntry = await this.saveHandler.handleSave(() => this.api.updateEntry(base as IEntry, snapshot));
      this.onUpdated();

      // update with the version from the server or else we might get unsaved changes in initialEntry
      this.updateInitialEntryIfIdMatches(updatedEntry);

      return updatedEntry;
    });
  }

  public updateSense(sense: ISense): Promise<ISense> {
    const snapshot = $state.snapshot(sense);
    return this.queue(() => this.saveSense(snapshot));
  }

  private async saveSense(sense: ISense): Promise<ISense> {
    if (this.initialEntry === undefined) throw new Error('Not sure what to compare against');
    const initialSense = this.initialEntry.senses.find(s => s.id === sense.id);
    let updatedSense: ISense;
    const entry: IEntry = copy(this.initialEntry);
    if (initialSense) {
      updatedSense = await this.saveHandler.handleSave(() => this.api.updateSense(sense.entryId, initialSense as ISense, $state.snapshot(sense)));
      entry.senses = entry.senses.map(s => s.id === sense.id ? updatedSense : s);
    } else {
      updatedSense = await this.saveHandler.handleSave(() => this.api.createSense(sense.entryId, $state.snapshot(sense)));
      entry.senses.push(updatedSense);
    }
    this.updateInitialEntryIfIdMatches(entry);
    return updatedSense;
  }

  public updateExample(example: IExampleSentence): Promise<IExampleSentence> {
    const snapshot = $state.snapshot(example);
    return this.queue(() => this.saveExample(snapshot));
  }

  private async saveExample(example: IExampleSentence): Promise<IExampleSentence> {
    if (this.initialEntry === undefined) throw new Error('Not sure what to compare against');
    const entry: IEntry = copy(this.initialEntry);
    const sense = entry.senses.find(s => s.id === example.senseId);
    if (!sense) throw new Error(`Sense ${example.senseId} not found`);
    const initialExample = sense.exampleSentences.find(e => e.id === example.id);
    let updatedExample: IExampleSentence;
    if (initialExample) {
      updatedExample = await this.saveHandler.handleSave(() => this.api.updateExampleSentence(sense.entryId, sense.id, initialExample, $state.snapshot(example)));
      sense.exampleSentences = sense.exampleSentences.map(e => e.id === example.id ? updatedExample : e);
    } else {
      updatedExample = await this.saveHandler.handleSave(() => this.api.createExampleSentence(sense.entryId, example.senseId, $state.snapshot(example)));
      sense.exampleSentences.push(updatedExample);
    }
    this.updateInitialEntryIfIdMatches(entry);
    return updatedExample;
  }

  // The user/view may have switched to a different "initial entry" while we were saving
  // in which case we should NOT update the initial entry with the result of this save
  private updateInitialEntryIfIdMatches(entry: IEntry): void {
    if (this.initialEntry?.id === entry.id) {
      this.updateInitialEntry(entry);
    }
  }

  private updateInitialEntry(entry: ReadonlyDeep<IEntry> | undefined | null): void {
    if (!entry) this.initialEntry = undefined;
    // no need to copy if it's immutable
    // (Object.isFrozen only guarantees the top level is frozen, but the caller's freeze indicates a promise not to mutate nested properties.)
    else this.initialEntry = Object.isFrozen(entry) ? entry : copy(entry);
  }
}
