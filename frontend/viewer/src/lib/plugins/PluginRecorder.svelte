<script lang="ts">
  import {tick} from 'svelte';
  import * as Recorder from '$lib/components/audio/recorder';
  import type {RecorderRootStateProps} from '$lib/components/audio/recorder/recorder.svelte';
  import {convertToFlac, recordingToFile} from '$lib/components/audio/recording-file';

  let container = $state<HTMLElement>();
  let controls = $state<RecorderRootStateProps>();
  let onComplete: ((blob: Blob) => void) | undefined;

  export async function start(): Promise<void> {
    await tick();
    if (!controls) throw new Error('Recorder is not ready');
    await controls.onStartRecording();
  }

  /** Resolves to the recording in the format the app stores audio in. */
  export async function stop(): Promise<File> {
    if (!controls?.recording) throw new Error('Not recording');
    const recorded = new Promise<Blob>(resolve => onComplete = resolve);
    controls.onStopRecording();
    return await convertToFlac(recordingToFile(await recorded));
  }
</script>

<!-- The recorder needs somewhere to draw its waveform; the recording badge is what the user sees. -->
<div bind:this={container} class="sr-only" aria-hidden="true"></div>
<Recorder.Root {container} bind:controls onRecordingComplete={(blob) => onComplete?.(blob)} />
