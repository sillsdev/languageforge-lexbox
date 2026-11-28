import {type Locator, type Page, expect} from '@playwright/test';

/**
 * Component object for EntriesList.
 * Provides locators and common actions for virtual scrolling entry list.
 */
export class EntriesListComponent {
  readonly table: Locator;
  readonly vlist: Locator;
  readonly entryRows: Locator;
  readonly skeletons: Locator;
  readonly selectedEntry: Locator;
  readonly searchInput: Locator;

  constructor(readonly page: Page) {
    const table = this.table = page.locator('[role="table"]');
    this.vlist = table.locator('> div > div');
    this.entryRows = table.locator('[role="row"]');
    this.skeletons = table.locator('[data-skeleton]');
    this.selectedEntry = table.locator('[role="row"][aria-selected="true"]');
    this.searchInput = page.locator('input.real-input').first();
  }

  /**
   * Waits until the list has finished (re)loading for the current search/filter/sort.
   * Filter resets keep showing the previous list until the new rows are ready (no skeleton phase),
   * so "no skeletons" alone does not mean the list is up to date.
   */
  async waitForListLoaded(): Promise<void> {
    await expect(this.table).toHaveAttribute('aria-busy', 'false', {timeout: 5000});
    await this.waitForSkeletonsToResolve();
  }

  async waitForSkeletonsToResolve(): Promise<void> {
    await expect(this.skeletons).toHaveCount(0, {timeout: 5000});
  }

  async getVisibleEntryTexts(maxCount = 10): Promise<string[]> {
    const texts: string[] = [];
    const count = await this.entryRows.count();
    for (let i = 0; i < Math.min(count, maxCount); i++) {
      const text = await this.entryRows.nth(i).textContent();
      if (text) texts.push(text.trim());
    }
    return texts;
  }

  async measureItemHeight(): Promise<number> {
    await expect(this.entryRows.first()).toBeVisible();
    const firstBox = await this.entryRows.first().boundingBox();
    const secondBox = await this.entryRows.nth(1).boundingBox();
    if (!firstBox || !secondBox) throw new Error('Could not measure entry rows');
    return secondBox.y - firstBox.y;
  }

  async scrollToPixels(pixels: number): Promise<void> {
    await this.vlist.evaluate((el, target) => {
      el.scrollTop = target;
    }, pixels);
    await this.page.waitForTimeout(300);
  }

  async scrollToPercent(percent: number): Promise<void> {
    const scrollHeight = await this.vlist.evaluate((el) => el.scrollHeight);
    await this.scrollToPixels(scrollHeight * percent);
  }

  async scrollToEnd(): Promise<void> {
    await this.vlist.evaluate((el) => {
      el.scrollTop = el.scrollHeight;
    });
    await this.page.waitForTimeout(500);
    await this.waitForSkeletonsToResolve();
  }

  async getScrollHeight(): Promise<number> {
    return this.vlist.evaluate((el) => el.scrollHeight);
  }

  async getScrollTop(): Promise<number> {
    return this.vlist.evaluate((el) => el.scrollTop);
  }

  async selectEntryByIndex(index: number): Promise<string> {
    const entry = this.entryRows.nth(index);
    await expect(entry).toBeInViewport();
    const text = await entry.textContent();
    await entry.click();
    return text?.trim() ?? '';
  }

  async filterByText(text: string): Promise<void> {
    await this.searchInput.fill(text);
    // The list marks itself busy as soon as the search changes (before the debounced reset runs),
    // so after a short wait aria-busy reliably tells us whether the new results are in.
    await this.page.waitForTimeout(500);
    await this.waitForListLoaded();
  }

  async clearFilter(): Promise<void> {
    await this.searchInput.clear();
    await this.page.waitForTimeout(500);
    await this.waitForListLoaded();
  }

  entryWithText(text: string): Locator {
    return this.entryRows.filter({hasText: text}).first();
  }
}
