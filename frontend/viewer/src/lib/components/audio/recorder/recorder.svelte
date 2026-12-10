<script lang="ts" module>
  import {Context} from 'runed';

  export type RecorderRootStateProps = {
    onStartRecording: () => Promise<void>;
    onStopRecording: () => void;
    recording: boolean;
  };

  const recorderRootContext = new Context<RecorderRootStateProps>('Recorder.Root');

  export function useRecorderRoot(props: RecorderRootStateProps): RecorderRootStateProps {
    return recorderRootContext.set(props);
  }

  type RecorderTriggerStateProps = RecorderRootStateProps;

  export function useRecorderTrigger(): RecorderTriggerStateProps {
    return recorderRootContext.get();
  }
</script>

<script lang="ts">
  import {onDestroy, type Snippet} from 'svelte';
  import type WaveSurfer from 'wavesurfer.js';
  import RecordPlugin from 'wavesurfer.js/dist/plugins/record.esm.js';
  import {watch} from 'runed';
  import {useWaveSurfer} from '../wavesurfer/wavesurfer-utils';

  type Props = {
    container: string | HTMLElement | undefined;
    children?: Snippet;
    /** For a parent that drives the recorder itself instead of through a Trigger. */
    controls?: RecorderRootStateProps;
    recording?: boolean;
    duration?: number;
    onRecordingStart?: () => void;
    onRecordingStop?: () => void;
    onRecordingComplete?: (blob: Blob) => void;
  };

  let {
    recording = $bindable(false),
    duration = $bindable(),
    container,
    onRecordingStart,
    onRecordingStop,
    onRecordingComplete,
    children,
    controls = $bindable(),
  }: Props = $props();

  controls = useRecorderRoot({
    onStartRecording: async () => {
      if (!recorder) throw new Error('Plugin not initialized');
      if (recorder.isRecording()) throw new Error('Plugin already recording');
      if (recording) throw new Error("Component thinks it's already recording");

      // The alternative to prepareMic() could be to activate the mic
      // and then give it time to "settle" (e.g. to avoid initial crackle)
      // await navigator.mediaDevices.getUserMedia({ audio: true });
      // await delay(300);

      // Not using any browser recording features (e.g. echoCancellation, noiseSuppression, autoGainControl)
      // because ffmpeg can do that better
      const starting = recorder;
      await starting.startRecording();
      // A reset during the await can't stop a mic that isn't open yet, so this start closes it.
      if (recorder !== starting) {
        starting.stopMic();
        throw new Error('The recorder was closed');
      }
      recording = true;
      onRecordingStart?.();

      // the recorder has taken over, so we don't need our stream anymore
      cleanUpStream();
    },
    onStopRecording: () => {
      if (!recorder || !recorder.isRecording()) return;
      if (!recording) throw new Error("Component thinks it's not recording");

      recorder.stopRecording();
      recording = false;
      onRecordingStop?.();
    },
    get recording() {
      return recording;
    },
  });

  let wavesurfer: WaveSurfer | undefined;
  let recorder: RecordPlugin | undefined;
  let micActivatorStreamPromise: Promise<MediaStream> | undefined;

  watch(
    () => container,
    (newContainer) => {
      reset();
      if (newContainer) {
        initRecorder(newContainer);
      }
    },
  );

  onDestroy(() => {
    reset();
  });

  function reset() {
    duration = 0;
    recorder?.stopMic();
    recorder?.destroy();
    recorder = undefined;
    wavesurfer?.destroy();
    wavesurfer = undefined;
    cleanUpStream();
  }

  function onRecordingEnd(blob: Blob) {
    onRecordingComplete?.(blob);
  }

  async function prepareMic() {
    cleanUpStream();
    // Request access/activate mic early so it's ready on demand and there's no initial crackle
    // Note: I don't think any browser enforces getUserMedia() to be called in the context of a user gesture
    // except when the user has previously denied access, in which case this could be sub-optimal

    // assign the promise before we wait for it so onDestroy can always see it
    micActivatorStreamPromise = navigator.mediaDevices.getUserMedia({audio: true});
    await micActivatorStreamPromise;
  }

  function cleanUpStream() {
    void micActivatorStreamPromise?.then((stream) => {
      stream.getTracks().forEach((track) => track.stop());
    });
    micActivatorStreamPromise = undefined;
  }

  function initRecorder(container: string | HTMLElement) {
    void prepareMic();

    wavesurfer = useWaveSurfer({
      container,
    });

    if (wavesurfer.options.barWidth) {
      wavesurfer.setOptions({
        // prevents a weird gap on the right side of the waveform
        width: `calc(100% + ${wavesurfer.options.barWidth}px)`,
      });
    }

    recorder = wavesurfer.registerPlugin(
      RecordPlugin.create({
        renderRecordedAudio: false,
        scrollingWaveform: true,
        scrollingWaveformWindow: 3,
      }),
    );

    const current = recorder;
    // RecordPlugin.destroy() closes an open mic's AudioContext twice, and the second close rejects.
    // stopMic() first closes it once; useWaveSurfer destroys wavesurfer (and so this plugin) on unmount.
    wavesurfer.on('destroy', () => current.stopMic());
    // A recording cut off by reset() still ends afterwards; nobody is waiting for it.
    recorder.on('record-end', (blob) => {
      if (recorder !== current) return;
      // Also reached when the recording ends without onStopRecording, e.g. the mic is unplugged.
      recording = false;
      onRecordingEnd(blob);
    });
    recorder.on('record-progress', (time) => (duration = time));
  }
</script>

{@render children?.()}
