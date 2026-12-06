import {expect, test, type Page} from '@playwright/test';

import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

import {DemoProjectPage} from './demo-project.page';

/** The text each range of the search highlight currently covers (CSS Custom Highlight API). */
function highlightedTexts(page: Page): Promise<string[]> {
  return page.evaluate(() => [...(CSS.highlights.get('search-match') ?? [])]
    .filter(range => range instanceof Range)
    .map(range => range.toString()));
}

/** Like {@link highlightedTexts}, with the field each highlighted text is in. */
function highlightedFields(page: Page): Promise<{text: string, field: string | null}[]> {
  return page.evaluate(() => [...(CSS.highlights.get('search-match') ?? [])]
    .filter(range => range instanceof Range)
    .map(range => ({
      text: range.toString(),
      field: range.startContainer.parentElement?.closest('[data-search-field]')?.getAttribute('data-search-field') ?? null,
    })));
}

async function showPreviewList(page: Page): Promise<void> {
  await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).click();
  await page.getByRole('tab', {name: 'Preview'}).click();
}

test('Search matches are highlighted in the entry list', async ({page}) => {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  await projectPage.api.createEntryWithHeadword('kabana');
  await projectPage.api.createEntryWithHeadword('kabáná');
  const {entryRows, searchInput} = projectPage.entriesList;

  await test.step('Nothing is highlighted without a search', async () => {
    expect(await highlightedTexts(page)).toEqual([]);
  });

  await test.step('Simple list: matches are highlighted, ignoring case and diacritics', async () => {
    await searchInput.fill('KABAN');
    await expect(entryRows.filter({hasText: 'kabáná'})).toHaveCount(1);
    await expect.poll(async () => (await highlightedTexts(page)).sort()).toEqual(['kaban', 'kabán'].sort());
  });

  await test.step('Preview list: matches are highlighted too', async () => {
    await showPreviewList(page);
    await expect(entryRows.filter({hasText: 'kabáná'})).toHaveCount(1);
    await expect.poll(async () => (await highlightedTexts(page)).sort()).toEqual(['kaban', 'kabán'].sort());
  });

  await test.step('Matching diacritics exactly narrows the highlights', async () => {
    await searchInput.fill('kabán');
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await page.getByRole('switch', {name: 'Match diacritics exactly'}).click();
    await page.keyboard.press('Escape');
    await expect(entryRows.filter({hasText: 'kabana'})).toHaveCount(0);
    await expect.poll(() => highlightedTexts(page)).toEqual(['kabán']);
  });

  await test.step('A search with a morph token also highlights the bare form', async () => {
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await page.getByRole('switch', {name: 'Match diacritics exactly'}).click();
    await page.keyboard.press('Escape');
    // "-" marks a suffix; lexeme forms are stored without it, so "kabana" matches too
    await searchInput.fill('-bana');
    await expect(entryRows.filter({hasText: 'kabana'})).toHaveCount(1);
    await expect.poll(async () => (await highlightedTexts(page)).sort()).toEqual(['bana', 'báná'].sort());
  });

  await test.step('Clearing the search removes the highlights', async () => {
    await searchInput.fill('');
    await expect.poll(() => highlightedTexts(page)).toEqual([]);
  });
});

/** An entry with one sense; texts are English, the headword is in the demo's vernacular. */
async function createEntryWithSense(page: Page, headword: string, sense: {gloss: string, definition?: string, translation?: string}): Promise<void> {
  await page.evaluate(async ({headword, sense, morphType}) => {
    const entryId = crypto.randomUUID();
    const senseId = crypto.randomUUID();
    function rich(text: string) {
      return {en: {spans: [{text, ws: 'en'}]}};
    }
    await window.__PLAYWRIGHT_UTILS__.demoApi.createEntry({
      id: entryId,
      lexemeForm: {seh: headword},
      citationForm: {},
      senses: [{
        id: senseId,
        entryId,
        gloss: {en: sense.gloss},
        definition: sense.definition ? rich(sense.definition) : {},
        semanticDomains: [],
        pictures: [],
        exampleSentences: sense.translation ? [{
          id: crypto.randomUUID(),
          senseId,
          sentence: {},
          translations: [{id: crypto.randomUUID(), text: rich(sense.translation)}],
        }] : [],
      }],
      note: {},
      literalMeaning: {},
      morphType,
      components: [],
      complexForms: [],
      complexFormTypes: [],
      publishIn: [],
      homographNumber: 0,
    }, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
  }, {headword, sense, morphType: MorphTypeKind.Stem});
}

test('Only the fields a search covers are highlighted', async ({page}) => {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  // "zarbine" is in no demo entry
  await createEntryWithSense(page, 'hlapa', {gloss: 'zarbine hut', definition: 'a zarbine shelter', translation: 'The zarbine is big'});
  await createEntryWithSense(page, 'hlupo', {gloss: 'small zarbine'});
  const {entryRows, searchInput} = projectPage.entriesList;
  const withDefinition = entryRows.filter({hasText: 'hlapa'});
  const withoutDefinition = entryRows.filter({hasText: 'hlupo'});

  await test.step('Simple list: a gloss is highlighted, a definition shown in its place is not', async () => {
    await searchInput.fill('zarbine');
    await expect(withoutDefinition).toContainText('small zarbine');
    // found by its gloss, but the row shows the definition, and searching a definition finds nothing
    await expect(withDefinition).toContainText('a zarbine shelter');
    // nor is the search text repeated in the "Add to dictionary" row
    await expect(entryRows.filter({hasText: 'Add to dictionary'})).toContainText('zarbine');
    await expect.poll(() => highlightedFields(page)).toEqual([{text: 'zarbine', field: 'gloss'}]);
  });

  await test.step('Preview list: both glosses are highlighted, the definition and the translation are not', async () => {
    await showPreviewList(page);
    await expect(withDefinition).toContainText('zarbine hut; a zarbine shelter');
    await expect(withDefinition).toContainText('The zarbine is big');
    await expect.poll(() => highlightedFields(page)).toEqual([
      {text: 'zarbine', field: 'gloss'},
      {text: 'zarbine', field: 'gloss'},
    ]);
  });
});

test('Highlighting follows the search rules for letters and marks', async ({page}) => {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  await projectPage.api.createEntryWithHeadword('đakar');
  await projectPage.api.createEntryWithHeadword('ก่าน');
  const {entryRows, searchInput} = projectPage.entriesList;

  await test.step('A stroke through a letter is ignored like a diacritic', async () => {
    await searchInput.fill('dakar');
    await expect(entryRows.filter({hasText: 'đakar'})).toHaveCount(1);
    await expect.poll(() => highlightedTexts(page)).toEqual(['đakar']);
  });

  await test.step('A Thai tone mark is ignored like a diacritic', async () => {
    await searchInput.fill('กาน');
    await expect(entryRows.filter({hasText: 'ก่าน'})).toHaveCount(1);
    await expect.poll(() => highlightedTexts(page)).toEqual(['ก่าน']);
  });
});
