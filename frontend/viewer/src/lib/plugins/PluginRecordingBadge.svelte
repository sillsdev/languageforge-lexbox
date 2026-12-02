<script lang="ts" module>
  export interface ActiveRecording {
    startedAt: number;
    maxSeconds: number;
    stop: () => void;
  }
</script>

<script lang="ts">
  import {t} from 'svelte-i18n-lingui';
  import {Badge} from '$lib/components/ui/badge';
  import {Button} from '$lib/components/ui/button';
  import {cn} from '$lib/utils';

  interface Props {
    recording: ActiveRecording;
    class?: string;
  }

  const {recording, class: className}: Props = $props();

  let now = $state(Date.now());
  $effect(() => {
    const timer = setInterval(() => now = Date.now(), 250);
    return () => clearInterval(timer);
  });
  const elapsed = $derived(Math.min(Math.max(Math.floor((now - recording.startedAt) / 1000), 0), recording.maxSeconds));
  const nearLimit = $derived(recording.maxSeconds - elapsed <= 10);

  function formatSeconds(seconds: number): string {
    return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
  }
</script>

<div class={cn('flex items-center gap-2', className)} data-testid="plugin-recording">
  <Badge variant="destructive" class="tabular-nums">
    <span class="size-2 rounded-full bg-current animate-pulse motion-reduce:animate-none"></span>
    <span class="max-sm:sr-only">{$t`Recording`}</span>
    <span aria-hidden="true">{formatSeconds(elapsed)}{nearLimit ? ` / ${formatSeconds(recording.maxSeconds)}` : ''}</span>
  </Badge>
  <Button variant="outline" size="sm" icon="i-mdi-stop" aria-label={$t`Stop recording`} onclick={recording.stop}>
    {$t`Stop`}
  </Button>
</div>
