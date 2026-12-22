import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';
import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

const ESTIMATED_ITEM_HEIGHT = 60;
const BATCH_SIZE = 50;

test.describe('EntriesList', () => {
  let projectPage: DemoProjectPage;

  test.describe('Lazy loading', () => {
    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
    });

    test('entries are loaded initially', async () => {
      await expect(projectPage.entriesList.entryRows.first()).toBeVisible();

      const visibleCount = await projectPage.entriesList.entryRows.count();
      expect(visibleCount).toBeGreaterThan(5);

      await expect(projectPage.entriesList.entryRows.first()).not.toHaveAttribute('data-skeleton');
      await expect(projectPage.entriesList.entryRows.first()).toContainText(/.+/);
    });

    test('can scroll through entries incrementally', async ({browserName}) => {
      // Flaky under WebKit: the virtualized list sometimes doesn't update the rendered rows after a
      // programmatic scroll in time. Tracked in #2678.
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      // Scrolling the initial skeletons is undone when the first load lands and scrolls to the top.
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const initialTexts = await projectPage.entriesList.getVisibleEntryTexts(5);
      expect(initialTexts.length).toBeGreaterThan(0);

      await projectPage.entriesList.scrollToPixels(1000);

      await expect(async () => {
        const scrollTop = await projectPage.entriesList.getScrollTop();
        expect(scrollTop).toBeGreaterThan(850);
      }).toPass({timeout: 2000});

      const newTexts = await projectPage.entriesList.getVisibleEntryTexts(5);
      expect(newTexts).not.toEqual(initialTexts);

      await expect(projectPage.entriesList.skeletons).toHaveCount(0);
    });

    test('large scroll jump loads new entries and preserves unloaded entries', async () => {
      await expect(projectPage.entriesList.entryRows.first()).toBeVisible();
      await projectPage.entriesList.waitForSkeletonsToResolve();

      const scrollHeight = await projectPage.entriesList.getScrollHeight();
      expect(scrollHeight).toBeGreaterThan(500);

      // Jump to 90% of list
      const targetScroll = scrollHeight * 0.9;
      await projectPage.entriesList.scrollToPixels(targetScroll);

      await expect(async () => {
        const scrollTop = await projectPage.entriesList.getScrollTop();
        expect(scrollTop).toBeGreaterThan(targetScroll - 200);
      }).toPass({timeout: 2000});

      // Should resolve from skeletons to entries
      await expect(async () => {
        await expect(projectPage.entriesList.entryRows.first()).toBeVisible();
        const skeletonCount = await projectPage.entriesList.skeletons.count();
        expect(skeletonCount).toBeLessThan(3);
      }).toPass({timeout: 5000});

      // Scroll back to middle (should show skeletons then load)
      await projectPage.entriesList.scrollToPercent(0.5);

      // Middle was not loaded yet - verify skeletons appear briefly
      await projectPage.page.waitForTimeout(100);
      await expect(projectPage.entriesList.skeletons.first()).toBeVisible();

      // Eventually loads content
      await expect(async () => {
        await expect(projectPage.entriesList.entryRows.first()).toBeVisible();
        await expect(projectPage.entriesList.skeletons).toHaveCount(0);
      }).toPass({timeout: 5000});

      await expect(projectPage.entriesList.entryRows.first()).not.toHaveAttribute('data-skeleton');
    });
  });

  test.describe('Jump to entry', () => {
    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
    });

    async function expectListFollowsSelectedEntryMove(entryId: string): Promise<void> {
      expect(entryId).toBeTruthy();
      const index = await projectPage.api.getEntryIndex(entryId);
      // sorts near the end, far from where the list is now
      const {updatedHeadword} = await projectPage.api.updateEntryHeadwordPrepend(index, 'zzz');
      await expect(projectPage.entriesList.selectedEntry).toContainText(updatedHeadword, {timeout: 5000});
      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
    }

    test('reloading with entry selected scrolls to that entry', async ({page, browserName}) => {
      // Flaky under WebKit (virtualized scroll/selection timing). Tracked in #2678.
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      // Scroll far down (~100 items)
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.page.waitForTimeout(200);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      // Select an entry that's visible (get text before click to avoid DOM recycling issues)
      const selectedText = await projectPage.entriesList.selectEntryByIndex(6);
      expect(selectedText).toBeTruthy();

      expect(page.url()).toContain('entryId=');

      // Reload and verify selected entry is still visible
      await page.reload();
      await projectPage.entriesList.waitForSkeletonsToResolve();

      await expect(projectPage.entriesList.selectedEntry).toBeVisible({timeout: 5000});
      const expectedSnippet = selectedText.slice(0, 20);
      await expect(projectPage.entriesList.selectedEntry).toContainText(expectedSnippet);
    });

    test('clearing search filter with entry selected keeps entry visible', async ({browserName}) => {
      // WebKit doesn't restore the virtualized list's scroll to the selected row on filter clear,
      // so the aria-selected row isn't rendered. Tracked in #2678.
      test.skip(browserName === 'webkit', 'WebKit virtualized-list selection restore — see #2678');
      // Scroll far into the list (~500 items down)
      await projectPage.entriesList.scrollToPixels(500 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.page.waitForTimeout(200);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      // Get headword from visible entry
      const entryText = await projectPage.entriesList.entryRows.first().textContent();
      const headword = entryText?.split(/\s+/).filter(Boolean)[0] ?? '';
      expect(headword.length).toBeGreaterThan(0);

      // Filter and select
      await projectPage.entriesList.filterByText(headword);
      await projectPage.entriesList.entryRows.first().click();
      await expect(projectPage.entriesList.entryRows.first()).toContainText(headword);

      // Clear filter - selected entry should still be visible
      await projectPage.entriesList.clearFilter();

      await expect(projectPage.entriesList.selectedEntry).toBeVisible({timeout: 10000});
      await expect(projectPage.entriesList.selectedEntry).toContainText(headword);
    });

    test('scrolling the selected entry out of view stops following it until "Show selected"', async ({browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const selectedText = await projectPage.entriesList.selectFirstFullyVisibleEntry();
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();

      await projectPage.entriesList.wheelScroll(-50 * ESTIMATED_ITEM_HEIGHT);
      await expect(projectPage.entriesList.selectedEntry).not.toBeInViewport();
      await expect(projectPage.entriesList.showSelectedButton).toBeVisible();

      await projectPage.entriesList.showSelectedButton.click();
      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
      await expect(projectPage.entriesList.selectedEntry).toContainText(selectedText.slice(0, 20));
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();
      await expect(projectPage.entriesList.selectedEntry).toBeFocused();
    });

    test('scrolling the selected entry back into view follows it again', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      await projectPage.entriesList.selectFirstFullyVisibleEntry();
      const entryId = new URL(page.url()).searchParams.get('entryId') ?? '';

      await projectPage.entriesList.wheelScroll(-50 * ESTIMATED_ITEM_HEIGHT);
      await expect(projectPage.entriesList.showSelectedButton).toBeVisible();
      await projectPage.entriesList.wheelScroll(50 * ESTIMATED_ITEM_HEIGHT);
      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();

      await expectListFollowsSelectedEntryMove(entryId);
    });

    test('a search starts at the top even when the selected entry matches', async ({browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const selectedText = await projectPage.entriesList.selectFirstFullyVisibleEntry();

      await projectPage.entriesList.filterByText(selectedText.slice(0, 1));
      await expect.poll(() => projectPage.entriesList.getScrollTop()).toBe(0);
      // the entry is in the results, just further down, so the list has stopped following it
      await expect(projectPage.entriesList.showSelectedButton).toBeVisible();

      await projectPage.entriesList.clearFilter();
      await expect.poll(() => projectPage.entriesList.getScrollTop()).toBe(0);
      await expect(projectPage.entriesList.showSelectedButton).toBeVisible();
    });

    test('an edit to the selected entry does not pull the list back after scrolling away', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      await projectPage.entriesList.selectFirstFullyVisibleEntry();
      const entryId = new URL(page.url()).searchParams.get('entryId') ?? '';
      expect(entryId).toBeTruthy();

      await projectPage.entriesList.wheelScroll(-50 * ESTIMATED_ITEM_HEIGHT);
      const scrollTop = await projectPage.entriesList.getScrollTop();

      const index = await projectPage.api.getEntryIndex(entryId);
      // sorts near the end, so following it would be a big jump
      const {updatedHeadword} = await projectPage.api.updateEntryHeadwordPrepend(index, 'zzz');
      // past the event debounce
      await page.waitForTimeout(1500);

      expect(await projectPage.entriesList.getScrollTop()).toBe(scrollTop);
      await projectPage.entriesList.showSelectedButton.click();
      await expect(projectPage.entriesList.selectedEntry).toContainText(updatedHeadword);
    });

    test('changing the sort order keeps an on-screen selected entry in view', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const selectedText = await projectPage.entriesList.selectFirstFullyVisibleEntry();
      const scrollTop = await projectPage.entriesList.getScrollTop();

      await page.getByTestId('sort-menu-trigger').click();
      // Headword is listed ascending then descending
      await page.getByRole('menuitem', {name: 'Headword'}).last().click();

      // the entry is now about as far from the end as it was from the start
      await expect.poll(() => projectPage.entriesList.getScrollTop()).toBeGreaterThan(scrollTop * 2);
      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
      await expect(projectPage.entriesList.selectedEntry).toContainText(selectedText.slice(0, 20));
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();
    });

    test('searching an existing headword shows it without offering to add it again', async ({page}) => {
      const headword = 'qcreaterowword';
      await projectPage.api.createEntryWithHeadword(headword);
      const {entryRows, searchInput, skeletons} = projectPage.entriesList;
      const createRow = entryRows.filter({hasText: 'Add to dictionary'});
      const entryRow = entryRows
        .filter({has: page.getByRole('heading', {name: headword, exact: true})})
        .filter({hasNotText: 'Add to dictionary'});

      await test.step('Part of the word: the entry, then the create row', async () => {
        await searchInput.fill(headword.slice(0, -1));
        await expect(skeletons).toHaveCount(0);
        await expect(entryRow).toBeVisible();
        await expect(createRow).toContainText(headword.slice(0, -1));
        await expect(entryRows).toHaveCount(2);
        await expect(entryRows.last()).toContainText('Add to dictionary');
      });

      await test.step('The whole word, in any case: only the entry', async () => {
        await searchInput.fill(headword);
        await expect(entryRows).toHaveCount(1);
        await expect(entryRow).toBeVisible();
        await searchInput.fill(headword.toUpperCase());
        await expect(entryRow).toBeVisible();
        await expect(createRow).toHaveCount(0);
      });

      await test.step('A different diacritic is a different word', async () => {
        const accented = headword.replace('a', 'á');
        await searchInput.fill(accented);
        await expect(entryRow).toBeVisible();
        await expect(createRow).toContainText(accented);
      });
    });

    test('a filter that hides the searched headword still does not offer to add it', async ({page}) => {
      const headword = 'qcreaterowhidden';
      await projectPage.api.createEntryWithHeadword(headword);
      const {entryRows, searchInput} = projectPage.entriesList;
      const createRow = entryRows.filter({hasText: 'Add to dictionary'});
      const status = projectPage.entriesList.table.getByRole('status');
      const filtersToggle = page.getByRole('button', {name: 'Toggle filters'});

      // A new word under a filter: the status line says why the list is empty, and the word can still be added.
      await filtersToggle.click();
      await page.getByRole('button', {name: 'Entries missing...'}).click();
      await page.getByRole('option', {name: 'Example sentences'}).click();
      await page.keyboard.press('Escape');
      await searchInput.fill('qcreaterownew');
      await expect(status).toContainText('Filters are on.');
      await expect(createRow).toContainText('qcreaterownew');

      // The demo API doesn't apply this filter, so the list is emptied here: what a filter that excludes the entry does.
      await page.evaluate(term => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const searchEntries = api.searchEntries.bind(api);
        const countEntries = api.countEntries.bind(api);
        api.searchEntries = (query, options) => query === term && options?.filter?.gridifyFilter?.includes('ExampleSentences') ? Promise.resolve([]) : searchEntries(query, options);
        api.countEntries = (query, options) => query === term && options?.filter?.gridifyFilter?.includes('ExampleSentences') ? Promise.resolve(0) : countEntries(query, options);
      }, headword);
      await searchInput.fill(headword);
      await expect(status).toContainText(/No (entries|words) found/);
      await expect(status).toContainText('Filters are on.');
      await expect(entryRows).toHaveCount(0);

      await test.step('Clear filters keeps the search and brings the entry back', async () => {
        await expect(filtersToggle.locator('.i-mdi-filter')).toBeVisible();
        await status.getByRole('button', {name: 'Clear filters'}).click();
        await expect(searchInput).toHaveValue(headword);
        await expect(entryRows.filter({has: page.getByRole('heading', {name: headword, exact: true})})).toBeVisible();
        await expect(status).toHaveCount(0);
        await expect(createRow).toHaveCount(0);
        await expect(filtersToggle.locator('.i-mdi-filter-outline')).toBeVisible();
      });
    });

    test('a search without results lists its status line and the create row from the top', async () => {
      const list = projectPage.entriesList;
      await list.searchInput.fill('zzqx-no-such-word');
      const status = list.table.getByRole('status');
      const createRow = list.entryRows.filter({hasText: 'Add to dictionary'});
      await expect(status).toContainText(/No (entries|words) found/);
      // no filter of the user's is on, so nothing offers to clear one
      await expect(status).not.toContainText('Filters are on.');
      await expect(createRow).toContainText('zzqx-no-such-word');

      const tableBox = (await list.table.boundingBox())!;
      const statusBox = (await status.boundingBox())!;
      const createBox = (await createRow.boundingBox())!;
      expect(statusBox.y - tableBox.y).toBeLessThan(40);
      expect(createBox.y).toBeGreaterThan(statusBox.y);
      expect(createBox.y - tableBox.y).toBeLessThan(140);
    });

    test('a search announces its result count to screen readers', async ({page}) => {
      const headword = 'qannouncecount';
      await projectPage.api.createEntryWithHeadword(headword);
      await projectPage.entriesList.searchInput.fill(headword);
      await expect(page.getByRole('status').filter({hasText: '1 result'})).toHaveCount(1);
      await projectPage.entriesList.searchInput.fill('');
      await expect(page.getByRole('status').filter({hasText: /\d+ results?/})).toHaveCount(0);
    });

    test('the view options button has a name', async ({page}) => {
      await page.getByRole('button', {name: 'View options'}).click();
      await expect(page.getByRole('heading', {name: 'List mode'})).toBeVisible();
    });

    test('read-only projects offer no "Add to dictionary" row', async ({page}) => {
      const {headword} = await projectPage.api.getEntryWithEnglishGloss();
      await page.evaluate(async () => {
        await window.__PLAYWRIGHT_UTILS__.setWrite(false);
      });

      await projectPage.entriesList.searchInput.fill(headword);
      await expect(projectPage.entriesList.skeletons).toHaveCount(0);
      await expect(projectPage.entriesList.entryRows.filter({hasText: headword}).first()).toBeVisible();
      await expect(page.getByText('Add to dictionary')).toHaveCount(0);

      await projectPage.entriesList.searchInput.fill('zzqx-no-such-word');
      await expect(page.getByText(/No (entries|words) found/)).toBeVisible();
      await expect(page.getByText('Add to dictionary')).toHaveCount(0);
    });
  });

  test.describe('Jump to entry on mobile', () => {
    test.use({viewport: {width: 400, height: 800}});

    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
    });

    // Back closes the editor through the URL alone, so nothing asks the list to scroll.
    test('going back from the editor returns to the list where it was', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const scrollTop = await projectPage.entriesList.getScrollTop();
      const selectedText = await projectPage.entriesList.selectFirstFullyVisibleEntry();
      await expect(projectPage.entriesList.vlist).not.toBeVisible();

      await page.goBack();

      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
      await expect(projectPage.entriesList.selectedEntry).toContainText(selectedText.slice(0, 20));
      expect(await projectPage.entriesList.getScrollTop()).toBe(scrollTop);
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();
    });

    // The list is hidden while the editor is open, so it can't follow the entry until the editor closes.
    test('closing the editor shows the selected entry even if it moved meanwhile', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      await projectPage.entriesList.scrollToPixels(100 * ESTIMATED_ITEM_HEIGHT);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      await projectPage.entriesList.selectFirstFullyVisibleEntry();
      const entryId = new URL(page.url()).searchParams.get('entryId') ?? '';
      expect(entryId).toBeTruthy();
      await expect(projectPage.entriesList.vlist).not.toBeVisible();

      const index = await projectPage.api.getEntryIndex(entryId);
      // sorts near the end, far from where the list is
      const {updatedHeadword} = await projectPage.api.updateEntryHeadwordPrepend(index, 'zzz');
      // past the event debounce, so the hidden list has re-queried
      await page.waitForTimeout(1500);
      await page.getByRole('button', {name: 'Close', exact: true}).click();

      await expect(projectPage.entriesList.selectedEntry).toContainText(updatedHeadword, {timeout: 5000});
      await expect(projectPage.entriesList.selectedEntry).toBeInViewport();
      await expect(projectPage.entriesList.showSelectedButton).not.toBeVisible();
    });
  });

  test.describe('Entry event handling', () => {
    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
    });

    test('entry delete event removes entry from list without full reset', async () => {
      const initialTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(initialTexts.length).toBeGreaterThan(2);

      const firstEntryId = await projectPage.api.getEntryIdAtIndex(0);
      await projectPage.api.deleteEntry(firstEntryId);

      await expect(async () => {
        const newTexts = await projectPage.entriesList.getVisibleEntryTexts();
        expect(newTexts[0]).toBe(initialTexts[1]);
        expect(newTexts).not.toContain(initialTexts[0]);
      }).toPass({timeout: 5000});
    });

    test('entry update event updates entry in list without full reset', async () => {
      const firstEntryText = await projectPage.entriesList.entryRows.first().textContent();
      expect(firstEntryText).toBeTruthy();

      // Update first entry by prepending to its headword (so it stays at index 0)
      const {updatedHeadword} = await projectPage.api.updateEntryHeadwordPrepend(0, '---UPDATED---');

      // The first entry in UI should now show the updated text
      await expect(async () => {
        const newFirstEntryText = await projectPage.entriesList.entryRows.first().textContent();
        expect(newFirstEntryText).toContain('---UPDATED---');
      }).toPass({timeout: 5000});

      await expect(projectPage.entriesList.entryWithText(updatedHeadword)).toBeVisible();
    });

    test('deleting selected entry clears selection', async () => {
      await projectPage.entriesList.entryRows.first().click();
      await expect(projectPage.entriesList.selectedEntry).toBeVisible();

      const entryId = await projectPage.api.getEntryIdAtIndex(0);
      await projectPage.api.deleteEntry(entryId);

      await projectPage.page.waitForTimeout(300);
      await expect(projectPage.entriesList.selectedEntry).not.toBeAttached();
    });

    test('deleting the selected entry while it is scrolled off screen keeps the list where it is', async ({page}) => {
      await projectPage.entriesList.selectEntryByIndex(1);
      await projectPage.entryView.waitForEntryLoaded();
      await projectPage.entriesList.scrollToPixels(4000);
      await projectPage.entriesList.waitForSkeletonsToResolve();
      const scrollTop = await projectPage.entriesList.getScrollTop();
      expect(scrollTop).toBeGreaterThan(3500);

      await projectPage.entryView.menuButton.first().click();
      await page.getByRole('menuitem', {name: /Delete (Word|Entry)/}).click();
      await page.getByRole('alertdialog').getByRole('button', {name: /Delete/}).click();
      await expect(page.getByText(/This (word|entry) was deleted/)).toBeVisible();

      // past the list's debounced refresh
      await page.waitForTimeout(1000);
      expect(await projectPage.entriesList.getScrollTop()).toBeCloseTo(scrollTop, -2);
      await expect(projectPage.entriesList.showSelectedButton).toBeHidden();
    });

    test('deleting entry not in cache triggers reset but maintains position', async () => {
      // Scroll to middle
      await projectPage.entriesList.scrollToPercent(0.5);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      const visibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(visibleTexts.length).toBeGreaterThan(0);

      // Delete entry from top (not in cache)
      const topEntryId = await projectPage.api.getEntryIdAtIndex(0);
      await projectPage.api.deleteEntry(topEntryId);

      await projectPage.page.waitForTimeout(500);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      // Should still have visible entries after reset
      const newVisibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(newVisibleTexts.length).toBeGreaterThan(0);
    });

    test('adding entry in loaded batch updates UI in place', async () => {
      const midBatchIndex = Math.floor(BATCH_SIZE / 2);
      const lastIndexInBatch0 = BATCH_SIZE - 1;

      const oldMidText = await projectPage.api.getHeadwordAtIndex(midBatchIndex);
      const oldLastText = await projectPage.api.getHeadwordAtIndex(lastIndexInBatch0);

      const {headword} = await projectPage.api.createEntryAtIndex(midBatchIndex);
      await projectPage.page.waitForTimeout(300);

      // Verify API reflects the insertion
      const newMidText = await projectPage.api.getHeadwordAtIndex(midBatchIndex);
      expect(newMidText).toBe(headword);

      const shiftedMidText = await projectPage.api.getHeadwordAtIndex(midBatchIndex + 1);
      expect(shiftedMidText).toBe(oldMidText);

      const shiftedLastText = await projectPage.api.getHeadwordAtIndex(lastIndexInBatch0 + 1);
      expect(shiftedLastText).toBe(oldLastText);

      // Verify UI shows the new entry
      await projectPage.scrollToIndex(midBatchIndex);
      await expect(projectPage.entriesList.entryWithText(headword)).toBeVisible({timeout: 5000});

      await projectPage.scrollToIndex(lastIndexInBatch0 + 1);
      await expect(projectPage.entriesList.entryWithText(oldLastText)).toBeVisible({timeout: 5000});
    });

    test('adding entry at end increases scroll height without affecting visible entries', async () => {
      const initialVisibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      const oldScrollHeight = await projectPage.entriesList.getScrollHeight();

      const {headword: lastHeadword, index: lastIndex} = await projectPage.api.getLastEntry();
      const newHeadword = lastHeadword + 'z-inserted';
      await projectPage.api.createEntryWithHeadword(newHeadword);

      // Wait for scroll height to increase
      await expect(async () => {
        const newHeight = await projectPage.entriesList.getScrollHeight();
        expect(newHeight).toBeGreaterThan(oldScrollHeight);
      }).toPass({timeout: 5000});

      // Visible entries unchanged (batch 0 not affected)
      const newVisibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(newVisibleTexts).toEqual(initialVisibleTexts);

      // Verify via API
      const entryAtEnd = await projectPage.api.getHeadwordAtIndex(lastIndex + 1);
      expect(entryAtEnd).toBe(newHeadword);

      // Scroll to end and verify visible
      await projectPage.entriesList.scrollToEnd();
      await expect(projectPage.entriesList.entryWithText(newHeadword)).toBeVisible({timeout: 10000});
    });

    test('entry added before loaded batch triggers quiet reset', async () => {
      const midBatchIndex = Math.floor(BATCH_SIZE / 2);
      const indexInBatch2 = BATCH_SIZE * 2 + 20;
      const entriesToAdd = 10;

      // Scroll to batch 2
      await projectPage.scrollToIndex(indexInBatch2);
      const oldCount = await projectPage.api.countEntries();

      const visibleTextsBefore = await projectPage.entriesList.getVisibleEntryTexts();
      expect(visibleTextsBefore.length).toBeGreaterThan(0);

      // Create multiple entries in batch 0 to ensure count changes
      const {headword} = await projectPage.api.createEntryAtIndex(midBatchIndex);
      for (let i = 0; i < entriesToAdd - 1; i++) {
        await projectPage.api.createEntryAtIndex(midBatchIndex);
      }

      await projectPage.page.waitForTimeout(500);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      // Verify entry count increased
      const newCount = await projectPage.api.countEntries();
      expect(newCount).toBe(oldCount + entriesToAdd);

      // View still shows valid entries (not skeletons or empty)
      const visibleTextsAfter = await projectPage.entriesList.getVisibleEntryTexts();
      expect(visibleTextsAfter.length).toBeGreaterThan(0);
      for (const text of visibleTextsAfter) {
        expect(text.trim().length).toBeGreaterThan(0);
      }

      // New entry is at mid-batch index
      await projectPage.scrollToIndex(midBatchIndex);
      await expect(projectPage.entriesList.entryWithText(headword)).toBeVisible({timeout: 5000});
    });

    test('updating uncached entry leaves visible entries unchanged', async () => {
      const indexBeyondLoadedBatches = BATCH_SIZE * 2;

      await projectPage.page.waitForTimeout(500);
      await projectPage.entriesList.waitForSkeletonsToResolve();

      const initialVisibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(initialVisibleTexts.filter(t => t.length > 0).length).toBeGreaterThan(0);

      // Update entry beyond loaded batches
      const {id: entryId, updatedHeadword} = await projectPage.api.updateEntryHeadword(indexBeyondLoadedBatches, '-UPDATED');
      await projectPage.page.waitForTimeout(300);

      // Batch 0 unchanged
      const newVisibleTexts = await projectPage.entriesList.getVisibleEntryTexts();
      expect(newVisibleTexts).toEqual(initialVisibleTexts);

      // Find and verify updated entry
      const newIndex = await projectPage.api.getEntryIndex(entryId);
      expect(newIndex).toBeGreaterThanOrEqual(0);

      await projectPage.scrollToIndex(newIndex);
      await expect(projectPage.entriesList.entryWithText('-UPDATED')).toBeVisible({timeout: 5000});
      await expect(projectPage.entriesList.entryWithText(updatedHeadword)).toBeVisible({timeout: 5000});
    });
  });

  test.describe('Load failures', () => {
    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
      await projectPage.entriesList.waitForResults();
    });

    // Other views count entries too, so every count fails until the test lets them through.
    async function setCountsFail(page: Page, fail: boolean) {
      await page.evaluate(fail => {
        const state = window as unknown as {countsFail?: boolean};
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        if (state.countsFail === undefined) {
          const countEntries = api.countEntries.bind(api);
          api.countEntries = (...args) => state.countsFail ? Promise.reject(new Error('Simulated failure')) : countEntries(...args);
        }
        state.countsFail = fail;
      }, fail);
    }

    test('a failed search keeps the previous results under a notice until Try again succeeds', async ({page}) => {
      const {entryRows, searchInput} = projectPage.entriesList;
      const firstRow = await entryRows.first().textContent();
      await setCountsFail(page, true);

      await searchInput.fill('ban');

      await expect(page.getByRole('alert')).toContainText('Showing the previous results.');
      await expect(entryRows.first()).toHaveText(firstRow!);
      await setCountsFail(page, false);
      await page.getByRole('button', {name: 'Try again'}).click();
      await expect(page.getByRole('alert')).toHaveCount(0);
      await projectPage.entriesList.waitForResults();
      await expect(entryRows.first()).not.toHaveText(firstRow!);
    });

    test('a failed background refresh keeps the list and offers Try again', async ({page}) => {
      const {entryRows} = projectPage.entriesList;
      const notice = page.getByRole('status').filter({hasText: "Couldn't refresh the list."});
      await setCountsFail(page, true);

      await projectPage.api.deleteEntry(await projectPage.api.getEntryIdAtIndex(0));

      await expect(notice).toBeVisible();
      await expect(entryRows.first()).toBeVisible();
      await setCountsFail(page, false);
      await page.getByRole('button', {name: 'Try again'}).click();
      await expect(notice).toHaveCount(0);
    });
  });
  test.describe('Swapping in results', () => {
    test.beforeEach(async ({page}) => {
      projectPage = new DemoProjectPage(page);
      await projectPage.goto();
      await projectPage.entriesList.waitForResults();
    });

    // Holds the search for `term` until releaseSearch(), so the test can look at the list while it runs.
    async function holdSearch(page: Page, term: string) {
      await page.evaluate(term => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const searchEntries = api.searchEntries.bind(api);
        const gate = Promise.withResolvers<void>();
        (window as unknown as {releaseSearch: () => void}).releaseSearch = () => gate.resolve();
        api.searchEntries = async (query, options) => {
          if (query === term) await gate.promise;
          return searchEntries(query, options);
        };
      }, term);
    }

    test('a slow search keeps the previous results, dimmed, until its results, create row and empty state swap in together', async ({page}) => {
      const list = projectPage.entriesList;
      const emptyState = list.table.getByText(/No (entries|words) found/);
      const createRow = list.table.getByText('Add to dictionary').locator('..');
      await list.filterByText('zzqx');
      await expect(emptyState).toBeVisible();
      await holdSearch(page, 'ban');

      await list.searchInput.fill('ban');

      await expect(list.table.getByRole('progressbar')).toBeVisible();
      await expect(list.table.locator('.opacity-60')).toHaveCount(1);
      await expect(emptyState).toBeVisible();
      await expect(createRow).toContainText('zzqx');
      await expect(list.skeletons).toHaveCount(0);

      await page.evaluate(() => (window as unknown as {releaseSearch: () => void}).releaseSearch());
      await expect(emptyState).toHaveCount(0);
      await expect(list.entryRows.first()).toContainText(/ban/i);
      // with results, the create row is the last row, far off screen
      await expect(createRow).toHaveCount(0);
      await expect(list.table.getByRole('progressbar')).toHaveCount(0);
      await expect(list.table.locator('.opacity-60')).toHaveCount(0);
    });

    test('a background refresh while scrolled down swaps the rows in place without skeletons', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      const list = projectPage.entriesList;
      await projectPage.scrollToIndex(2 * BATCH_SIZE + 20);
      const before = await list.getVisibleEntryTexts();
      await page.evaluate(() => {
        const state = window as unknown as {sawSkeleton: boolean};
        state.sawSkeleton = false;
        const table = document.querySelector('[role="table"]')!;
        const check = () => {
          const view = table.getBoundingClientRect();
          for (const skeleton of table.querySelectorAll('[data-skeleton]')) {
            const row = skeleton.getBoundingClientRect();
            if (row.bottom > view.top && row.top < view.bottom) state.sawSkeleton = true;
          }
          requestAnimationFrame(check);
        };
        check();
      });

      // shifts every row on screen down by one
      await projectPage.api.createEntryAtIndex(25);

      await expect.poll(() => list.getVisibleEntryTexts()).not.toEqual(before);
      expect(await page.evaluate(() => (window as unknown as {sawSkeleton: boolean}).sawSkeleton)).toBe(false);
    });

    test('an entry that a late batch repeats shows twice without breaking the list', async ({page, browserName}) => {
      test.skip(browserName === 'webkit', 'WebKit virtualized-scroll flakiness — see #2678');
      const errors: Error[] = [];
      page.on('pageerror', error => errors.push(error));
      const list = projectPage.entriesList;
      const lastOfFirstBatch = await projectPage.api.getHeadwordAtIndex(BATCH_SIZE - 1);
      // An insert the list isn't told about, so the next batch is fetched from data shifted by one.
      await page.evaluate(({headword, morphType}) => {
        const id = crypto.randomUUID();
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        (api as unknown as {_entries: unknown[]})._entries.push({
          id, lexemeForm: {seh: headword}, citationForm: {seh: headword}, senses: [], note: {}, literalMeaning: {},
          morphType, components: [], complexForms: [], complexFormTypes: [], publishIn: [], homographNumber: 0,
        });
      }, {headword: await projectPage.api.getHeadwordAtIndex(0), morphType: MorphTypeKind.Stem});

      const repeated = list.table.getByRole('heading', {name: lastOfFirstBatch, exact: true});
      await projectPage.scrollToIndex(BATCH_SIZE);
      await repeated.first().scrollIntoViewIfNeeded();
      await list.waitForSkeletonsToResolve();

      await expect(repeated).toHaveCount(2);
      expect(errors).toEqual([]);
    });
  });

  test.describe('First load failure', () => {
    test('shows Try again in place of the list, which loads it', async ({page}) => {
      await page.goto('/testing/project-view/tasks');
      await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
      await page.evaluate(() => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const countEntries = api.countEntries.bind(api);
        const state = window as unknown as {countsFail: boolean};
        state.countsFail = true;
        api.countEntries = (...args) => state.countsFail ? Promise.reject(new Error('Simulated failure')) : countEntries(...args);
      });
      const table = page.locator('[role="table"]');

      await page.getByRole('button', {name: 'Browse'}).click();

      await expect(table.getByText('Failed to load entries')).toBeVisible();
      await expect(table.locator('[data-skeleton]')).toHaveCount(0);
      await page.evaluate(() => (window as unknown as {countsFail: boolean}).countsFail = false);
      await table.getByRole('button', {name: 'Try again'}).click();
      await expect(table.getByText('Failed to load entries')).toHaveCount(0);
      await expect(table.locator('[role="row"]:not([data-skeleton])').first()).toBeVisible();
    });
  });
});
