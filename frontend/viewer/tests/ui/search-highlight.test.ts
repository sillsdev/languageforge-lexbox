import {expect, test, type Page} from '@playwright/test';

import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

import {DemoProjectPage} from './demo-project.page';

/** The text each range of the search highlight currently covers (CSS Custom Highlight API). */
function highlightedTexts(page: Page): Promise<string[]> {
  return page.evaluate(() => [...(CSS.highlights.get('search-match') ?? [])]
    .filter(range => range instanceof Range)
    .map(range => range.toString()));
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
    await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).click();
    await page.getByRole('tab', {name: 'Preview'}).click();
    await page.keyboard.press('Escape');
    await expect(entryRows.filter({hasText: 'kabáná'})).toHaveCount(1);
    await expect.poll(async () => (await highlightedTexts(page)).sort()).toEqual(['kaban', 'kabán'].sort());
  });

  await test.step('Matching diacritics exactly narrows the highlights', async () => {
    await searchInput.fill('kabán');
    await expect(searchInput).toHaveValue('kabán');
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await page.getByRole('switch', {name: 'Match diacritics exactly'}).click();
    await page.keyboard.press('Escape');
    await expect(entryRows.filter({hasText: 'kabana'})).toHaveCount(0);
    await expect.poll(() => highlightedTexts(page)).toEqual(['kabán']);
  });

  await test.step('A morph token is highlighted in the headword it decorates', async () => {
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await page.getByRole('switch', {name: 'Match diacritics exactly'}).click();
    await page.keyboard.press('Escape');
    await projectPage.api.createEntryWithForms({seh: 'bana'}, MorphTypeKind.Suffix);
    await searchInput.fill('-bana');
    await expect(entryRows.filter({hasText: '-bana'}).filter({hasNotText: 'Add to dictionary'})).toHaveCount(1);
    await expect.poll(() => highlightedTexts(page)).toEqual(['-bana']);
  });

  await test.step('Clearing the search removes the highlights', async () => {
    await searchInput.fill('');
    await expect.poll(() => highlightedTexts(page)).toEqual([]);
  });
});
