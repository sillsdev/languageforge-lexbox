import {type Locator, type Page, expect} from '@playwright/test';

/**
 * Component object for EntriesList.
 * Provides locators and common actions for virtual scrolling entry list.
 */
export class EntriesListComponent {
  readonly vlist: Locator;
  readonly entryRows: Locator;
  readonly skeletons: Locator;
  readonly selectedEntry: Locator;
  readonly searchInput: Locator;
  readonly table: Locator;
  readonly showSelectedButton: Locator;

  constructor(readonly page: Page) {
    const table = this.table = page.locator('[role="table"]');
    this.vlist = table.locator('> div > div');
    this.entryRows = table.locator('[role="row"]');
    this.skeletons = table.locator('[data-skeleton]');
    this.selectedEntry = table.locator('[role="row"][aria-selected="true"]');
    this.searchInput = page.locator('input.real-input').first();
    this.showSelectedButton = page.getByRole('button', {name: 'Show selected'});
  }

  async waitForSkeletonsToResolve(): Promise<void> {
    await expect(this.skeletons).toHaveCount(0, {timeout: 5000});
  }

  // The old results stay on screen while a new query loads, so skeletons alone don't show it's done.
  async waitForResults(): Promise<void> {
    await expect(this.table).not.toHaveAttribute('aria-busy', 'true', {timeout: 5000});
    await this.waitForSkeletonsToResolve();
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

  /** Scrolls like a user would (setting scrollTop directly doesn't count as user scrolling). */
  async wheelScroll(deltaY: number): Promise<void> {
    await this.vlist.hover();
    await this.page.mouse.wheel(0, deltaY);
    await this.page.waitForTimeout(500);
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

  /** Rendered rows include an off-screen buffer, so pick by position rather than by nth(). */
  async selectFirstFullyVisibleEntry(): Promise<string> {
    const index = await this.vlist.evaluate((list) => {
      const listRect = list.getBoundingClientRect();
      const rows = [...list.querySelectorAll('[role="row"]')];
      return rows.findIndex(row => {
        const rect = row.getBoundingClientRect();
        return rect.top >= listRect.top && rect.bottom <= listRect.bottom;
      });
    });
    if (index < 0) throw new Error('No fully visible entry row');
    return this.selectEntryByIndex(index);
  }

  async filterByText(text: string): Promise<void> {
    await this.searchInput.fill(text);
    await this.page.waitForTimeout(500);
    await this.waitForResults();
  }

  async clearFilter(): Promise<void> {
    await this.searchInput.clear();
    await this.page.waitForTimeout(500);
    await this.waitForResults();
  }

  entryWithText(text: string): Locator {
    return this.entryRows.filter({hasText: text}).first();
  }
}
