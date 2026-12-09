import {expect, test} from '@playwright/test';
import {DemoProjectPage} from './demo-project.page';
import {ViewBase} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ViewBase';

// Chromium fires blur synchronously when the focused element leaves the DOM. For a field Svelte removes
// in an {#if} or {#each} update, the blur commit then ran inside that update and threw state_unsafe_mutation.
test('a rich-text field removed while focused and unsaved commits without an error', async ({page}) => {
  const pageErrors: string[] = [];
  page.on('pageerror', (error) => {
    // harmless, and the app's global error handler ignores it too
    if (!error.message.includes('ResizeObserver loop')) pageErrors.push(error.message);
  });
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();

  const view = await page.evaluate((base) => window.__PLAYWRIGHT_UTILS__.addCustomView({
    id: crypto.randomUUID(),
    name: 'With note',
    base,
    entryFields: [{fieldId: 'lexemeForm'}, {fieldId: 'note'}],
    senseFields: [{fieldId: 'gloss'}],
    exampleFields: [{fieldId: 'sentence'}],
  }), ViewBase.FwLite);
  await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).first().click();
  await page.getByRole('radio', {name: 'With note (Lite)'}).click();
  await page.keyboard.press('Escape');

  const entryId = await projectPage.api.getEntryIdAtIndex(1);
  await projectPage.entriesList.selectEntryByIndex(1);
  await projectPage.entryView.waitForEntryLoaded();

  const marker = `unsaved-${Date.now().toString().slice(-6)}`;
  const firstNote = page.locator('[data-field-id="note"] [contenteditable="true"]').first();
  // pinned by id: once its writing system is gone, "first" would be the next one
  const note = page.locator(`[id="${await firstNote.getAttribute('id')}"]`);
  await note.click();
  await note.pressSequentially(marker);

  // The view drops the field's writing system without the user touching anything, so nothing blurs the editor first
  await page.evaluate(async (view) => {
    const {analysis} = await window.__PLAYWRIGHT_UTILS__.demoApi.getWritingSystems();
    const [, ...others] = analysis.filter((ws) => !ws.isAudio);
    await window.__PLAYWRIGHT_UTILS__.updateCustomView({...view, analysis: others.map((ws) => ({wsId: ws.wsId}))});
  }, view);
  await expect(note).toHaveCount(0);

  expect(pageErrors).toEqual([]);
  await expect.poll(async () => JSON.stringify(await projectPage.api.getEntry(entryId))).toContain(marker);
});
