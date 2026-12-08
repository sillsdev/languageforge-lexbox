<script lang="ts">
  import ResponsiveDialog from '$lib/components/responsive-dialog/responsive-dialog.svelte';
  import {Button} from '$lib/components/ui/button';
  import {t} from 'svelte-i18n-lingui';
  import {useViewService} from '../view-service.svelte';
  import {FW_CLASSIC_VIEW, FW_LITE_VIEW} from '../view-data';
  import {Badge} from '$lib/components/ui/badge';
  import CreateCustomViewDialog from './CreateCustomViewDialog.svelte';
  import EditCustomViewDialog from './EditCustomViewDialog.svelte';
  import {useDialogsService} from '$lib/services/dialogs-service';
  import {useCustomViewService} from '$project/data/custom-view-service.svelte';
  import {ViewBase, type ICustomView} from '$lib/dotnet-types';
  import {useBackHandler} from '$lib/utils/back-handler.svelte';

  interface Props {
    open: boolean;
  }

  let {open = $bindable()}: Props = $props();
  const customViewService = useCustomViewService();
  const viewService = useViewService();
  const dialogsService = useDialogsService();

  const customViews = $derived(customViewService.current);

  let createOpen = $state(false);
  let editOpen = $state(false);
  let editValue = $state<ICustomView | undefined>(undefined);

  const subDialogOpen = $derived(createOpen || editOpen);
  // We close the "manage" dialog if a "sub" dialog is open, because
  // the sub dialog appears behind the "manage" drawer on mobile.
  // We also happen to get more elegant animations this way.
  const manageOpen = $derived(open && !subDialogOpen);
  useBackHandler({addToStack: () => open, onBack: () => open = false, key: 'manage-custom-views-dialog'});

  function openEdit(view: ICustomView) {
    editValue = structuredClone($state.snapshot(view));
    editOpen = true;
  }

  let usedViewId = $state<string>();
  // Derived, so it empties when another view becomes current (create, delete).
  const status = $derived(
    usedViewId === viewService.currentView.id ? $t`Now using ${viewService.currentView.name}` : '',
  );

  function use(view: ICustomView, useButton: HTMLElement) {
    // The Use button is about to be replaced by the Current badge.
    useButton.closest('li')?.querySelector<HTMLElement>('[data-edit-view]')?.focus();
    viewService.selectView(view.id);
    usedViewId = view.id;
  }

  // Use hands focus to Edit, so an Enter still held down from Use would open the editor.
  function ignoreHeldEnter(e: KeyboardEvent) {
    if (e.repeat && e.key === 'Enter') e.preventDefault();
  }

  async function onCreate(result: ICustomView) {
    const created = await customViewService.add(result);
    viewService.selectView(created.id);
  }

  async function onDelete(view: ICustomView) {
    const shouldDelete = await dialogsService.promptDelete($t`Custom view`, view.name);
    if (!shouldDelete) return;
    await customViewService.delete(view.id);
  }

  async function onSave(result: ICustomView) {
    if (!result.id) throw new Error('Edited custom view missing ID');
    if (result.id !== editValue?.id) throw new Error('Custom view IDs don\'t match')
    await customViewService.update(result);
  }
</script>

<ResponsiveDialog open={manageOpen} onOpenChange={(v) => { if (!v) open = false; }} title={$t`Manage Custom Views`} contentProps={{class: 'max-w-lg'}}>
  <div class="space-y-3">
    <div class="sr-only" role="status">{status}</div>
    <div class="flex items-center justify-between gap-x-4 gap-y-2 max-sm:flex-col max-sm:items-stretch">
      <p class="text-sm text-muted-foreground">{$t`Custom views are shared with everyone in this project. Each person chooses which view they use.`}</p>
      <Button icon="i-mdi-plus" class="shrink-0" onclick={() => createOpen = true}>
        {$t`New Custom View`}
      </Button>
    </div>

    {#if customViews.length === 0}
      <p class="text-sm text-muted-foreground">{$t`No custom views yet. Create one to choose which fields and writing systems are shown.`}</p>
    {:else}
      <ul class="space-y-2">
        {#each customViews as view (view.id)}
          <li class="flex items-center gap-1 rounded-md border py-2 ps-3 pe-2">
            <div class="min-w-0 grow">
              <div class="text-sm font-medium max-sm:line-clamp-2 sm:truncate" title={view.name}>{view.name}</div>
              <div class="truncate text-xs text-muted-foreground">
                {$t`Based on ${view.base === ViewBase.FieldWorks ? FW_CLASSIC_VIEW.name : FW_LITE_VIEW.name}`}
              </div>
            </div>
            {#if view.id === viewService.currentView.id}
              <Badge variant="secondary" class="mx-1">{$t`Current`}</Badge>
            {:else}
              <Button
                variant="outline"
                size="sm"
                class="mx-1 shrink-0"
                title={$t`Use ${view.name}`}
                aria-label={$t`Use ${view.name}`}
                onclick={(e) => use(view, e.currentTarget)}
              >
                {$t`Use`}
              </Button>
            {/if}
            <Button
              variant="ghost"
              size="icon"
              icon="i-mdi-pencil"
              data-edit-view
              title={$t`Edit ${view.name}`}
              aria-label={$t`Edit ${view.name}`}
              onkeydown={ignoreHeldEnter}
              onclick={() => openEdit(view)}
            />
            <Button
              variant="ghost"
              size="icon"
              class="hover:bg-destructive/20! hover:text-destructive"
              icon="i-mdi-trash-can-outline"
              title={$t`Delete ${view.name}`}
              aria-label={$t`Delete ${view.name}`}
              onclick={() => void onDelete(view)}
            />
          </li>
        {/each}
      </ul>
    {/if}
  </div>
</ResponsiveDialog>

<CreateCustomViewDialog bind:open={createOpen} {onCreate} />

{#if editValue}
  <EditCustomViewDialog bind:open={editOpen} value={editValue} {onSave} />
{/if}
