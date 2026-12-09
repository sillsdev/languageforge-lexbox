<script lang="ts">
  import * as Command from '$lib/components/ui/command';
  import * as Popover from '$lib/components/ui/popover';
  import {Button} from '$lib/components/ui/button';
  import {Icon} from '$lib/components/ui/icon';
  import {cn} from '$lib/utils';
  import {t} from 'svelte-i18n-lingui';
  import {tick} from 'svelte';
  import flexLogo from '$lib/assets/flex-logo.png';
  import FwLiteLogo from '$lib/components/FwLiteLogo.svelte';
  import {useProjectsService} from '$lib/services/service-provider';
  import {resource} from 'runed';
  import type {IProjectModel} from '$lib/dotnet-types';
  import ProjectTitle from '../home/ProjectTitle.svelte';
  import {useProjectContext} from '$project/project-context.svelte';
  import {useFeatures} from '$lib/services/feature-service';
  import {mergeProps} from 'bits-ui';

  let { onSelect }: {
    onSelect: (project: IProjectModel) => void;
  } = $props();
  const projectContext = useProjectContext();
  const features = useFeatures();
  const readonly = $derived(projectContext.featuresLoaded && !features.write);
  const projectName = $derived(projectContext.projectName);
  const isCrdt = $derived(projectContext.projectType === 'crdt');
  const projectsService = useProjectsService();
  const projectsResource = resource(() => projectsService, async (projectsService) => {
      const projects = await projectsService.localProjects();
      return projects.flatMap((project) => {
        if (project.fwdata && project.crdt) {
          return [
            { ...project, fwdata: false },
            { ...project, crdt: false }
          ];
        }
        return [project];
      })
      // same order as the home screen: FW Lite projects first, then classic FieldWorks ones
      .sort((a, b) => Number(b.crdt) - Number(a.crdt) || a.name.localeCompare(b.name));
  }, {lazy: true});
  const crdtProjects = $derived(projectsResource.current?.filter((p) => p.crdt) ?? []);
  const fwdataProjects = $derived(projectsResource.current?.filter((p) => !p.crdt) ?? []);

  let open = $state(false);
  let triggerRef = $state<HTMLButtonElement | null>(null);
  let search = $state('');

  function isCurrentProject(project: IProjectModel): boolean {
    return project.crdt === isCrdt && project.code === projectContext.projectCode;
  }

  function itemValue(project: IProjectModel): string {
    return `${project.name}-${project.code}-${project.crdt}`;
  }

  const currentItemValue = $derived.by(() => {
    const current = projectsResource.current?.find(isCurrentProject);
    return current ? itemValue(current) : undefined;
  });

  // Simulate loading delay
  function handleOpen(isOpen: boolean) {
    open = isOpen;
    if (isOpen) search = '';
    if (isOpen && !projectsResource.current) {
      void projectsResource.refetch();
    }
  }

  function handleSelect(project: IProjectModel) {
    if (!isCurrentProject(project)) onSelect(project);
    closeAndFocusTrigger();
  }

  // We want to refocus the trigger button when the user selects
  // an item from the list so users can continue navigating the
  // rest of the form with the keyboard.
  function closeAndFocusTrigger() {
    open = false;
    void tick().then(() => {
      triggerRef?.focus();
    });
  }
</script>

{#snippet projectIcon(isCrdt: boolean)}
  {#if isCrdt}
    <FwLiteLogo />
  {:else}
    <Icon src={flexLogo} alt={$t`FieldWorks logo`} />
  {/if}
{/snippet}

{#snippet projectItem(project: IProjectModel)}
  <Command.Item
    value={itemValue(project)}
    onSelect={() => handleSelect(project)}
    class="cursor-pointer"
  >
    {@render projectIcon(project.crdt)}
    <ProjectTitle {project} />
    {#if isCurrentProject(project)}
      <Icon icon="i-mdi-check" class="ml-auto text-foreground" />
      <span class="sr-only">{$t`Current`}</span>
    {/if}
  </Command.Item>
{/snippet}

<Popover.Root bind:open onOpenChange={handleOpen}>
  <Popover.Trigger bind:ref={triggerRef} title={projectName}>
    {#snippet child({ props })}
      <Button
        variant="ghost"
        role="combobox"
        aria-expanded={open}
        disabled={projectContext.inParatext}
        {...mergeProps(props, {class: 'flex-auto justify-between overflow-hidden gap-0 paratext:opacity-100! h-12 md:h-10'})}
      >
        <div class="flex items-center gap-2 overflow-hidden">
          {@render projectIcon(isCrdt)}
          <span class="x-ellipsis">
            {projectName}
          </span>
          {#if readonly}
            <Icon icon="i-mdi-lock-outline" class="size-4 shrink-0 opacity-60" title={$t`Read-only`} aria-label={$t`Read-only`} />
          {/if}
        </div>
        <Icon
          icon="i-mdi-chevron-down"
          class={cn('ml-2 size-4 shrink-0 opacity-50 paratext:hidden', open && 'rotate-180')}
        />
      </Button>
    {/snippet}
  </Popover.Trigger>
  <Popover.Content class="w-full p-0 min-w-56" align="start">
    <!-- Command only reads its starting value on mount, so remount it once the projects load -->
    {#key projectsResource.current}
      <Command.Root value={currentItemValue}>
        <Command.Input bind:value={search} autofocus placeholder={$t`Search Dictionaries`} />
        <Command.List>
          {#if projectsResource.loading}
            <Command.Loading>
              <div class="flex items-center justify-center p-4">
                <Icon icon="i-mdi-loading" class="size-4 animate-spin" />
                <span class="ml-2">{$t`Loading Dictionaries...`}</span>
              </div>
            </Command.Loading>
          {:else}
            <Command.Empty>{$t`No Dictionaries found`}</Command.Empty>
            {#each crdtProjects as project (project)}
              {@render projectItem(project)}
            {/each}
            {#if crdtProjects.length && fwdataProjects.length}
              <Command.Separator class="my-1" />
            {/if}
            {#each fwdataProjects as project (project)}
              {@render projectItem(project)}
            {/each}
          {/if}
        </Command.List>
      </Command.Root>
    {/key}
  </Popover.Content>
</Popover.Root>
