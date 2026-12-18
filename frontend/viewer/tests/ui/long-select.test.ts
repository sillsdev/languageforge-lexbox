import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';

// Long selects render 30 options and load 30 more as the list scrolls down.
test.describe('Long select paging', () => {
  let projectPage: DemoProjectPage;

  test.beforeEach(async ({page}) => {
    projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    // Before anything reads the (lazily loaded) domains
    await page.evaluate(() => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      api.getSemanticDomains = () => Promise.resolve(Array.from({length: 100}, (_, i) => ({
        id: `00000000-0000-4000-8000-${String(i).padStart(12, '0')}`,
        name: {en: `Domain ${String(i).padStart(3, '0')}`},
        code: `9.${String(i).padStart(3, '0')}`,
        abbreviation: {},
        description: {},
        predefined: true,
      })));
    });
  });

  function scrollListToBottom(page: Page) {
    return page.getByRole('listbox').evaluate((el) => (el.scrollTop = el.scrollHeight));
  }

  test('multi-select loads more options as it scrolls', async ({page}) => {
    await projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'}).first().click();
    await page.locator('[data-field-id="semanticDomains"]').getByRole('combobox').click();
    const options = page.getByRole('option');
    await expect(options).toHaveCount(30);
    // A highlighted option that scrolls out of view mustn't pull the list back when the next page loads
    await page.keyboard.press('ArrowDown');
    await expect(options.nth(1)).toHaveAttribute('aria-selected', 'true');

    await scrollListToBottom(page);
    await expect(options).toHaveCount(60);
    // Loading a page doesn't scroll the list back to the top
    await expect(options.nth(29)).toBeInViewport();
    await scrollListToBottom(page);
    await expect(options).toHaveCount(90);
    await expect(options.nth(59)).toBeInViewport();

    await page.getByPlaceholder('Filter...').fill('Domain 0');
    await expect(options).toHaveCount(30);

    // Loading a page keeps the highlight where the arrow keys left it
    for (const pageEnd of [29, 59]) {
      for (let i = 0; i < 29; i++) await page.keyboard.press('ArrowDown');
      await expect(options).toHaveCount(pageEnd + 31);
      await expect(options.nth(pageEnd)).toHaveAttribute('aria-selected', 'true');
      await page.keyboard.press('ArrowDown');
      await expect(options.nth(pageEnd + 1)).toHaveAttribute('aria-selected', 'true');
      await expect(options.nth(pageEnd + 1)).toBeInViewport();
    }

    // Reopening starts on the first option, not on one from a page that isn't rendered yet
    await page.keyboard.press('Escape');
    await expect(options).toHaveCount(0);
    await page.locator('[data-field-id="semanticDomains"]').getByRole('combobox').click();
    await expect(options).toHaveCount(30);
    await expect(options.first()).toHaveAttribute('aria-selected', 'true');
  });

  test('single-select opens around a deep value and loads more below it', async ({page}) => {
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await page.getByRole('combobox').filter({hasText: 'Any semantic domain'}).click();
    await page.getByPlaceholder('Filter...').fill('Domain 040');
    await page.getByRole('option', {name: '9.040 Domain 040'}).click();

    await page.getByRole('combobox').filter({hasText: '9.040 Domain 040'}).click();
    const domains = page.getByRole('option', {name: /^9\./});
    // 20 above the value, the value, 30 below
    await expect(domains.first()).toHaveAccessibleName('9.020 Domain 020');
    await expect(page.getByRole('option', {name: '9.040 Domain 040'})).toBeInViewport();
    await expect(domains.last()).toHaveAccessibleName('9.070 Domain 070');

    await scrollListToBottom(page);
    await expect(domains.last()).toHaveAccessibleName('9.099 Domain 099');
    await expect(page.getByRole('option', {name: '9.070 Domain 070'})).toBeInViewport();

    await page.getByPlaceholder('Filter...').fill('Domain');
    await expect(domains).toHaveCount(30);
  });
});
