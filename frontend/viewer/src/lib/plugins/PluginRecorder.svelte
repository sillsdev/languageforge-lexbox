<script lang="ts">
  import {onDestroy, tick} from 'svelte';
  import * as Recorder from '$lib/components/audio/recorder';
  import type {RecorderRootStateProps} from '$lib/components/audio/recorder/recorder.svelte';
  import {recordingToFile} from '$lib/components/audio/recording-file';

  let {onEnded}: {onEnded?: () => void} = $props();

  let container = $state<HTMLElement>();
  let controls = $state<RecorderRootStateProps>();
  // The recorder can end a take on its own (e.g. the microphone goes away), before stop() asks.
  let ended: Blob | undefined;
  let waiting: {resolve: (blob: Blob) => void; reject: (error: Error) => void} | undefined;

  function onComplete(blob: Blob) {
    if (waiting) waiting.resolve(blob);
    else {
      ended = blob;
      onEnded?.();
    }
    waiting = undefined;
  }

  onDestroy(() => {
    waiting?.reject(new Error('The recorder was closed'));
    waiting = undefined;
  });

  export async function start(): Promise<void> {
    await tick();
    if (!controls) throw new Error('Recorder is not ready');
    ended = undefined;
    await controls.onStartRecording();
  }

  /** Resolves once the recorder has let go of the take, before it's converted. */
  export async function stop(): Promise<File> {
    if (ended) {
      const blob = ended;
      ended = undefined;
      return recordingToFile(blob);
    }
    if (!controls?.recording) throw new Error('Not recording');
    const recorded = new Promise<Blob>((resolve, reject) => waiting = {resolve, reject});
    controls.onStopRecording();
    return recordingToFile(await recorded);
  }
</script>

<!-- The recorder needs somewhere to draw its waveform; the recording badge is what the user sees. -->
<div bind:this={container} class="sr-only" aria-hidden="true"></div>
<Recorder.Root {container} bind:controls onRecordingComplete={onComplete} />
