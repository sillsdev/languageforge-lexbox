<script lang="ts">
  import {t} from 'svelte-i18n-lingui';
  import {useFwLiteConfig, useUpdateService} from '$lib/services/service-provider';
  import ResponsiveDialog from '$lib/components/responsive-dialog/responsive-dialog.svelte';
  import {watch} from 'runed';
  import DevContent from '$lib/layout/DevContent.svelte';
  import {type IAvailableUpdate, UpdateResult} from '$lib/dotnet-types/generated-types/FwLiteShared/AppUpdate';
  import {Icon} from '$lib/components/ui/icon';
  import UpdateDialogContent from './UpdateDialogContent.svelte';
  import {useEventBus} from '$lib/services/event-bus';
  import {FwEventType, type IAppUpdateProgressEvent} from '$lib/dotnet-types/generated-types/FwLiteShared/Events';
  import {downloadPageUrl, playStoreUrl, releaseNotesUrl} from './utils';
  import {FwLitePlatform} from '$lib/dotnet-types/generated-types/FwLiteShared/FwLitePlatform';
  import {Button} from '$lib/components/ui/button';
  import Anchor from '$lib/components/ui/anchor/anchor.svelte';

  let {open = $bindable()}: { open: boolean } = $props();
  const config = useFwLiteConfig();
  const updateService = useUpdateService();

  let checkPromise = $state<Promise<IAvailableUpdate | undefined>>();
  let installPromise = $state<Promise<UpdateResult>>();

  const eventBus = useEventBus();
  let downloadProgress = $state<{bytesDownloaded: number; bytesPerSecond: number}>();
  eventBus.onEventType<IAppUpdateProgressEvent>(FwEventType.AppUpdateProgress, event => {
    downloadProgress = {bytesDownloaded: event.bytesDownloaded, bytesPerSecond: event.bytesPerSecond};
  });

  // Play can lag the release feed, so on Android only Play's own prompt says whether an update is out.
  const updatesViaPlay = config.os === FwLitePlatform.Android;

  watch(() => open, () => {
    if (open && !updatesViaPlay) {
      // this is cached on the backend for a short time
      checkPromise = updateService.checkForUpdates();
    }
  });

  async function installUpdate(update: IAvailableUpdate) {
    downloadProgress = undefined;
    installPromise = updateService.applyUpdate(update);
    try {
      const updateResult = await installPromise;
      if (updateResult === UpdateResult.Success) {
        checkPromise = undefined;
      }
    } catch (error) {
      console.error('Error installing update:', error);
      throw error;
    }
  }

  function restartApp() {
    // On success this terminates the app and relaunches on the new version, so it never resolves.
    void updateService.restartToApplyUpdate();
  }

  const appVersion = config.appVersion;
</script>

<ResponsiveDialog bind:open title={$t`Updates`}>
  <div class="flex flex-col gap-4">
    <div>
      <p class="flex items-baseline gap-1">
        {$t`FieldWorks Lite version`}:
        <span class="font-semibold">{appVersion}</span>
      </p>
      <DevContent>
        <p class="flex items-baseline gap-1">
          {$t`Platform`}:
          <span class="font-semibold">{config.os}</span>
        </p>
      </DevContent>
    </div>

    {#if updatesViaPlay}
      <div class="flex items-center gap-4 p-4 rounded-lg bg-muted">
        <Icon icon="i-mdi-information" />
        <p>{$t`FieldWorks Lite gets its updates from Google Play.`}</p>
      </div>
      <Button href={playStoreUrl} target="_blank" rel="noopener noreferrer" class="w-full" icon="i-mdi-open-in-new">
        {$t`Open in Google Play`}
      </Button>
    {/if}

    <UpdateDialogContent
      {checkPromise}
      {installPromise}
      {installUpdate}
      {restartApp}
      {downloadProgress} />

    <div class="flex justify-center gap-3">
      <Anchor
        variant="text"
        class="text-sm"
        href={downloadPageUrl}
        target="_blank"
        rel="noopener noreferrer"
      >
        {$t`Download page`}
        <Icon icon="i-mdi-open-in-new" class="size-4" />
      </Anchor>
      <Anchor
        variant="text"
        class="text-sm"
        href={releaseNotesUrl}
        target="_blank"
        rel="noopener noreferrer"
      >
        {$t`Release notes`}
        <Icon icon="i-mdi-open-in-new" class="size-4" />
      </Anchor>
    </div>
  </div>
</ResponsiveDialog>
