/* eslint-disable @typescript-eslint/naming-convention */

import {
  DotnetService,
  type IComplexFormComponent,
  type IComplexFormType,
  type ICreateEntryOptions,
  type IEntry,
  type IExampleSentence,
  type IFilterQueryOptions,
  type IIndexQueryOptions,
  type IMiniLcmFeatures,
  type IMiniLcmJsInvokable,
  type IMorphType,
  type IPartOfSpeech,
  type IPicture,
  type IProjectModel,
  type IPublication,
  type IQueryOptions,
  type ISemanticDomain,
  type ISense,
  type IServerProjects,
  type IWritingSystem,
  type IWritingSystems,
  type WritingSystemType,
  type ICustomView,
  type IPlugin,
  ViewBase,
  MorphTypeKind,
} from '$lib/dotnet-types';
import {examplePlugins} from '$lib/plugins/examples';
import {parsePluginManifest} from '$lib/plugins/plugin-manifest';
import {demoPictureSvgs, entries, morphTypes, partsOfSpeech, projectName, writingSystems} from './demo-entry-data';

import {WritingSystemService} from '../data/writing-system-service.svelte';
import {randomId} from '$lib/utils';
import {FwLitePlatform} from '$lib/dotnet-types/generated-types/FwLiteShared/FwLitePlatform';
import {delay} from '$lib/utils/time';
import {initProjectContext, type ProjectContext} from '$project/project-context.svelte';
import type {IFwLiteConfig} from '$lib/dotnet-types/generated-types/FwLiteShared/IFwLiteConfig';
import {fallbackPlatformFeaturesService, refreshPlatformFeatures} from '$lib/services/platform-features-service';
import type {IReadFileResponseJs} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IReadFileResponseJs';
import {ReadFileResult} from '$lib/dotnet-types/generated-types/MiniLcm/Media/ReadFileResult';
import type {ILcmFileMetadata} from '$lib/dotnet-types/generated-types/MiniLcm/Media/ILcmFileMetadata';
import type {IUploadFileResponse} from '$lib/dotnet-types/generated-types/MiniLcm/Media/IUploadFileResponse';
import {UploadFileResult} from '$lib/dotnet-types/generated-types/MiniLcm/Media/UploadFileResult';
import {DownloadProjectByCodeResult} from '$lib/dotnet-types/generated-types/FwLiteShared/Projects/DownloadProjectByCodeResult';
import type {IOpenFromFolderResult} from '$lib/dotnet-types/generated-types/FwLiteShared/LocalSync/IOpenFromFolderResult';
import type {IServerStatus} from '$lib/dotnet-types/generated-types/FwLiteShared/Auth/IServerStatus';
import type {IFolderSyncSummary} from '$lib/dotnet-types/generated-types/FwLiteShared/LocalSync/IFolderSyncSummary';
import type {IUpdateService} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IUpdateService';
import {type IAvailableUpdate, UpdateResult} from '$lib/dotnet-types/generated-types/FwLiteShared/AppUpdate';
import {type EventBus, useEventBus, ProjectEventBus} from '$lib/services/event-bus';
import type {IJsEventListener} from '$lib/dotnet-types/generated-types/FwLiteShared/Events/IJsEventListener';
import {initProjectStorage} from '$lib/storage';
import type {UserProjectRole} from '$lib/dotnet-types/generated-types/LcmCrdt/UserProjectRole';
import {MorphTypesService} from '$project/data/morph-types.svelte';
import {stripSearchMorphTokens} from '$project/data/morph-type-markers';
import type {IRichString} from '$lib/dotnet-types/generated-types/MiniLcm/Models/IRichString';
import {useCustomViewService} from '$project/data/custom-view-service.svelte';
import type {ICommentThread} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ICommentThread';
import type {IUserComment} from '$lib/dotnet-types/generated-types/MiniLcm/Models/IUserComment';
import type {SubjectType} from '$lib/dotnet-types/generated-types/MiniLcm/Models/SubjectType';
import type {ThreadStatus} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ThreadStatus';

function pickWs(ws: string, defaultWs: string): string {
  return ws === 'default' ? defaultWs : ws;
}

// The clauses SearchFilter.svelte emits for "Entries missing...", with the backend's
// semantics: a nested collection clause matches when any sense/example lacks the thing.
const missingFilters: Record<string, (entry: IEntry) => boolean> = {
  'Senses=null': e => !e.senses.length,
  'Senses.SemanticDomains=null': e => e.senses.some(s => !s.semanticDomains?.length),
  'Senses.PartOfSpeechId=': e => e.senses.some(s => !s.partOfSpeechId),
  'Senses.ExampleSentences=null': e => e.senses.some(s => !s.exampleSentences?.length),
  'Senses.ExampleSentences.Translations=null': e => e.senses.some(s => s.exampleSentences?.some(ex => !ex.translations?.length)),
  'PublishIn=null': e => !e.publishIn?.length,
};

/** The demo plays the role of the server; it mirrors the backend's 10 MB upload limit. */
const DEMO_FILE_SIZE_LIMIT = 10 * 1024 * 1024;

const complexFormTypes = entries
  .flatMap(entry => entry.complexFormTypes)
  .filter((value, index, all) => all.findIndex(v2 => v2.id === value.id) === index);

export const mockFwLiteConfig: IFwLiteConfig = {
  appVersion: 'dev',
  feedbackUrl: '',
  os: FwLitePlatform.Web,
  useDevAssets: true,
  devAssetsPort: 5173,
  edition: 0,
  updateCheckCondition: 0,
  updateCheckInterval: 0,
};

export const mockUpdateService: IUpdateService = {
  checkForUpdates(): Promise<IAvailableUpdate | undefined> {
    return Promise.resolve({
      supportsAutoUpdate: true,
      release: {
        version: '1.0.1',
        url: 'https://lexbox.org/fw-lite',
      }
    });
  },
  async applyUpdate(_update: IAvailableUpdate): Promise<UpdateResult> {
    await delay(2000);
    return Promise.resolve(UpdateResult.Success);
  },
  restartToApplyUpdate(): Promise<void> {
    return Promise.resolve();
  }
};

const mockJsEventListener: IJsEventListener = {
  nextEventsAsync: () => Promise.resolve([]),
  lastEvent: () => Promise.resolve(undefined)
};

export class InMemoryDemoApi implements IMiniLcmJsInvokable {
  #morphTypesService: MorphTypesService;
  #writingSystemService: WritingSystemService;
  #projectEventBus: ProjectEventBus;
  constructor(projectContext: ProjectContext, eventBus: EventBus) {
    this.#morphTypesService = new MorphTypesService(projectContext);
    this.#writingSystemService = new WritingSystemService(projectContext, this.#morphTypesService);
    this.#projectEventBus = new ProjectEventBus(projectContext, eventBus);

    // Trigger activating/loading lazy resources.
    // The fact that we need this "hack" might seem like lazy resources themselves are problematic,
    // but a MiniLCM API is supposed to be across a solid boundary and not indirectly relying on itself!
    // We're just doing it here for convenience and it's biting us a tad.
    void this.#morphTypesService.refetch();
    this.#writingSystemService.allWritingSystems();
  }

  public static setup(): InMemoryDemoApi {
    const projectContext = initProjectContext();
    const eventBus = useEventBus();
    const inMemoryLexboxApi = new InMemoryDemoApi(projectContext, eventBus);
    projectContext.setup({api: inMemoryLexboxApi, projectName: inMemoryLexboxApi.projectName, projectCode: inMemoryLexboxApi.projectName, projectType: 'crdt'})
    initProjectStorage(projectContext.projectCode);
    window.lexbox.ServiceProvider.setService(DotnetService.FwLiteConfig, mockFwLiteConfig);
    let hasHardwareKeyboard = true;
    window.lexbox.ServiceProvider.setService(DotnetService.PlatformFeaturesService, {
      ...fallbackPlatformFeaturesService,
      hasHardwareKeyboard: () => Promise.resolve(hasHardwareKeyboard),
    });
    window.lexbox.ServiceProvider.setService(DotnetService.UpdateService, mockUpdateService);
    window.lexbox.ServiceProvider.setService(DotnetService.JsEventListener, mockJsEventListener);
    const customViewService = useCustomViewService();
    window.__PLAYWRIGHT_UTILS__ = {
      demoApi: inMemoryLexboxApi,
      async setWrite(write: boolean) {
        inMemoryLexboxApi.setWrite(write);
        await projectContext.refetchFeatures();
      },
      setHasHardwareKeyboard(value: boolean) {
        hasHardwareKeyboard = value;
        refreshPlatformFeatures();
      },
      addCustomView: (customView: ICustomView) => customViewService.add(customView),
      setProjectRole(role: UserProjectRole) {
        // The demo has no project data (so it counts as local and manageable) until a test sets a role.
        projectContext.setup({
          api: inMemoryLexboxApi,
          projectName: inMemoryLexboxApi.projectName,
          projectCode: inMemoryLexboxApi.projectName,
          projectType: 'crdt',
          projectData: {name: inMemoryLexboxApi.projectName, code: inMemoryLexboxApi.projectName, id: 'demo', clientId: 'demo', role},
        });
      },
    };

    window.lexbox.ServiceProvider.setService(DotnetService.CombinedProjectsService, {
      localProjects(): Promise<IProjectModel[]> {
        return Promise.resolve([]);
      },
      supportsFwData: function (): Promise<boolean> {
        return Promise.resolve(false);
      },
      remoteProjects: function (): Promise<IServerProjects[]> {
        return Promise.resolve([]);
      },
      serverProjects: function (serverId: string, _forceRefresh: boolean): Promise<IServerProjects> {
        const server = {
          authority: '',
          displayName: '',
          id: serverId,
        }
        return Promise.resolve({server, projects: [], canDownloadByCode: false});
      },
      downloadProject: function (_project: IProjectModel): Promise<void> {
        return Promise.resolve();
      },
      downloadProjectByCode: function (_code, _server, _userRole): Promise<DownloadProjectByCodeResult> {
        return Promise.resolve(DownloadProjectByCodeResult.Success);
      },
      createProject: function (): Promise<void> {
        return Promise.resolve();
      },
      knownLexboxAccount: function (): Promise<IServerStatus | undefined> {
        return Promise.resolve(undefined);
      },
      createDemoProject: function (_name: string): Promise<void> {
        return Promise.resolve();
      },
      deleteProject: function (_code: string): Promise<void> {
        return Promise.resolve();
      },
      openFromFolder: function (_path: string): Promise<IOpenFromFolderResult> {
        return Promise.reject(new Error('Opening from a folder is not available in the demo'));
      },
      syncProjectWithFolder: function (_projectCode: string, _path: string): Promise<IFolderSyncSummary> {
        return Promise.reject(new Error('Folder sync is not available in the demo'));
      },
      uploadCrdtProject: function (_server, _code): Promise<void> {
        return Promise.resolve();
      }
    });
    return inMemoryLexboxApi;
  }

  getComplexFormTypes(): Promise<IComplexFormType[]> {
    return Promise.resolve(
      //*
      complexFormTypes
      /*/
      [
        {id: '13', name: {en: 'Compound'},},
        {id: '15', name: {en: 'Idiom'},}
      ]
      //*/
    );
  }

  getMorphTypes(): Promise<IMorphType[]> {
    return Promise.resolve(
      morphTypes
      // [
      //     {id: 'd7f713e8-e8cf-11d3-9764-00c04f186933', kind: MorphTypeKind.Stem},
      //     {id: 'd7f713db-e8cf-11d3-9764-00c04f186933', kind: MorphTypeKind.Prefix, postfix='-'},
      //     {id: 'd7f713dd-e8cf-11d3-9764-00c04f186933', kind: MorphTypeKind.Suffix, prefix='-'},
      // ]
    );
  }

  getPartsOfSpeech(): Promise<IPartOfSpeech[]> {
    return Promise.resolve(
      partsOfSpeech
      // [
      //   {id: '86ff66f6-0774-407a-a0dc-3eeaf873daf7', name: {en: 'Verb'}, predefined: true},
      //   {id: 'a8e41fd3-e343-4c7c-aa05-01ea3dd5cfb5', name: {en: 'Noun'}, predefined: true}
      // ]
    );
  }

  getSemanticDomains(): Promise<ISemanticDomain[]> {
    return Promise.resolve([
      {
        id: '36e8f1df-1798-4ae6-904d-600ca6eb4145',
        name: {en: 'Fruit'},
        abbreviation: {en: '1'},
        code: '1',
        description: {},
        ocmCodes: '',
        louwNidaCodes: '',
        predefined: false,
      },
      {
        id: 'Animal',
        name: {en: 'Animal'},
        abbreviation: {en: '2'},
        code: '2',
        description: {},
        ocmCodes: '',
        louwNidaCodes: '',
        predefined: false,
      },
    ]);
  }

  #write = true;

  /** Test-only: toggle the write feature exposed by {@link supportedFeatures}. */
  setWrite(write: boolean) {
    this.#write = write;
  }

  supportedFeatures() {
    return Promise.resolve({
      write: this.#write,
      audio: true,
      customViews: true,
      plugins: true,
    } satisfies IMiniLcmFeatures);
  }

  readonly projectName = projectName;

  private _commentThreads: ICommentThread[] = [];
  private _userComments: IUserComment[] = [];

  getCommentThreads(subjectType: SubjectType, subjectId: string, includeComments = false): Promise<ICommentThread[]> {
    return Promise.resolve(this._commentThreads
      .filter(thread => !thread.deletedAt && thread.subjectType === subjectType && thread.subjectId === subjectId)
      .map(thread => ({
        ...thread,
        comments: includeComments
          ? this._userComments.filter(comment => !comment.deletedAt && comment.commentThreadId === thread.id).map(comment => ({...comment}))
          : undefined,
      })));
  }

  getCommentThread(id: string): Promise<ICommentThread | undefined> {
    const thread = this._commentThreads.find(thread => thread.id === id && !thread.deletedAt);
    return Promise.resolve(thread ? {...thread} : undefined);
  }

  getUserComments(threadId: string): Promise<IUserComment[]> {
    return Promise.resolve(this._userComments
      .filter(comment => !comment.deletedAt && comment.commentThreadId === threadId)
      .map(comment => ({...comment})));
  }

  getUserComment(id: string): Promise<IUserComment | undefined> {
    const comment = this._userComments.find(comment => comment.id === id && !comment.deletedAt);
    return Promise.resolve(comment ? {...comment} : undefined);
  }

  getUnreadComments(_threadId?: string): Promise<IUserComment[]> {
    return Promise.resolve([]);
  }

  getUnreadCommentsForSubject(_subjectType: SubjectType, _subjectId: string): Promise<IUserComment[]> {
    return Promise.resolve([]);
  }

  countUnreadComments(_threadId?: string): Promise<number> {
    return Promise.resolve(0);
  }

  createCommentThread(thread: ICommentThread, firstComment: IUserComment): Promise<ICommentThread> {
    const now = new Date().toISOString();
    const createdThread = {
      ...thread,
      authorId: thread.authorId ?? firstComment.authorId,
      authorName: thread.authorName ?? firstComment.authorName,
      createdAt: thread.createdAt || now,
      updatedAt: thread.updatedAt || now,
    };
    const createdComment = {
      ...firstComment,
      commentThreadId: createdThread.id,
      createdAt: firstComment.createdAt || now,
      updatedAt: firstComment.updatedAt || now,
    };
    this._commentThreads = [...this._commentThreads, createdThread];
    this._userComments = [...this._userComments, createdComment];
    return Promise.resolve({...createdThread});
  }

  addUserComment(threadId: string, comment: IUserComment): Promise<IUserComment> {
    const now = new Date().toISOString();
    const createdComment = {
      ...comment,
      commentThreadId: threadId,
      createdAt: comment.createdAt || now,
      updatedAt: comment.updatedAt || now,
    };
    this._userComments = [...this._userComments, createdComment];
    this.touchCommentThread(threadId, now);
    return Promise.resolve({...createdComment});
  }

  editUserComment(commentId: string, text: string): Promise<IUserComment> {
    const now = new Date().toISOString();
    const index = this._userComments.findIndex(comment => comment.id === commentId);
    if (index === -1) throw new Error(`Comment ${commentId} not found`);

    const updatedComment = {...this._userComments[index], text, updatedAt: now};
    this._userComments = this._userComments.map((comment, i) => i === index ? updatedComment : comment);
    this.touchCommentThread(updatedComment.commentThreadId, now);
    return Promise.resolve({...updatedComment});
  }

  setCommentThreadStatus(threadId: string, status: ThreadStatus): Promise<ICommentThread> {
    const now = new Date().toISOString();
    const index = this._commentThreads.findIndex(thread => thread.id === threadId);
    if (index === -1) throw new Error(`Comment thread ${threadId} not found`);

    const updatedThread = {...this._commentThreads[index], status, updatedAt: now};
    this._commentThreads = this._commentThreads.map((thread, i) => i === index ? updatedThread : thread);
    return Promise.resolve({...updatedThread});
  }

  deleteUserComment(commentId: string): Promise<void> {
    const now = new Date().toISOString();
    this._userComments = this._userComments.map(comment => comment.id === commentId
      ? {...comment, deletedAt: now, updatedAt: now}
      : comment);
    return Promise.resolve();
  }

  deleteCommentThread(threadId: string): Promise<void> {
    const now = new Date().toISOString();
    this._commentThreads = this._commentThreads.map(thread => thread.id === threadId
      ? {...thread, deletedAt: now, updatedAt: now}
      : thread);
    this._userComments = this._userComments.map(comment => comment.commentThreadId === threadId
      ? {...comment, deletedAt: now, updatedAt: now}
      : comment);
    return Promise.resolve();
  }

  markCommentRead(_commentId: string): Promise<void> {
    return Promise.resolve();
  }

  markCommentThreadRead(_threadId: string): Promise<void> {
    return Promise.resolve();
  }

  markCommentThreadUnread(_threadId: string): Promise<void> {
    return Promise.resolve();
  }

  markAllCommentsRead(): Promise<void> {
    return Promise.resolve();
  }

  private touchCommentThread(threadId: string, updatedAt: string): void {
    this._commentThreads = this._commentThreads.map(thread => thread.id === threadId ? {...thread, updatedAt} : thread);
  }

  private _customViews: ICustomView[] = [{
    id: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
    name: 'Portuguese and audio',
    base: ViewBase.FwLite,
    entryFields: [
      {fieldId: 'lexemeForm'},
    ],
    senseFields: [
      {fieldId: 'gloss'},
    ],
    exampleFields: [
      {fieldId: 'sentence'},
      {fieldId: 'translations'},
    ],
    analysis: [{wsId: 'pt'}],
    vernacular: [{wsId: 'seh-Zxxx-x-audio'}],
  }];

  getCustomViews(): Promise<ICustomView[]> {
    return Promise.resolve(JSON.parse(JSON.stringify(this._customViews)) as ICustomView[]);
  }

  getCustomView(id: string): Promise<ICustomView | undefined> {
    const found = this._customViews.find(v => v.id === id);
    return Promise.resolve(found ? (JSON.parse(JSON.stringify(found)) as ICustomView) : undefined);
  }

  private _entries = entries;

  private _Entries(): IEntry[] {
    return JSON.parse(JSON.stringify(this._entries)) as IEntry[];
  }

  async getEntries(options: IQueryOptions | undefined): Promise<IEntry[]> {
    await delay(300);
    return this.queryEntries(undefined, options);
  }

  // PROTOTYPE: the demo has no background queries to stop, so these always answer
  countOtherFields(query: string, options?: IFilterQueryOptions): Promise<number | undefined> {
    return this.countEntries(query, {...options, searchFields: 7});
  }

  searchOtherFields(query: string, options?: IQueryOptions): Promise<IEntry[]> {
    return this.searchEntries(query, options ? {...options, searchFields: 7} : undefined);
  }

  countEntries(query?: string, options?: IFilterQueryOptions): Promise<number> {
    const entries = this.getFilteredEntries(query, options);
    return Promise.resolve(Math.min(entries.length, options?.countLimit ?? Infinity));
  }

  async getEntryIndex(entryId: string, query?: string, options?: IIndexQueryOptions): Promise<number> {
    await delay(100);
    const entries = this.getFilteredSortedEntries(query, options);
    return entries.findIndex(e => e.id === entryId);
  }

  getWritingSystems(): Promise<IWritingSystems> {
    return Promise.resolve(writingSystems);
  }

  async searchEntries(query: string, options: IQueryOptions | undefined): Promise<IEntry[]> {
    await delay(300);
    return this.queryEntries(query, options);
  }

  private queryEntries(query?: string, options?: IQueryOptions): IEntry[] {
    const entries = this.getFilteredSortedEntries(query, options);
    if (!options) return entries;
    return entries.slice(options.offset, options.offset + options.count);
  }

  // PROTOTYPE: searchFields mirrors MiniLcm ExtraSearchFields (1 definition, 2 examples, 4 exclude core matches)
  private filterEntries(entries: IEntry[], query: string, matchDiacritics = false, searchFields = 0): IEntry[] {
    function fold(value: string) {
      const lower = value.normalize('NFD').toLowerCase();
      return matchDiacritics ? lower : lower.replace(/\p{Mn}/gu, '');
    }
    // "cafe" must not match the start of "café": a match can't end just before a combining mark
    function matches(value: string, foldedQuery: string) {
      const folded = fold(value);
      for (let i = folded.indexOf(foldedQuery); i >= 0; i = folded.indexOf(foldedQuery, i + 1)) {
        if (!/\p{Mn}/u.test(folded.charAt(i + foldedQuery.length))) return true;
      }
      return false;
    }
    const foldedQuery = fold(query);
    // like the backend: lexeme forms are stored bare, so they are matched without the query's morph tokens
    const foldedLexemeQuery = fold(stripSearchMorphTokens(query, morphTypes));
    const core = (entry: IEntry) =>
      [
        ...this.#writingSystemService.vernacular.map(ws => this.#writingSystemService.headword(entry, ws.wsId)),
        ...entry.senses.flatMap(sense => [
          ...Object.values(sense.gloss ?? {}),
        ]),
      ].some(value => value && matches(value, foldedQuery))
      || (!!foldedLexemeQuery && Object.values(entry.lexemeForm ?? {}).some(value => value && matches(value, foldedLexemeQuery)));
    if (!searchFields) return entries.filter(core);
    // same rule as SearchQuery.SupportsExtraFields: 3 letters, marks not counted
    const supportsExtra = [...query.normalize('NFC')].filter(c => !/\p{Mn}/u.test(c)).length >= 3;
    const rich = (value: Record<string, IRichString> | undefined) => Object.values(value ?? {}).map(v => v.spans.map(s => s.text).join(''));
    const extra = (entry: IEntry) => supportsExtra && entry.senses.some(sense => [
      ...(searchFields & 1 ? rich(sense.definition) : []),
      ...(searchFields & 2 ? sense.exampleSentences.flatMap(e => [...rich(e.sentence), ...e.translations.flatMap(t => rich(t.text))]) : []),
    ].some(value => value && matches(value, foldedQuery)));
    return searchFields & 4
      ? entries.filter(entry => extra(entry) && !core(entry))
      : entries.filter(entry => core(entry) || extra(entry));
  }

  private getFilteredSortedEntries(query?: string, options?: Omit<IQueryOptions, 'count' | 'offset'>): IEntry[] {
    const entries = this.getFilteredEntries(query, options);
    const defaultWs = writingSystems.vernacular[0].wsId;
    const sortWs = pickWs(options?.order?.writingSystem ?? defaultWs, defaultWs);
    const ascending = options?.order?.ascending ?? true;
    const stem = morphTypes.find(m => m.kind === MorphTypeKind.Stem)!;
    return entries
      .sort((e1, e2) => {
        // morph-tokens should not be included when sorting
        const v1 = e1.citationForm[sortWs] || e1.lexemeForm[sortWs];
        const v2 = e2.citationForm[sortWs] || e2.lexemeForm[sortWs];
        if (!v2) return -1;
        if (!v1) return 1;
        let compare = v1.localeCompare(v2, sortWs);
        if (compare === 0) {
          const m1 = (morphTypes.find(m => m.kind === e1.morphType) ?? stem);
          const m2 = (morphTypes.find(m => m.kind === e2.morphType) ?? stem);
          compare = m1.secondaryOrder - m2.secondaryOrder;
        }
        if (compare === 0) compare = e1.id.localeCompare(e2.id);
        return ascending ? compare : -compare;
      });
  }

  private getFilteredEntries(query?: string, options?: IFilterQueryOptions): IEntry[] {
    let entries = this._Entries();
    if (query) entries = this.filterEntries(entries, query, options?.matchDiacritics, options?.searchFields);
    if (!options) return entries;

    const defaultWs = writingSystems.vernacular[0].wsId;
    if (options.exemplar?.value) {
      const lowerExemplar = options.exemplar.value.toLowerCase();
      const exemplarWs = pickWs(options.exemplar.writingSystem, defaultWs);
      entries = entries.filter(entry =>
        (entry.citationForm[exemplarWs] ?? entry.lexemeForm[exemplarWs] ?? '')
          ?.toLocaleLowerCase()
          ?.startsWith(lowerExemplar));
    }
    const gridifyFilter = options.filter?.gridifyFilter;
    if (gridifyFilter) {
      // Only the "Missing ..." clauses are emulated; other clauses are ignored.
      for (const clause of gridifyFilter.split(',').map(c => c.trim())) {
        const matches = missingFilters[clause];
        if (matches) entries = entries.filter(matches);
      }
    }
    return entries;
  }

  async getEntry(guid: string) {
    const entry = this._entries.find(e => e.id === guid);
    await delay(300);
    if (!entry) throw new Error(`Entry ${guid} not found`);
    return JSON.parse(JSON.stringify(entry)) as IEntry;
  }

  async createEntry(entry: IEntry, options: ICreateEntryOptions): Promise<IEntry> {
    if (options.autoAddMainPublication) {
      const main = (await this.getPublications()).find(p => p.isMain);
      if (main && !entry.publishIn.some(p => p.id === main.id)) entry.publishIn.push(main);
    }
    this._entries.push(entry);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return entry;
  }

  updateEntry(_before: IEntry, after: IEntry): Promise<IEntry> {
    this._entries.splice(this._entries.findIndex(e => e.id === after.id), 1, after);
    this.#projectEventBus.notifyEntryUpdated(after);
    return Promise.resolve(after);
  }

  createSense(entryGuid: string, sense: ISense): Promise<ISense> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    entry.senses.push(sense);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(sense);
  }

  createExampleSentence(entryGuid: string, senseGuid: string, exampleSentence: IExampleSentence): Promise<IExampleSentence> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    const sense = entry.senses.find(s => s.id === senseGuid);
    if (!sense) throw new Error(`Sense ${senseGuid} not found`);
    sense.exampleSentences.push(exampleSentence);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(exampleSentence);
  }

  deleteEntry(guid: string): Promise<void> {
    const entryIndex = this._entries.findIndex(e => e.id === guid);
    if (entryIndex >= 0) {
      this._entries.splice(entryIndex, 1);
      this.#projectEventBus.notifyEntryDeleted(guid);
    }
    return Promise.resolve();
  }

  deleteSense(entryGuid: string, senseGuid: string): Promise<void> {
    const entry = this._entries.find(e => e.id === entryGuid)!;
    entry.senses.splice(entry.senses.findIndex(s => s.id === senseGuid), 1);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve();
  }

  deleteExampleSentence(entryGuid: string, senseGuid: string, exampleSentenceGuid: string): Promise<void> {
    const entry = this._entries.find(e => e.id === entryGuid)!;
    const sense = entry.senses.find(s => s.id === senseGuid)!;
    sense.exampleSentences.splice(sense.exampleSentences.findIndex(es => es.id === exampleSentenceGuid), 1);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve();
  }

  createPicture(entryGuid: string, senseGuid: string, picture: IPicture): Promise<IPicture> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    const sense = entry.senses.find(s => s.id === senseGuid);
    if (!sense) throw new Error(`Sense ${senseGuid} not found`);
    // Generated demo senses may omit `pictures` entirely, so default it rather than spread undefined.
    sense.pictures = [...(sense.pictures ?? []), picture];
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(picture);
  }

  updatePicture(entryGuid: string, senseGuid: string, _before: IPicture, after: IPicture): Promise<IPicture> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    const sense = entry.senses.find(s => s.id === senseGuid);
    if (!sense) throw new Error(`Sense ${senseGuid} not found`);
    const index = (sense.pictures ?? []).findIndex(p => p.id === after.id);
    if (index === -1) throw new Error(`Picture ${after.id} not found`);
    sense.pictures.splice(index, 1, after);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(after);
  }

  deletePicture(entryGuid: string, senseGuid: string, pictureGuid: string): Promise<void> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    const sense = entry.senses.find(s => s.id === senseGuid);
    if (!sense) throw new Error(`Sense ${senseGuid} not found`);
    sense.pictures = (sense.pictures ?? []).filter(p => p.id !== pictureGuid);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve();
  }

  movePicture(entryGuid: string, senseGuid: string, pictureGuid: string, previousPictureGuid: string, nextPictureGuid: string): Promise<void> {
    const entry = this._entries.find(e => e.id === entryGuid);
    if (!entry) throw new Error(`Entry ${entryGuid} not found`);
    const sense = entry.senses.find(s => s.id === senseGuid);
    if (!sense) throw new Error(`Sense ${senseGuid} not found`);
    const pictures = [...(sense.pictures ?? [])];
    const from = pictures.findIndex(p => p.id === pictureGuid);
    if (from === -1) throw new Error(`Picture ${pictureGuid} not found`);
    const [moved] = pictures.splice(from, 1);
    // Insert after the previous picture if given, else before the next, else at the end.
    const prevIdx = previousPictureGuid ? pictures.findIndex(p => p.id === previousPictureGuid) : -1;
    const nextIdx = nextPictureGuid ? pictures.findIndex(p => p.id === nextPictureGuid) : -1;
    const insertAt = prevIdx !== -1 ? prevIdx + 1 : nextIdx !== -1 ? nextIdx : pictures.length;
    pictures.splice(insertAt, 0, moved);
    sense.pictures = pictures;
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve();
  }

  createWritingSystem(_type: WritingSystemType, _writingSystem: IWritingSystem): Promise<IWritingSystem> {
    throw new Error('Method not implemented.');
  }

  getComplexFormType(_id: string): Promise<IComplexFormType> {
    throw new Error('Method not implemented.');
  }

  getSense(_entryId: string, _id: string): Promise<ISense> {
    throw new Error('Method not implemented.');
  }

  getPartOfSpeech(_id: string): Promise<IPartOfSpeech> {
    throw new Error('Method not implemented.');
  }

  getSemanticDomain(_id: string): Promise<ISemanticDomain> {
    throw new Error('Method not implemented.');
  }

  getExampleSentence(_entryId: string, _senseId: string, _id: string): Promise<IExampleSentence> {
    throw new Error('Method not implemented.');
  }

  updateWritingSystem(_before: IWritingSystem, _after: IWritingSystem): Promise<IWritingSystem> {
    throw new Error('Method not implemented.');
  }

  createPartOfSpeech(_partOfSpeech: IPartOfSpeech): Promise<IPartOfSpeech> {
    throw new Error('Method not implemented.');
  }

  updatePartOfSpeech(_before: IPartOfSpeech, _after: IPartOfSpeech): Promise<IPartOfSpeech> {
    throw new Error('Method not implemented.');
  }

  deletePartOfSpeech(_id: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  createSemanticDomain(_semanticDomain: ISemanticDomain): Promise<ISemanticDomain> {
    throw new Error('Method not implemented.');
  }

  updateSemanticDomain(_before: ISemanticDomain, _after: ISemanticDomain): Promise<ISemanticDomain> {
    throw new Error('Method not implemented.');
  }

  deleteSemanticDomain(_id: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  createComplexFormType(_complexFormType: IComplexFormType): Promise<IComplexFormType> {
    throw new Error('Method not implemented.');
  }

  updateComplexFormType(_before: IComplexFormType, _after: IComplexFormType): Promise<IComplexFormType> {
    throw new Error('Method not implemented.');
  }

  deleteComplexFormType(_id: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  createCustomView(customView: ICustomView): Promise<ICustomView> {
    const created = JSON.parse(JSON.stringify(customView)) as ICustomView
    this._customViews = [...this._customViews, created];
    return Promise.resolve(created);
  }

  updateCustomView(_customView: ICustomView): Promise<ICustomView> {
    const index = this._customViews.findIndex(v => v.id === _customView.id);
    if (index === -1) throw new Error(`Custom view ${_customView.id} not found`);
    const updated = JSON.parse(JSON.stringify(_customView)) as ICustomView;
    this._customViews = this._customViews.map((v, i) => i === index ? updated : v);
    return Promise.resolve(updated);
  }

  deleteCustomView(_id: string): Promise<void> {
    this._customViews = this._customViews.filter(v => v.id !== _id);
    return Promise.resolve();
  }

  private _plugins: IPlugin[] = [];
  // Plugin HTML lives in "media files" (mediaUri -> bytes), mirroring how real projects store it.
  private _files = new Map<string, Uint8Array>();
  private _seedPlugins?: Promise<void>;

  private storeFile(bytes: Uint8Array): string {
    const mediaUri = `sil-media://demo/${crypto.randomUUID()}`;
    this._files.set(mediaUri, bytes);
    return mediaUri;
  }

  private seedPlugins(): Promise<void> {
    return this._seedPlugins ??= (async () => {
      const seeds: {id: string; key: string}[] = [
        {id: 'f47ac10b-58cc-4372-a567-0e02b2c3d479', key: 'dictionary-stats'},
        {id: 'b3d4e5f6-a7b8-4c9d-8e1f-2a3b4c5d6e7f', key: 'lexicon-galaxy'},
      ];
      for (const seed of seeds) {
        const example = examplePlugins.find(p => p.key === seed.key);
        if (!example) continue;
        const html = await example.loadHtml();
        const bytes = new TextEncoder().encode(html);
        const manifest = parsePluginManifest(html);
        this._plugins.push({
          id: seed.id,
          name: example.name,
          description: example.description,
          mediaUri: this.storeFile(bytes),
          fileSize: bytes.byteLength,
          permissions: manifest.permissions,
          contexts: manifest.contexts,
          requires: manifest.requires,
        });
      }
    })();
  }

  async getPlugins(): Promise<IPlugin[]> {
    await this.seedPlugins();
    return this._plugins.map(plugin => ({...plugin}));
  }

  async getPlugin(id: string): Promise<IPlugin | null> {
    await this.seedPlugins();
    const found = this._plugins.find(plugin => plugin.id === id) ?? null;
    return found ? {...found} : null;
  }

  createPlugin(plugin: IPlugin): Promise<IPlugin> {
    const created = {...plugin, id: plugin.id || crypto.randomUUID()};
    this._plugins = [...this._plugins, created];
    return Promise.resolve({...created});
  }

  updatePlugin(plugin: IPlugin): Promise<IPlugin> {
    const index = this._plugins.findIndex(existing => existing.id === plugin.id);
    if (index === -1) throw new Error(`Plugin ${plugin.id} not found`);
    const updated = {...plugin};
    this._plugins = this._plugins.map((existing, i) => i === index ? updated : existing);
    return Promise.resolve({...updated});
  }

  deletePlugin(id: string): Promise<void> {
    this._plugins = this._plugins.filter(plugin => plugin.id !== id);
    return Promise.resolve();
  }

  createComplexFormComponent(_complexFormComponent: IComplexFormComponent): Promise<IComplexFormComponent> {
    throw new Error('Method not implemented.');
  }

  deleteComplexFormComponent(_complexFormComponent: IComplexFormComponent): Promise<void> {
    throw new Error('Method not implemented.');
  }

  addComplexFormType(_entryId: string, _complexFormTypeId: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  removeComplexFormType(_entryId: string, _complexFormTypeId: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  updateSense(_entryId: string, _before: ISense, _after: ISense): Promise<ISense> {
    const entry = this._entries.find(e => e.id == _entryId);
    if (!entry) throw new Error(`Entry ${_entryId} not found`);
    const index = entry.senses.findIndex(s => s.id == _before.id);
    if (index == -1) throw new Error(`Sense ${_before.id} not found`);
    entry.senses.splice(index, 1, _after);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(_after);
  }

  addSemanticDomainToSense(_senseId: string, _semanticDomain: ISemanticDomain): Promise<void> {
    throw new Error('Method not implemented.');
  }

  removeSemanticDomainFromSense(_senseId: string, _semanticDomainId: string): Promise<void> {
    throw new Error('Method not implemented.');
  }

  updateExampleSentence(_entryId: string, _senseId: string, _before: IExampleSentence, _after: IExampleSentence): Promise<IExampleSentence> {
    const entry = this._entries.find(e => e.id == _entryId);
    if (!entry) throw new Error(`Entry ${_entryId} not found`);
    const sense = entry.senses.find(s => s.id == _senseId);
    if (!sense) throw new Error(`Sense ${_senseId} not found`);
    const index = sense.exampleSentences.findIndex(es => es.id == _before.id);
    if (index == -1) throw new Error(`ExampleSentence ${_before.id} not found`);
    sense.exampleSentences.splice(index, 1, _after);
    this.#projectEventBus.notifyEntryUpdated(entry);
    return Promise.resolve(_after);
  }

  getPublications(): Promise<IPublication[]> {
    return Promise.resolve([
      {id: '1', name: {en: 'Main Dictionary'}, isMain: true, deletedAt: undefined},
      {id: '2', name: {en: 'School Dictionary'}, isMain: false, deletedAt: undefined},
    ]);
  }

  dispose(): Promise<void> {
    throw new Error('Method not implemented.');
  }

  // Files uploaded during the demo session (e.g. via the "+ Picture" button), keyed by the
  // mediaUri handed back from saveFile. Lets the demo round-trip an upload without a backend.
  #uploadedFiles = new Map<string, Blob>();
  // Maps an already-uploaded filename to its mediaUri. Like the real backend, a re-upload is only
  // treated as the same file when both the name and the content match.
  #uploadedFilenames = new Map<string, string>();
  // Pre-seeded demo pictures that have been "downloaded" from the (simulated) remote media service,
  // so a later local-only request returns them instead of NotFound — mirroring how a synced project
  // fetches images on demand.
  #downloadedRemoteFiles = new Set<string>();

  async getFileStream(mediaUri: string, downloadIfMissing: boolean): Promise<IReadFileResponseJs> {
    // Seeded plugin HTML is stored here, not in the upload maps.
    await this.seedPlugins();
    const pluginBytes = this._files.get(mediaUri);
    if (pluginBytes) {
      return {
        result: ReadFileResult.Success,
        stream: {
          stream: () => Promise.resolve(new Response(pluginBytes.slice() as BodyInit).body!),
          arrayBuffer: () => Promise.resolve(pluginBytes.slice().buffer),
        },
      };
    }
    const uploaded = this.#uploadedFiles.get(mediaUri);
    if (uploaded) {
      return Promise.resolve({
        result: ReadFileResult.Success,
        fileName: mediaUri.split('/').pop() ?? 'demo-upload',
        stream: {
          stream: () => Promise.resolve(uploaded.stream()),
          arrayBuffer: () => uploaded.arrayBuffer(),
        },
      });
    }
    const svg = demoPictureSvgs[mediaUri];
    if (!svg) return Promise.resolve({result: ReadFileResult.NotFound});
    if (!this.#downloadedRemoteFiles.has(mediaUri)) {
      if (!downloadIfMissing) return Promise.resolve({result: ReadFileResult.NotFound});
      this.#downloadedRemoteFiles.add(mediaUri);
    }
    const blob = new Blob([svg], {type: 'image/svg+xml'});
    return Promise.resolve({
      result: ReadFileResult.Success,
      fileName: 'demo-picture.svg',
      stream: {
        stream: () => Promise.resolve(blob.stream()),
        arrayBuffer: () => blob.arrayBuffer(),
      },
    });
  }

  async saveFile(streamReference: Blob | ArrayBuffer | Uint8Array, metadata: ILcmFileMetadata): Promise<IUploadFileResponse> {
    const blob = streamReference instanceof Blob
      ? streamReference
      : new Blob([streamReference as BlobPart], {type: metadata.mimeType});
    // The demo stands in for the server, so it enforces the same 10 MB limit the real
    // backend does — exercising the client's TooBig handling without a backend.
    if (blob.size > DEMO_FILE_SIZE_LIMIT) {
      return {result: UploadFileResult.TooBig};
    }
    // Same filename and content as an earlier upload: report AlreadyExists and hand back the
    // existing mediaUri (as the real backend does) so the caller can point a new Picture at it.
    const existing = this.#uploadedFilenames.get(metadata.filename);
    const existingBlob = existing ? this.#uploadedFiles.get(existing) : undefined;
    if (existing && existingBlob && await blobsEqual(existingBlob, blob)) {
      return {result: UploadFileResult.AlreadyExists, mediaUri: existing};
    }
    const mediaUri = `demo-upload/${randomId()}`;
    this.#uploadedFiles.set(mediaUri, blob);
    this.#uploadedFilenames.set(metadata.filename, mediaUri);
    return {result: UploadFileResult.SavedLocally, mediaUri};
  }
}

async function blobsEqual(a: Blob, b: Blob): Promise<boolean> {
  if (a.size !== b.size) return false;
  const bytesA = new Uint8Array(await a.arrayBuffer());
  const bytesB = new Uint8Array(await b.arrayBuffer());
  return bytesA.every((byte, i) => byte === bytesB[i]);
}
