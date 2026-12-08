<script lang="ts">
  import {t} from 'svelte-i18n-lingui';
  import {Button} from '$lib/components/ui/button';
  import * as Dialog from '$lib/components/ui/dialog';
  import {usePlatformFeaturesService} from '$lib/services/platform-features-service';
  import {ACCEPTED_PICTURE_TYPES, uniqueUploadFilename} from '$lib/entry-editor/field-editors/picture-formats';
  import {convertPicture, MAX_PICTURE_BYTES, tooBigPictureMessage} from '$lib/entry-editor/field-editors/picture-actions';
  import {useBackHandler} from '$lib/utils/back-handler.svelte';
  import {watch} from 'runed';
  import CaptureRequestHeading from './CaptureRequestHeading.svelte';

  interface Props {
    open: boolean;
    pluginName: string;
    label?: string;
    /** Expected to close the dialog. */
    onPicked: (picture: File) => void;
  }

  let {open = $bindable(), pluginName, label, onPicked}: Props = $props();

  const platformFeatures = usePlatformFeaturesService();
  let fileInput = $state<HTMLInputElement>();
  let busy = $state(false);
  let error = $state<string>();

  useBackHandler({addToStack: () => open, onBack: () => (open = false), key: 'plugin-photo-dialog'});
  watch(() => open, () => {
    error = undefined;
  });

  async function use(picture: File) {
    busy = true;
    error = undefined;
    try {
      // convertPicture has already told the user why it failed.
      const converted = await convertPicture(picture).catch(() => undefined);
      if (!converted) return;
      // Caught here, while the user can still pick another, rather than after they approve the write.
      if (converted.size > MAX_PICTURE_BYTES) {
        error = tooBigPictureMessage(converted);
        return;
      }
      onPicked(new File([converted], uniqueUploadFilename(converted.name), {type: converted.type}));
    } finally {
      busy = false;
    }
  }

  async function onFileSelected(event: Event & {currentTarget: HTMLInputElement}) {
    const input = event.currentTarget;
    const picture = input.files?.[0];
    // Reset the input so picking the same file again re-triggers `change`.
    input.value = '';
    if (picture) await use(picture);
  }

  async function takePicture() {
    busy = true;
    let result;
    try {
      result = await platformFeatures.service.captureImage();
    } finally {
      busy = false;
    }
    if (result) await use(new File([await result.image.arrayBuffer()], result.fileName, {type: result.contentType}));
  }
</script>

<Dialog.Root bind:open>
  <Dialog.DialogContent class="sm:max-w-md">
    <Dialog.DialogHeader>
      <Dialog.DialogTitle>{$t`Add picture`}</Dialog.DialogTitle>
    </Dialog.DialogHeader>
    <CaptureRequestHeading {pluginName} {label} />
    <div class="flex flex-col gap-2 sm:flex-row">
      <Button variant="outline" class="grow" icon="i-mdi-image" loading={busy} disabled={busy} onclick={() => fileInput?.click()}>
        {$t`Choose file`}
      </Button>
      {#if platformFeatures.features.supportsImageCapture}
        <Button variant="outline" class="grow" icon="i-mdi-camera" disabled={busy} onclick={() => void takePicture()}>
          {$t`Camera`}
        </Button>
      {/if}
    </div>
    {#if error}
      <p class="text-sm text-destructive" role="alert">{error}</p>
    {/if}
    <Dialog.DialogFooter>
      <Button variant="secondary" onclick={() => (open = false)}>{$t`Cancel`}</Button>
    </Dialog.DialogFooter>
    <input bind:this={fileInput} type="file" accept={ACCEPTED_PICTURE_TYPES} onchange={onFileSelected} class="hidden" />
  </Dialog.DialogContent>
</Dialog.Root>
