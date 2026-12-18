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

async function clearNote(page: Page, entryId: string): Promise<void> {
  await page.evaluate(async (id) => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const before = (await api.getEntry(id))!;
    await api.updateEntry(before, {...before, note: {}});
  }, entryId);
}

// The editor used to keep its old cursor position when its value was replaced from outside.
// Past the end of the new text, that threw "RangeError: Position N out of range" on the next edit.
test.describe('Rich-text field replaced from outside', () => {
  test.use({hasTouch: true, isMobile: true, viewport: {width: 390, height: 800}});

  test('a later edit does not throw once the field was cleared from outside', async ({page}) => {
    const pageErrors = collectPageErrors(page);
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    await page.evaluate(() => window.__PLAYWRIGHT_UTILS__.setHasHardwareKeyboard(false));

    const entryId = await projectPage.api.getEntryIdAtIndex(1);
    await projectPage.entriesList.selectEntryByIndex(1);
    await projectPage.entryView.waitForEntryLoaded();

    const note = page.locator('[data-field-id="note"] [contenteditable="true"]').first();
    await note.tap();
    await note.pressSequentially('abc');
    await page.keyboard.press('Enter');
    await expect(note).not.toBeFocused();
    await expect.poll(async () => JSON.stringify(await projectPage.api.getEntry(entryId))).toContain('abc');

    await clearNote(page, entryId);
    await expect(note).toHaveText('');

    // A DOM change while the browser's selection is elsewhere: ProseMirror maps its stored selection
    await note.evaluate((el) => {
      const span = document.createElement('span');
      span.textContent = 'x';
      el.prepend(span);
    });

    await expect(note).toContainText('x');
    expect(pageErrors).toEqual([]);
  });
});
