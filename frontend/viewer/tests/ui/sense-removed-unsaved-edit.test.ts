import {expect, test, type Page} from '@playwright/test';
import {DemoProjectPage} from './demo-project.page';

function collectPageErrors(page: Page): string[] {
  const pageErrors: string[] = [];
  page.on('pageerror', (error) => {
    // harmless, and the app's global error handler ignores it too
    if (!error.message.includes('ResizeObserver loop')) pageErrors.push(error.message);
  });
  return pageErrors;
}

/** Entry 1 gets two senses, each with one example, with texts numbered by sense: definition-1, sentence-2... */
async function openEntryWithTwoSenses(page: Page): Promise<{projectPage: DemoProjectPage; entryId: string}> {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  const entryId = await projectPage.api.getEntryIdAtIndex(1);
  await page.evaluate(async (id) => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const before = (await api.getEntry(id))!;
    function sense(n: number) {
      const senseId = crypto.randomUUID();
      return {
        id: senseId,
        entryId: id,
        gloss: {en: `gloss-${n}`},
        definition: {en: {spans: [{text: `definition-${n}`, ws: 'en'}]}},
        partOfSpeechId: undefined,
        semanticDomains: [],
        exampleSentences: [{
          id: crypto.randomUUID(),
          senseId,
          sentence: {seh: {spans: [{text: `sentence-${n}`, ws: 'seh'}]}},
          translations: [],
          reference: undefined,
        }],
        pictures: [],
      };
    }
    await api.updateEntry(before, {...before, senses: [sense(1), sense(2)]});
  }, entryId);
  await projectPage.entriesList.selectEntryByIndex(1);
  await projectPage.entryView.waitForEntryLoaded();
  return {projectPage, entryId};
}

async function typeUnsaved(page: Page, fieldId: string, text: string) {
  const field = page.locator(`[data-field-id="${fieldId}"] [contenteditable="true"]`).filter({hasText: text});
  await field.click();
  await page.keyboard.press('End');
  await page.keyboard.type('-unsaved');
  await expect(field).toHaveText(`${text}-unsaved`);
  return field.elementHandle();
}

// The restore can remount the field before a locator sees it gone, so watch the node itself.
async function expectRemoved(field: Awaited<ReturnType<typeof typeUnsaved>>) {
  await expect.poll(() => field.evaluate((el) => el.isConnected)).toBe(false);
}

async function expectSavedWithoutErrors(page: Page, projectPage: DemoProjectPage, entryId: string, pageErrors: string[], text: string) {
  await expect.poll(async () => JSON.stringify(await projectPage.api.getEntry(entryId))).toContain(`${text}-unsaved`);
  expect(pageErrors).toEqual([]);
}

// A sense or example deleted by a sync takes its editor with it. A field with unsaved text then committed
// against whatever sat at the old index: nothing (a TypeError), or the next object. Chromium only: its blur
// fires inside the update that removes the field.
// Saving the edit restores the deleted object, so the text isn't lost.
test.describe('Removed from outside while one of its rich-text fields has unsaved text', () => {
  for (const [name, index] of [['last', 1], ['first', 0]] as const) {
    test(`the ${name} sense is restored with the edit`, async ({page}) => {
      const pageErrors = collectPageErrors(page);
      const {projectPage, entryId} = await openEntryWithTwoSenses(page);
      const definition = await typeUnsaved(page, 'definition', `definition-${index + 1}`);

      await page.evaluate(async ({entryId, index}) => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const entry = (await api.getEntry(entryId))!;
        await api.deleteSense(entryId, entry.senses[index].id);
      }, {entryId, index});
      await expectRemoved(definition);

      await expectSavedWithoutErrors(page, projectPage, entryId, pageErrors, `definition-${index + 1}`);
      const entry = await projectPage.api.getEntry(entryId) as {senses: {definition: unknown}[]};
      expect(entry.senses).toHaveLength(2);
      expect(JSON.stringify(entry.senses.map(s => s.definition))).toContain(`definition-${2 - index}"`);
      await expect(page.locator('[data-field-id="definition"] [contenteditable="true"]')
        .filter({hasText: `definition-${index + 1}-unsaved`})).toHaveCount(1);
    });
  }

  test('an example is restored with the edit', async ({page}) => {
    const pageErrors = collectPageErrors(page);
    const {projectPage, entryId} = await openEntryWithTwoSenses(page);
    const sentence = await typeUnsaved(page, 'sentence', 'sentence-1');

    await page.evaluate(async (entryId) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const [sense] = (await api.getEntry(entryId))!.senses;
      await api.deleteExampleSentence(entryId, sense.id, sense.exampleSentences[0].id);
    }, entryId);
    await expectRemoved(sentence);

    await expectSavedWithoutErrors(page, projectPage, entryId, pageErrors, 'sentence-1');
    const entry = await projectPage.api.getEntry(entryId) as {senses: {exampleSentences: unknown[]}[]};
    expect(entry.senses.map(s => s.exampleSentences.length)).toEqual([1, 1]);
  });
});
