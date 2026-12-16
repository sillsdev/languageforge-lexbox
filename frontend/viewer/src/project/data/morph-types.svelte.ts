import type {MorphTypeKind, IMorphType, IMorphTypeWithEntryCount} from '$lib/dotnet-types';
import type {ReadonlyDeep} from 'type-fest';
import type {WritingSystemService} from './writing-system-service.svelte';

import {type ProjectContext, useProjectContext} from '$project/project-context.svelte';
import {type ResourceReturn} from 'runed';

export function morphTypeLabel(morphType: ReadonlyDeep<Pick<IMorphType, 'name' | 'kind'>>, writingSystemService: WritingSystemService): string {
  return writingSystemService.pickBestAlternative(morphType.name, 'analysis') || morphType.kind;
}

const morphTypesSymbol = Symbol.for('fw-lite-morph-types');
export function useMorphTypesService(): MorphTypesService {
  const projectContext = useProjectContext();
  return projectContext.getOrAdd(morphTypesSymbol, () => {
    return new MorphTypesService(projectContext);
  });
}

export class MorphTypesService {
  constructor(projectContext: ProjectContext) {
    this.#morphTypesResource = projectContext.apiResource([], api => api.getMorphTypes());
  }

  #morphTypesResource: ResourceReturn<IMorphTypeWithEntryCount[], unknown, true>;

  current: IMorphType[] = $derived.by(() => {
    return this.#morphTypesResource.current.map(({morphType}) => morphType);
  });

  /** Entries of each morph type, over the whole project, as of the last fetch. */
  entryCounts = $derived.by(() => {
    const result: Partial<Record<MorphTypeKind, number>> = {};
    this.#morphTypesResource.current.forEach(({morphType, entryCount}) => {
      result[morphType.kind] = entryCount;
    });
    return result;
  });

  entryCount(kind: MorphTypeKind): number {
    return this.entryCounts[kind] ?? 0;
  }

  /** Set when the last fetch failed; `current` then keeps the previous list. */
  get error(): Error | undefined {
    return this.#morphTypesResource.error;
  }

  async refetch() {
    await this.#morphTypesResource.refetch();
    return this.current;
  }

  prefixes = $derived.by(() => {
    const result: Partial<{[kind in MorphTypeKind]: string|undefined}> = {};
    this.current.forEach(morphType => {
      result[morphType.kind] = morphType.prefix;
    });
    return result;
  });

  suffixes = $derived.by(() => {
    const result: Partial<{[kind in MorphTypeKind]: string|undefined}> = {};
    this.current.forEach(morphType => {
      result[morphType.kind] = morphType.postfix;
    });
    return result;
  });

  byKind(kind: MorphTypeKind): IMorphType | undefined {
    return this.current.find(morphType => morphType.kind === kind);
  }

  getPrefix(kind: MorphTypeKind): string|undefined {
    return this.prefixes[kind];
  }

  getSuffix(kind: MorphTypeKind): string|undefined {
    return this.suffixes[kind];
  }

  decorate(headword: string | undefined, kind: MorphTypeKind): string|undefined {
    if (!headword) return headword;
    const prefix = this.getPrefix(kind) ?? '';
    const suffix = this.getSuffix(kind) ?? '';
    return `${prefix}${headword}${suffix}`;
  }
}
