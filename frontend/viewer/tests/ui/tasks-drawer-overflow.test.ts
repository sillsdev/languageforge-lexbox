import {expect, test, type Page} from '@playwright/test';
import {EntryApiHelper} from './entry-api-helper';

test.use({hasTouch: true, isMobile: true, viewport: {width: 390, height: 844}});

type ExampleSpec = {sentence: string, translation?: string};

/** Opens the task, then creates entry '0000' with long senses and examples. */
async function openTaskWithBigEntry(page: Page, taskId: string, senses: ExampleSpec[][]) {
  await page.goto(`/testing/project-view/tasks?taskId=${taskId}`);
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  const {id: entryId} = await new EntryApiHelper(page).createEntryWithForms({seh: '0000'});
  await page.evaluate(async ({entryId, senses}) => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const rich = (ws: string, text: string) => ({[ws]: {spans: [{text, ws}]}});
    for (const [i, examples] of senses.entries()) {
      const senseId = crypto.randomUUID();
      await api.createSense(entryId, {
        id: senseId, entryId, semanticDomains: [], exampleSentences: [], pictures: [],
        gloss: {en: `gloss ${i}`},
        definition: rich('en', `a fairly long definition for sense number ${i} that wraps onto more than one line`),
      });
      for (const example of examples) {
        await api.createExampleSentence(entryId, senseId, {
          id: crypto.randomUUID(), senseId, reference: {spans: []},
          sentence: rich('ny', example.sentence),
          translations: example.translation ? [{id: crypto.randomUUID(), text: rich('pt', example.translation)}] : [],
        });
      }
    }
  }, {entryId, senses});
  await page.getByRole('row').filter({hasText: '0000'}).click();
  return page.getByRole('dialog');
}

function translatedExamples(sense: number, count: number): ExampleSpec[] {
  return Array.from({length: count}, (_, j) => ({
    sentence: `an existing example sentence ${sense}.${j} that is long enough to wrap`,
    translation: `its translation ${sense}.${j}, also long enough to wrap`,
  }));
}

// the last sense has no example, so it is the task's subject
const sensesForExampleTask = [translatedExamples(0, 2), translatedExamples(1, 2), translatedExamples(2, 2), []];

test('the example sentence input stays on screen for an entry with lots of data', async ({page}) => {
  const popup = await openTaskWithBigEntry(page, 'example-sentence-ny', sensesForExampleTask);
  const sentence = popup.getByRole('textbox', {name: 'Chw'});
  await expect(sentence).toBeFocused();
  await expect(sentence).toBeInViewport({ratio: 1});
  await expect(popup.getByRole('button', {name: 'Next'})).toBeInViewport({ratio: 1});
  await expect(popup.getByText('gloss 3')).toBeInViewport();
});

test.describe('short phone', () => {
  test.use({viewport: {width: 360, height: 560}});

  test('the example sentence input and Next stay reachable', async ({page}) => {
    const popup = await openTaskWithBigEntry(page, 'example-sentence-ny', sensesForExampleTask);
    const sentence = popup.getByRole('textbox', {name: 'Chw'});
    await expect(sentence).toBeFocused();
    await expect(sentence).toBeInViewport({ratio: 1});
    const next = popup.getByRole('button', {name: 'Next'});
    await next.scrollIntoViewIfNeeded();
    await expect(next).toBeInViewport({ratio: 1});
    // a mouse scroll passes even where a touch swipe can't: vaul sets touch-action: none on the drawer
    const scrollerTouchAction = await next.evaluate(el => {
      let node = el.parentElement;
      while (node && !(node.scrollHeight > node.clientHeight && getComputedStyle(node).overflowY === 'auto')) node = node.parentElement;
      return node ? getComputedStyle(node).touchAction : 'no scroller';
    });
    expect(scrollerTouchAction).not.toMatch(/none|no scroller/);
  });
});

test('a translation task scrolls the preview to the sentence being translated', async ({page}) => {
  const examples = [...translatedExamples(0, 7), {sentence: 'the untranslated sentence'}];
  const popup = await openTaskWithBigEntry(page, 'example-translation-pt', [examples]);
  await expect(popup.getByRole('textbox', {name: 'Por'})).toBeFocused();
  await expect(popup.getByText('the untranslated sentence')).toBeInViewport({ratio: 0.9});
});
