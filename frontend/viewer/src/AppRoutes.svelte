<script lang="ts">
  import {setupGlobalErrorHandlers} from '$lib/errors/global-errors';
  import {navigate, Route, Router, useLocation} from 'svelte-routing';
  import DotnetProjectView from './DotnetProjectView.svelte';
  import HomeView from './home/HomeView.svelte';
  import {initRootLocation} from '$lib/services/root-location-service';
  import {trackUrl} from './url-tracker';
  import {initAppStorage} from '$lib/storage';

  const url = '';

  setupGlobalErrorHandlers();
  const appStorage = initAppStorage();
  trackUrl(appStorage);
  initRootLocation(useLocation());
  type HarmonyProjectParams = { code: string };
  type FwdataParams = { name: string };
  // Loaded on demand: both pull in the demo project's entry data, which would otherwise sit in every user's heap.
  const loadTestProjectView = () => import('./TestProjectView.svelte');
  const loadSandbox = () => import('$lib/sandbox/Sandbox.svelte');
</script>

<Route path="/project/:code/*" >
  {#snippet children({ params }: { params: HarmonyProjectParams })}
    <Router {url}>
      {#key params.code}
        <DotnetProjectView code={params.code} type="crdt" />
      {/key}
    </Router>
  {/snippet}
</Route>
<Route path="/fwdata/:name/*" >
  {#snippet children({ params }: { params: FwdataParams })}
    <Router {url}>
      {#key params.name}
        <DotnetProjectView code={params.name} type="fwdata" />
      {/key}
    </Router>
  {/snippet}
</Route>
<Route path="/paratext/project/:code/*" >
  {#snippet children({ params }: { params: HarmonyProjectParams })}
    <Router {url}>
      {#key params.code}
        <DotnetProjectView code={params.code} type="crdt" paratext />
      {/key}
    </Router>
  {/snippet}
</Route>
<Route path="/paratext/fwdata/:name/*" >
  {#snippet children({ params }: { params: FwdataParams })}
    <Router {url}>
      {#key params.name}
        <DotnetProjectView code={params.name} type="fwdata" paratext />
      {/key}
    </Router>
  {/snippet}
</Route>
<Route path="/testing/project-view/*">
  <Router {url}>
    {#await loadTestProjectView() then {default: TestProjectView}}
      <TestProjectView />
    {/await}
  </Router>
</Route>
<Route path="/">
  <HomeView />
</Route>
<Route path="/sandbox">
  {#await loadSandbox() then {default: Sandbox}}
    <Sandbox />
  {/await}
</Route>
<Route path="/*">
  {setTimeout(() => navigate('/', { replace: true }))}
</Route>
