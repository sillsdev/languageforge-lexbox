import {describe, expect, it} from 'vitest';
import {buildPluginPrompt, pluginChangeSection, pluginTaskSection} from './plugin-prompt';
import type {IMiniLcmJsInvokable} from '$lib/dotnet-types';

const api = {
  getWritingSystems: () => Promise.resolve({
    vernacular: [{wsId: 'seh', name: 'Sena', isAudio: false}],
    analysis: [{wsId: 'en', name: 'English', isAudio: false}],
  }),
  getPartsOfSpeech: () => Promise.resolve([{id: 'p1', name: {en: 'Noun'}}]),
  getSemanticDomains: () => Promise.resolve([{id: 'd1', code: '1.1', name: {en: 'Sky'}}]),
  countEntries: () => Promise.resolve(1583),
} as unknown as IMiniLcmJsInvokable;

const project = {projectName: 'Test Project', projectCode: 'test'};

describe('buildPluginPrompt options', () => {
  it('defaults: writes allowed, mobile required, project-specific, offline, no cultural section', async () => {
    const p = await buildPluginPrompt(api, project);
    expect(p).toContain('fwlite.createEntry');
    expect(p).toContain('fwlite.applyChanges');
    expect(p).toContain('## This project');
    expect(p).toContain('360px');
    expect(p).toContain('No network access');
    expect(p).not.toContain('## Cultural sensitivity');
    expect(p).not.toContain('Read-only plugin');
    expect(p).toContain('No direct microphone or camera');
    expect(p).toContain('fwlite.recordAudio');
    expect(p).toContain('fwlite.startRecording');
    expect(p).toContain('fwlite.capturePhoto');
    expect(p).not.toContain('MediaRecorder');
  });

  it('allowEdits off omits the writing + file-saving sections and states read-only', async () => {
    const p = await buildPluginPrompt(api, project, {allowEdits: false});
    expect(p).toContain('Read-only plugin');
    expect(p).toContain('No microphone or camera');
    expect(p).not.toContain('fwlite.recordAudio');
    expect(p).not.toContain('fwlite.createEntry');
    expect(p).not.toContain('fwlite.applyChanges');
    expect(p).not.toContain('fwlite.saveFile');
  });

  it('internet allows network access', async () => {
    const p = await buildPluginPrompt(api, project, {internet: true});
    expect(p).toContain('Internet is allowed');
    expect(p).not.toContain('No network access');
    expect(p).toContain('<meta name="fwlite-plugin-permissions" content="edit internet">');
  });

  it('the skeleton declares exactly the permissions the options imply', async () => {
    expect(await buildPluginPrompt(api, project))
      .toContain('<meta name="fwlite-plugin-permissions" content="edit">');
    expect(await buildPluginPrompt(api, project, {allowEdits: false}))
      .not.toContain('<meta name="fwlite-plugin-permissions"');
    expect(await buildPluginPrompt(api, project, {allowEdits: false, internet: true}))
      .toContain('<meta name="fwlite-plugin-permissions" content="internet">');
  });

  it('documents the conflict contract and the requires meta', async () => {
    const p = await buildPluginPrompt(api, project);
    expect(p).toContain(`error.code === 'conflict'`);
    expect(p).toContain('fwlite-plugin-requires');
    expect(p).toContain('capabilities.comments');
    expect(p).toContain('capabilities.history');
  });

  it('mobile off softens the layout requirement', async () => {
    const p = await buildPluginPrompt(api, project, {mobile: false});
    expect(p).not.toContain('360px');
    expect(p).toContain('target desktop/tablet');
  });

  it('non-project-specific asks for a portable plugin and drops the project section', async () => {
    const p = await buildPluginPrompt(api, project, {projectSpecific: false});
    expect(p).toContain('Make it portable');
    expect(p).not.toContain('## This project');
  });

  it('cultural sensitivity adds its section', async () => {
    const p = await buildPluginPrompt(api, project, {culturalSensitivity: true});
    expect(p).toContain('## Cultural sensitivity');
  });

  it('body leaves the task section to pluginTaskSection', async () => {
    const p = await buildPluginPrompt(api, project);
    expect(p).not.toContain('What I want the plugin to do');
  });
});

describe('pluginTaskSection', () => {
  it('splices a supplied description in verbatim', () => {
    const s = pluginTaskSection('  A verb-conjugation drill  ');
    expect(s).toContain('## What I want the plugin to do');
    expect(s).toContain('A verb-conjugation drill');
    expect(s).not.toContain('REPLACE THIS PARAGRAPH');
  });

  it('falls back to the placeholder when empty', () => {
    expect(pluginTaskSection('   ')).toContain('REPLACE THIS PARAGRAPH');
  });
});

describe('pluginChangeSection', () => {
  const currentHtml = '<!DOCTYPE html><html><head><title>Gaps</title></head><body>```not a fence end```</body></html>';

  it('carries the setup body, the current HTML and the requested change', async () => {
    const prompt = `${await buildPluginPrompt(api, project)}\n\n${pluginChangeSection(currentHtml, 'Add a filter for entries with no audio')}`;
    expect(prompt).toContain('fwlite.getEntries');
    expect(prompt).toContain('## This project');
    expect(prompt).toContain(currentHtml);
    expect(prompt).toContain('Add a filter for entries with no audio');
    expect(prompt).toContain('WHOLE updated file');
  });

  it('fences the HTML so a triple backtick inside it cannot end the block', () => {
    const section = pluginChangeSection(currentHtml, 'x');
    expect(section).toContain('````html\n' + currentHtml + '\n````');
  });

  it('uses a placeholder when no change was described', () => {
    expect(pluginChangeSection(currentHtml, '  ')).toContain('REPLACE THIS PARAGRAPH');
  });
});
