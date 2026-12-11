import papi, { logger } from '@papi/backend';
import type {
  EntryQueryField,
  EntryQueryMatch,
  IEntry,
  IEntryFieldFilter,
  IEntryQuery,
  IProjectModel,
  ISense,
  IWritingSystems,
  LexiconRef,
  PartialEntry,
} from 'lexicon';
import type {
  ILexboxServer,
  IServerStatus,
  LoginResult as GeneratedLoginResult,
} from '@dotnet-types';
import { getErrorMessage } from 'platform-bible-utils';
import { GridifyConditionalOperator } from '../types/enums';
import { HttpStatusError } from './http-status-error';

// Local aliases for the FW Lite backend's generated API types (type-only via @dotnet-types).
export type LexboxServer = ILexboxServer;
export type AuthServerStatus = IServerStatus;

/** The generated `LoginResult` enum as a string union, which keeps the import type-only. */
export type LoginResult = `${GeneratedLoginResult}`;

/**
 * Outcome of downloading a remote project. The REST route flattens the backend's
 * DownloadProjectByCodeResult to HTTP status codes, so we map those back to a union here rather
 * than reusing the generated enum. 'NotFound'/'Forbidden' can't happen for a project we just
 * listed, but a project's access can change between listing and download, so they're handled.
 */
export type DownloadResult = 'Success' | 'AlreadyDownloaded' | 'Forbidden' | 'NotFound' | 'Error';

/**
 * Downloading a remote lexicon and selecting it for the project. `success` is true only when both
 * the download and the selection completed. `error` carries the backend's reason when a failure
 * sent one; `cancelled` means the user dismissed the project prompt.
 */
export interface DownloadAndSelectResult {
  result: DownloadResult;
  success: boolean;
  cancelled?: boolean;
  error?: string;
}

/**
 * The local lexicon list plus how it was language-filtered (see `getProjectsMatchingLanguage`).
 * `project` is the Paratext project the requesting web view is bound to; undefined when it has none
 * (or its project no longer exists), in which case the list is unfiltered.
 */
export interface LocalLexiconsResult extends LocalLexiconsMatch {
  project?: LexiconPickerProjectInfo;
}

export interface LocalLexiconsMatch {
  projects: IProjectModel[];
  filtered: boolean;
  noMatch: boolean;
}

/** The Paratext project settings the lexicon picker shows and filters by. */
export interface LexiconPickerProjectInfo {
  id: string;
  name?: string;
  lexiconCode?: string;
  langTag?: string;
}

/** Throws if urlComponent is empty; otherwise, returns it encoded. */
function sanitizeUrlComponent(urlComponent?: string): string {
  if (!urlComponent) throw new Error(`Empty URL component`);
  return encodeURIComponent(urlComponent);
}

/** Throws if urlComponent is empty or has any special URL characters it; otherwise, returns it. */
function validateUrlComponent(urlComponent?: string): string {
  const sanitizedComponent = sanitizeUrlComponent(urlComponent);
  if (urlComponent !== sanitizedComponent) throw new Error(`Invalid URL component`);
  return urlComponent;
}

/** Each field's Gridify name and the kind of writing system its values are in. */
const gridifyFields: Record<EntryQueryField, { name: string; wsKind: keyof IWritingSystems }> = {
  lexemeForm: { name: 'LexemeForm', wsKind: 'vernacular' },
  citationForm: { name: 'CitationForm', wsKind: 'vernacular' },
  gloss: { name: 'Senses.Gloss', wsKind: 'analysis' },
  definition: { name: 'Senses.Definition', wsKind: 'analysis' },
};

/** The last character of FW Lite's text operators, which compare like its search does. */
const textMatchSymbols: Record<EntryQueryMatch, string> = {
  contains: '*',
  exact: '=',
  startsWith: '^',
  endsWith: '$',
};

/**
 * FW Lite's text operator for the match: `#`, then `d` to ignore diacritics and `i` to ignore case,
 * then the match symbol. Gridify's own operators ignore only ASCII case in Harmony lexicons and
 * never ignore diacritics.
 */
function textMatchOperator(match: EntryQueryMatch, matchCase = false, matchDiacritics = false) {
  return `#${matchDiacritics ? '' : 'd'}${matchCase ? '' : 'i'}${textMatchSymbols[match]}`;
}

/**
 * Escapes what Gridify would read as syntax in a filter value: `( ) , | \`, any `/i`, and the first
 * character. Gridify reads a leading `*`, `^`, `=`, `#`, or the like as part of the operator, and
 * drops leading whitespace. A backslash makes any character literal.
 */
function escapeGridifyValue(value: string): string {
  const escaped = value.replace(/[(),|\\]|\/i/g, '\\$&');
  return escaped === '' || escaped.startsWith('\\') ? escaped : `\\${escaped}`;
}

/** Writing system ids by kind, without audio ones, whose values are media references, not text. */
function textWritingSystemIds(
  writingSystems: IWritingSystems,
): Record<keyof IWritingSystems, string[]> {
  const ids = (list: IWritingSystems[keyof IWritingSystems]): string[] =>
    list.filter((ws) => !ws.isAudio).map((ws) => ws.wsId);
  return { analysis: ids(writingSystems.analysis), vernacular: ids(writingSystems.vernacular) };
}

/**
 * Backend error bodies are JSON: either a bare string or a `ProblemDetails` object with a `detail`
 * field. Unwrap either shape to plain text so it doesn't reach the user still wrapped in
 * JSON-string quotes; anything else, including invalid JSON, is returned as-is.
 */
function extractErrorMessage(body: string): string {
  if (!body) return body;
  try {
    const parsed: unknown = JSON.parse(body);
    if (typeof parsed === 'string') return parsed;
    if (
      parsed &&
      typeof parsed === 'object' &&
      'detail' in parsed &&
      typeof parsed.detail === 'string'
    ) {
      return parsed.detail;
    }
  } catch {
    // Not JSON — fall through and use the raw text.
  }
  return body;
}

async function fetchUrl(input: string, init?: RequestInit): Promise<unknown> {
  logger.info(`About to fetch: ${input}`);
  if (init) {
    logger.info(JSON.stringify(init));
  }
  const results = await papi.fetch(input, init);
  if (!results.ok) {
    const errorBody = await results.text();
    throw new HttpStatusError(
      results.status,
      extractErrorMessage(errorBody) || `Failed to fetch: ${results.status} ${results.statusText}`,
    );
  }
  const text = await results.text();
  // eslint-disable-next-line no-type-assertion/no-type-assertion
  return text ? (JSON.parse(text) as unknown) : undefined;
}

export class FwLiteApi {
  // Shared across all instances (EntryService, main) — all talk to the same backend process.
  private static readonly projectTypeByCode = new Map<string, 'FwData' | 'Harmony'>();

  private readonly baseUrl: string;

  /**
   * The lexicon this instance is bound to, standing in wherever a method is called without one. Set
   * once at construction, so a caller already in flight cannot have the lexicon changed under it.
   */
  private readonly lexiconCode?: string;

  constructor(baseUrl: string, lexiconCode?: string) {
    this.baseUrl = baseUrl;
    this.lexiconCode = lexiconCode;
  }

  async deleteEntry(id: string, lexiconCode?: string): Promise<void> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/entry/${sanitizeUrlComponent(id)}`;
    await this.fetchPath(path, 'DELETE');
  }

  async doesProjectMatchLangTag(code: string, langTag: string): Promise<boolean> {
    const tag = langTag.trim().toLocaleLowerCase().split('-')[0];
    if (!code || !tag) return false;
    const writingSystems = await this.getWritingSystems(code);
    const vernLangTags = writingSystems.vernacular.map((ws) => ws.wsId.toLocaleLowerCase());
    return vernLangTags.some((v) => v === tag || v.startsWith(`${tag}-`));
  }

  /* eslint-disable no-type-assertion/no-type-assertion */

  /** Resolves empty when the field filter has no writing system to search. */
  async getEntries(
    {
      fieldFilter,
      semanticDomain,
      surfaceForm,
    }: Pick<IEntryQuery, 'fieldFilter' | 'semanticDomain' | 'surfaceForm'>,
    lexiconCode?: string,
  ): Promise<IEntry[]> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const filters: string[] = [];
    if (semanticDomain) {
      filters.push(
        `senses.semanticDomains.code${GridifyConditionalOperator.Equal}${escapeGridifyValue(semanticDomain)}`,
      );
    }
    if (fieldFilter) {
      const filter = await this.buildFieldFilter(fieldFilter, lexiconCode);
      if (!filter) return [];
      filters.push(filter);
    }
    const params = new URLSearchParams();
    if (surfaceForm) params.append('search', surfaceForm);
    if (filters.length) params.append('gridifyFilter', filters.join(','));
    const query = params.toString();
    const path = `mini-lcm/${type}/${code}/entries${query ? `?${query}` : ''}`;
    return (await this.fetchPath(path)) as IEntry[];
  }

  async getEntry(id: string, lexiconCode?: string): Promise<IEntry> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/entry/${sanitizeUrlComponent(id)}`;
    return (await this.fetchPath(path)) as IEntry;
  }

  async getSense(id: string, lexiconCode?: string): Promise<ISense> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/sense/${sanitizeUrlComponent(id)}`;
    return (await this.fetchPath(path)) as ISense;
  }

  async getProjects(): Promise<IProjectModel[]> {
    const projects = (await this.fetchPath('localProjects')) as IProjectModel[];
    projects.forEach((p) => FwLiteApi.projectTypeByCode.set(p.code, p.crdt ? 'Harmony' : 'FwData'));
    return projects;
  }

  /**
   * Local projects filtered to `langTag`. `filtered` = a real subset came back; `noMatch` = a
   * language was given but nothing matched (so all are returned). `keepCodes` are kept regardless
   * of language (the current lexicon + any applied this session) so a just-replaced one doesn't
   * vanish.
   */
  async getProjectsMatchingLanguage(
    langTag?: string,
    keepCodes?: string[],
  ): Promise<LocalLexiconsMatch> {
    const projects = await this.getProjects();
    if (!langTag?.trim()) return { projects, filtered: false, noMatch: false };

    // Promise.allSettled so one project's failed check (e.g. a broken/deleted project) only
    // drops that project from consideration.
    const results = await Promise.allSettled(
      projects.map(async (p) =>
        (await this.doesProjectMatchLangTag(p.code, langTag)) ? p : undefined,
      ),
    );
    results.forEach((result, i) => {
      if (result.status === 'rejected') {
        logger.warn(
          `Could not check language match for project '${projects[i].code}':`,
          getErrorMessage(result.reason),
        );
      }
    });
    const matches = results
      .filter(
        (result): result is PromiseFulfilledResult<IProjectModel | undefined> =>
          result.status === 'fulfilled',
      )
      .map((result) => result.value)
      .filter((p): p is IProjectModel => Boolean(p));
    if (!matches.length) return { projects, filtered: false, noMatch: true };

    // Retain the kept lexicons regardless of language, keeping original order and no duplicate.
    const keep = new Set(matches.map((p) => p.code));
    keepCodes?.forEach((c) => keep.add(c));
    const kept = projects.filter((p) => keep.has(p.code));
    if (kept.length === projects.length) return { projects, filtered: false, noMatch: false };
    return { projects: kept, filtered: true, noMatch: false };
  }

  async getWritingSystems(lexiconCode?: string): Promise<IWritingSystems> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/writing-systems`;
    const { vernacular, analysis } = (await this.fetchPath(path)) as IWritingSystems;
    // writing systems hidden in FieldWorks are hidden here too
    return {
      vernacular: vernacular.filter((ws) => !ws.isDisabled),
      analysis: analysis.filter((ws) => !ws.isDisabled),
    };
  }

  async postNewEntry(entry: PartialEntry, lexiconCode?: string): Promise<IEntry> {
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/entry`;
    return (await this.fetchPath(path, 'POST', entry)) as IEntry;
  }

  /**
   * Saves `after` over `before`, which must be the entry as last read: the backend applies only the
   * differences between the two, so edits made by others since are kept.
   */
  async updateEntry(before: IEntry, after: IEntry, lexiconCode?: string): Promise<IEntry> {
    if (before.id !== after.id) throw new Error('Cannot update an entry into a different entry');
    const { code, type } = await this.checkLexiconCode(lexiconCode);
    const path = `mini-lcm/${type}/${code}/entry/${sanitizeUrlComponent(after.id)}`;
    return (await this.fetchPath(path, 'PUT', { before, after })) as IEntry;
  }

  async getAuthServers(): Promise<AuthServerStatus[]> {
    return (await this.fetchPath('auth/servers')) as AuthServerStatus[];
  }

  /**
   * Remote (Lexbox server) projects the signed-in user can download, across all configured servers,
   * flattened into one list (each carries its own `server`; signed-out servers return nothing).
   * Filtered to CRDT projects — the `crdt` flag is the backend's "has Harmony commits" signal.
   */
  async getRemoteProjects(): Promise<IProjectModel[]> {
    const byServer = (await this.fetchPath('remoteProjects')) as Record<string, IProjectModel[]>;
    return Object.values(byServer)
      .flat()
      .filter((p) => p.crdt);
  }

  /**
   * Downloads a remote CRDT project; its promise resolves only once the initial sync completes (can
   * take minutes).
   */
  async downloadProject(
    authority: string,
    code: string,
    signal?: AbortSignal,
  ): Promise<{ result: DownloadResult; error?: string }> {
    const path = `download/crdt/${sanitizeUrlComponent(authority)}/${sanitizeUrlComponent(code)}`;
    const response = await papi.fetch(this.getUrl(path), { method: 'POST', signal });
    switch (response.status) {
      case 200:
        FwLiteApi.projectTypeByCode.set(code, 'Harmony');
        return { result: 'Success' };
      case 204:
        return { result: 'AlreadyDownloaded' };
      case 403:
        return { result: 'Forbidden' };
      case 404:
        return { result: 'NotFound' };
      default: {
        // Surface the backend's own reason when it sends one (e.g. a sync failure); some errors are
        // a bare status with no body, so callers fall back to a generic message when it's empty.
        const error = extractErrorMessage(await response.text().catch(() => '')).trim();
        return { result: 'Error', error: error || undefined };
      }
    }
  }

  /** Deletes a local CRDT project (downloaded or local-only). */
  async deleteProject(code: string): Promise<void> {
    await this.fetchPath(`crdt/${sanitizeUrlComponent(code)}`, 'DELETE');
    FwLiteApi.projectTypeByCode.delete(code);
  }

  /**
   * Triggers a system-browser sign-in. Doesn't resolve until the user finishes in their browser,
   * cancels, or MSAL gives up. Pass `signal` to abort an abandoned sign-in, which the backend
   * otherwise leaves pending indefinitely.
   */
  async login(authority: string, signal?: AbortSignal): Promise<LoginResult> {
    const path = `auth/login-web-view/${sanitizeUrlComponent(authority)}`;
    return (await fetchUrl(this.getUrl(path), { signal })) as LoginResult;
  }

  async logout(authority: string): Promise<void> {
    const path = `auth/logout/${sanitizeUrlComponent(authority)}`;
    // The endpoint redirects to the web-app root, so fetchPath would choke parsing HTML as JSON.
    const results = await papi.fetch(this.getUrl(path));
    if (!results.ok) throw new Error(`Failed to fetch: ${results.status} ${results.statusText}`);
  }

  /* eslint-enable no-type-assertion/no-type-assertion */

  async getBrowseUrl(lexiconCode: string, entryId?: string): Promise<string> {
    const type = await this.resolveProjectType(lexiconCode);
    const segment = type === 'Harmony' ? 'project' : 'fwdata';
    let url = `${this.baseUrl}/paratext/${segment}/${sanitizeUrlComponent(lexiconCode)}`;
    if (entryId) url += `/browse?entryId=${validateUrlComponent(entryId)}&entryOpen=true`;
    return url;
  }

  async createProject(
    name: string,
    code: string,
    vernacularWs: string,
    analysisWs?: string,
  ): Promise<void> {
    const params = new URLSearchParams({ name, code, vernacularWs });
    if (analysisWs) params.append('analysisWs', analysisWs);
    await this.fetchPath(`project/create?${params.toString()}`, 'POST');
    FwLiteApi.projectTypeByCode.set(code, 'Harmony');
  }

  /** @returns `undefined` when there is no writing system to search. */
  private async buildFieldFilter(
    fieldFilter: IEntryFieldFilter,
    lexiconCode?: string,
  ): Promise<string | undefined> {
    const { fields, match, matchCase, matchDiacritics, text, writingSystem } = fieldFilter;
    // The id goes between the field's brackets unescaped, so it must not carry filter syntax.
    if (writingSystem && !/^[\w-]+$/.test(writingSystem)) {
      throw new Error(`Invalid writing system: '${writingSystem}'`);
    }
    const wsIdsByKind = writingSystem
      ? { analysis: [writingSystem], vernacular: [writingSystem] }
      : textWritingSystemIds(await this.getWritingSystems(lexiconCode));
    const operator = textMatchOperator(match ?? 'contains', matchCase, matchDiacritics);
    const value = escapeGridifyValue(text);
    const conditions = fields.flatMap((field) => {
      const { name, wsKind } = gridifyFields[field];
      return wsIdsByKind[wsKind].map((ws) => `${name}[${ws}]${operator}${value}`);
    });
    return conditions.length ? `(${conditions.join('|')})` : undefined;
  }

  private async checkLexiconCode(lexiconCode?: string): Promise<LexiconRef> {
    const rawCode = lexiconCode || this.lexiconCode;
    const code = sanitizeUrlComponent(rawCode);
    const type = await this.resolveProjectType(rawCode ?? '');
    return { code, type };
  }

  /**
   * Looks up a project's API type. The cache is in-memory only (empty after a restart), so a miss
   * repopulates it from the backend rather than guessing — a wrong guess could misroute a Harmony
   * project to the FwData endpoints and break every operation on it. If `getProjects` itself
   * throws, propagate rather than default; only default to 'FwData' when the backend answered but
   * the code was unrecognized.
   */
  private async resolveProjectType(code: string): Promise<'FwData' | 'Harmony'> {
    const cached = FwLiteApi.projectTypeByCode.get(code);
    if (cached) return cached;
    await this.getProjects();
    return FwLiteApi.projectTypeByCode.get(code) ?? 'FwData';
  }

  private getUrl(path: string): string {
    return `${this.baseUrl}/api/${path}`;
  }

  private async fetchPath(path: string, method?: string, postBody?: unknown): Promise<unknown> {
    return await fetchUrl(
      this.getUrl(path),
      // eslint-disable-next-line no-nested-ternary
      postBody
        ? {
            body: JSON.stringify(postBody),
            headers: { 'Content-Type': 'application/json' },
            method: method || 'POST',
          }
        : method
          ? { method }
          : undefined,
    );
  }
}
