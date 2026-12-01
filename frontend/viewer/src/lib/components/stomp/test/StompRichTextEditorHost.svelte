<script lang="ts">
  import {initRootLocation} from '$lib/services/root-location-service';
  import type {IRichString} from '$lib/dotnet-types/generated-types/MiniLcm/Models/IRichString';
  import StompSafeLcmRichTextEditor from '../stomp-safe-lcm-rich-text-editor.svelte';

  type RootLocation = Parameters<typeof initRootLocation>[0];
  let {location, onchange}: {location: RootLocation; onchange: () => void} = $props();

  // svelte-ignore state_referenced_locally
  initRootLocation(location);
  let value: IRichString | undefined = $state({spans: [{text: 'hello', ws: 'en'}]});
</script>

<StompSafeLcmRichTextEditor bind:value {onchange} />
