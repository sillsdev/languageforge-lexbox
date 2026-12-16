import {expect, test} from '@playwright/test';
import {EntryApiHelper} from './entry-api-helper';

test.use({hasTouch: true, isMobile: true, viewport: {width: 390, height: 844}});

test('the example sentence input stays on screen for an entry with lots of data', async ({page}) => {
  await page.goto('/testing/project-view/tasks?taskId=example-sentence-ny');
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  const {id: entryId} = await new EntryApiHelper(page).createEntryWithForms({seh: '0000'});
  await page.evaluate(async (entryId) => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const rich = (ws: string, text: string) => ({[ws]: {spans: [{text, ws}]}});
    for (let i = 0; i < 4; i++) {
      const senseId = crypto.randomUUID();
      await api.createSense(entryId, {
        id: senseId, entryId, semanticDomains: [], exampleSentences: [], pictures: [],
        gloss: {en: `gloss ${i}`},
        definition: rich('en', `a fairly long definition for sense number ${i} that wraps onto more than one line`),
      });
      // the last sense has no example, so it is the task's subject
      if (i === 3) break;
      for (let j = 0; j < 2; j++) {
        await api.createExampleSentence(entryId, senseId, {
          id: crypto.randomUUID(), senseId, reference: {spans: []},
          sentence: rich('ny', `an existing example sentence ${i}.${j} that is long enough to wrap`),
          translations: [{id: crypto.randomUUID(), text: rich('en', `its translation ${i}.${j}, also long enough to wrap`)}],
        });
      }
    }
  }, entryId);

  await page.getByRole('row').filter({hasText: '0000'}).click();

  const popup = page.getByRole('dialog');
  const sentence = popup.getByRole('textbox', {name: 'Chw'});
  await expect(sentence).toBeFocused();
  await expect(sentence).toBeInViewport({ratio: 1});
  await expect(popup.getByRole('button', {name: 'Next'})).toBeInViewport({ratio: 1});
  await expect(popup.getByText('gloss 3')).toBeInViewport();
});
