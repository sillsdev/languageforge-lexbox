import {afterEach, describe, expect, it, vi} from 'vitest';
import {mount, unmount} from 'svelte';
import {DotnetService} from '$lib/dotnet-types';
import type {IProjectServicesProvider} from '$lib/dotnet-types/generated-types/FwLiteShared/Services/IProjectServicesProvider';
import {setupServiceProvider} from '$lib/services/service-provider';
import {setupBrowserAppServices} from '$lib/services/browser-app-services';
import DotnetProjectView from './DotnetProjectView.svelte';

// The real project view needs a whole project; only what DotnetProjectView renders around it matters here.
vi.mock('./ProjectView.svelte', () => ({default: () => {}}));

describe('DotnetProjectView', () => {
  let view: ReturnType<typeof mount> | undefined;
  afterEach(async () => {
    if (view) await unmount(view);
    document.body.innerHTML = '';
  });

  it.each(['crdt', 'fwdata'] as const)('shows "Project not found" for a %s project that no longer exists', async (type) => {
    setupServiceProvider();
    setupBrowserAppServices();
    window.lexbox.ServiceProvider.setService(DotnetService.ProjectServicesProvider, {
      tryGetCrdtProjectName: () => Promise.resolve(undefined),
      openCrdtProject: () => Promise.resolve(undefined),
      openFwDataProject: () => Promise.resolve(undefined),
    } as Partial<IProjectServicesProvider> as IProjectServicesProvider);

    view = mount(DotnetProjectView, {target: document.body, props: {code: 'deleted-project', type}});

    await vi.waitFor(() => expect(document.body.textContent).toContain('Project not found'));
    expect(document.body.querySelector('button')?.textContent).toContain('Go to home page');
  });
});
