import type {ISense} from '$lib/dotnet-types';
import type {WritingSystemService} from '$project/data';
import type {View} from '$lib/views/view-data';
import type {ReadonlyDeep} from 'type-fest';
import {gt} from 'svelte-i18n-lingui';
import {pt} from '$lib/views/view-text';
import {subscribeLanguageChange} from '$lib/i18n';

/**
 * A sense of an entry, with its number among the entry's senses (only when it has several).
 * 'deleted' when the entry is live but no longer has the sense; undefined when there's no sense id or the
 * entry is gone (a deleted entry's snapshot has no senses).
 */
export function senseInEntry<S extends {id: string}>(
  entry: {deletedAt?: string; senses?: readonly S[]} | undefined,
  senseId: string | undefined,
): {sense: S; number?: number} | 'deleted' | undefined {
  if (!senseId || !entry || entry.deletedAt) return undefined;
  const senses = entry.senses ?? [];
  const index = senses.findIndex(s => s.id === senseId);
  if (index < 0) return 'deleted';
  return {sense: senses[index], number: senses.length > 1 ? index + 1 : undefined};
}

/**
 * How a sense is named everywhere: "2 · house", just "house" for an entry's only sense, just "2" without text.
 * The dot keeps the number apart from a gloss that starts with a digit ("2 · 2SG").
 */
export function formatSenseLabel(number: number | undefined, text: string | undefined): string | undefined {
  return [number, text].filter(Boolean).join(' · ') || undefined;
}

/** {@link formatSenseLabel} with the gloss or else the definition, preferring the view's. */
export function senseLabel(
  writingSystemService: WritingSystemService,
  view: View,
  {sense, number}: {sense: ReadonlyDeep<ISense>; number?: number},
): string | undefined {
  const text = writingSystemService.viewFirstGlossOrDef(sense, view);
  return formatSenseLabel(number, text);
}

/** The {@link senseLabel} of one of the entry's senses; undefined when the entry doesn't have it. */
export function senseLabelInEntry(
  writingSystemService: WritingSystemService,
  view: View,
  entry: {deletedAt?: string; senses?: readonly ReadonlyDeep<ISense>[]},
  senseId: string | undefined,
): string | undefined {
  const found = senseInEntry(entry, senseId);
  return typeof found === 'object' ? senseLabel(writingSystemService, view, found) : undefined;
}

/** "nyumba₂ (2 · house)", or whichever part exists. */
export function linkLabel(headword: string | undefined, senseLabel: string | undefined): string | undefined {
  return headword && senseLabel ? `${headword} (${senseLabel})` : headword || senseLabel;
}

/** "Sense 2: house", numbered like the sense headers, for a dialog that adds something to the sense. */
export function senseDialogDescription(
  writingSystemService: WritingSystemService,
  view: View,
  entry: {senses: readonly ReadonlyDeep<ISense>[]},
  senseId: string | undefined,
): string | undefined {
  subscribeLanguageChange();
  const index = entry.senses.findIndex(s => s.id === senseId);
  if (index < 0) return undefined;
  const n = index + 1;
  const gloss = writingSystemService.viewFirstGlossOrDef(entry.senses[index], view);
  return gloss
    ? pt(gt`Sense ${n}: ${gloss}`, gt`Meaning ${n}: ${gloss}`, view)
    : pt(gt`Sense ${n}`, gt`Meaning ${n}`, view);
}
