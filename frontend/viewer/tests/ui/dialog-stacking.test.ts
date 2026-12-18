import {expect, test, type CDPSession, type Locator, type Page} from '@playwright/test';
import {DemoProjectPage} from './demo-project.page';
import {UserProjectRole} from '$lib/dotnet-types/generated-types/LcmCrdt/UserProjectRole';
import {ViewBase} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ViewBase';

async function openManageCustomViews(page: Page) {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  await page.evaluate((role) => window.__PLAYWRIGHT_UTILS__.setProjectRole(role), UserProjectRole.Manager);
  await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).click();
  await page.getByRole('button', {name: 'Manage custom views'}).click();
  const manage = page.getByRole('dialog', {name: 'Manage Custom Views'});
  await expect(manage).toBeVisible();
  const trash = manage.getByRole('button').filter({has: page.locator('.i-mdi-trash-can-outline')}).first();
  return {manage, trash};
}

/** Whether a tap in the middle of the element would land on something else, such as an overlay */
function isCovered(locator: Locator) {
  return locator.evaluate((el) => {
    const rect = el.getBoundingClientRect();
    const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
    return !!hit && !el.contains(hit);
  });
}

/** Drags a finger vertically through `offsets` from just below the top of `locator` (CDP, so chromium only) */
async function touchDrag(page: Page, locator: Locator, offsets: number[]) {
  const box = (await locator.boundingBox())!;
  const x = box.x + box.width / 2;
  const y = box.y + 20;
  const cdp: CDPSession = await page.context().newCDPSession(page);
  await cdp.send('Input.dispatchTouchEvent', {type: 'touchStart', touchPoints: [{x, y}]});
  for (const dy of offsets) {
    await cdp.send('Input.dispatchTouchEvent', {type: 'touchMove', touchPoints: [{x, y: y + dy}]});
    await page.waitForTimeout(16);
  }
  // Hold still before lifting: a release while moving flings, and Chrome spends the next tap on stopping the fling
  await page.waitForTimeout(150);
  await cdp.send('Input.dispatchTouchEvent', {type: 'touchMove', touchPoints: [{x, y: y + offsets.at(-1)!}]});
  await cdp.send('Input.dispatchTouchEvent', {type: 'touchEnd', touchPoints: []});
}

/** Starts recording the weakest dim that the overlays give the page together, frame by frame */
function trackMinDim(page: Page) {
  return page.evaluate(() => {
    const w = window as unknown as {minDim: number};
    w.minDim = 1;
    function sample() {
      let light = 1;
      for (const overlay of document.querySelectorAll('[data-slot$=overlay]')) {
        const style = getComputedStyle(overlay);
        // the dim is painted by the overlay's ::before (see app.css)
        const channels = getComputedStyle(overlay, '::before').backgroundColor.match(/[\d.]+/g) ?? [];
        const alpha = channels.length === 4 ? Number(channels[3]) : 1;
        if (style.display !== 'none') light *= 1 - alpha * Number(style.opacity);
      }
      w.minDim = Math.min(w.minDim, 1 - light);
      requestAnimationFrame(sample);
    }
    requestAnimationFrame(sample);
  });
}

function minDim(page: Page) {
  return page.evaluate(() => (window as unknown as {minDim: number}).minDim);
}

test.describe('Dialog stacking', () => {
  test.describe('on mobile', () => {
    test.use({hasTouch: true, viewport: {width: 390, height: 844}});

    test('a delete prompt covers the drawer it was opened from', async ({page, browserName}) => {
      const {manage, trash} = await openManageCustomViews(page);
      await page.waitForTimeout(600); // drawer slide-in
      expect(await isCovered(trash)).toBe(false);
      await trash.tap();
      const alert = page.getByRole('alertdialog');
      await expect(alert).toBeVisible();
      await expect.poll(() => isCovered(trash)).toBe(true);

      if (browserName === 'chromium') {
        await touchDrag(page, manage, Array.from({length: 15}, (_, i) => (i + 1) * 20));
        await page.waitForTimeout(600); // the drawer's close animation, if the swipe got through
        await expect(alert).toBeVisible();
        await expect(manage).toBeVisible();
      }

      await alert.getByRole('button', {name: 'Don\'t delete'}).tap();
      await expect(alert).toHaveCount(0);
      await expect(manage).toBeVisible();
      await trash.tap();
      await expect(alert).toBeVisible();
    });

    test('the page stays dimmed when a prompt opens over a drawer that was dragged', async ({page, browserName}) => {
      test.skip(browserName !== 'chromium', 'CDP touch events');
      const {manage, trash} = await openManageCustomViews(page);
      await page.waitForTimeout(600); // drawer slide-in
      // A drag that doesn't close the drawer: vaul leaves an inline transition on its overlay
      await touchDrag(page, manage, [12, 24, 36, 24, 12, 2]);
      await page.waitForTimeout(600); // the drawer settles back
      await expect(page.locator('[data-slot=drawer-overlay]')).toHaveAttribute('style', /transition/);

      await trackMinDim(page);
      await trash.tap();
      await expect(page.getByRole('alertdialog')).toBeVisible();
      await page.waitForTimeout(500);
      expect(await minDim(page)).toBeGreaterThan(0.4);
    });

    test('the page works after a select drawer and its dialog close right after each other', async ({page}) => {
      const projectPage = new DemoProjectPage(page);
      await projectPage.goto();
      const newWord = page.getByRole('button', {name: 'New', exact: true});
      await newWord.tap();
      const dialog = page.getByRole('dialog', {name: 'New Word'});
      await dialog.locator('[data-field-id="partOfSpeechId"]').getByRole('combobox').tap();
      await expect(page.getByRole('option').first()).toBeVisible();
      await page.waitForTimeout(600); // drawer slide-in

      await page.keyboard.press('Escape');
      await page.keyboard.press('Escape');
      await expect(dialog).toHaveCount(0);
      await page.waitForTimeout(700); // vaul puts back the body style it saved 500ms after the drawer closed
      await expect(page.locator('body')).not.toHaveCSS('pointer-events', 'none');
      await newWord.tap();
      await expect(dialog).toBeVisible();
    });
  });

  test('a delete prompt covers the dialog it was opened from and hands focus back', async ({page}) => {
    const {manage, trash} = await openManageCustomViews(page);
    expect(await isCovered(trash)).toBe(false);
    // The dialog autofocuses in a requestAnimationFrame, which headless Linux WebKit can run seconds late,
    // taking focus from wherever it has moved by then
    await expect.poll(() => manage.evaluate((el) => el.contains(document.activeElement))).toBe(true);
    // Keyboard, not click: WebKit doesn't focus a clicked button, so there would be no focus to hand back
    await trash.focus();
    await page.keyboard.press('Enter');
    const alert = page.getByRole('alertdialog');
    await expect(alert).toBeVisible();
    await expect.poll(() => isCovered(trash)).toBe(true);

    await page.keyboard.press('Escape');
    await expect(alert).toHaveCount(0);
    await expect(manage).toBeVisible();
    await expect(trash).toBeFocused();
  });

  test('a prompt stays on top when the window narrows to mobile under it', async ({page}) => {
    const {manage, trash} = await openManageCustomViews(page);
    await trash.click();
    const alert = page.getByRole('alertdialog');
    await expect(alert).toBeVisible();

    await page.setViewportSize({width: 390, height: 844});
    await expect(alert).toBeVisible();
    await expect.poll(() => isCovered(alert.getByRole('button', {name: 'Don\'t delete'}))).toBe(false);
    await page.keyboard.press('Escape');
    await expect(alert).toHaveCount(0);
    await expect(manage).toBeVisible();
  });

  test('Back closes a dialog that stays open when the window narrows to mobile', async ({page}) => {
    await new DemoProjectPage(page).goto();
    await page.getByRole('button', {name: 'Help & More'}).click();
    await page.getByRole('button', {name: 'Feedback & Support'}).click();
    const feedback = page.getByRole('dialog', {name: 'Feedback & Support'});
    await expect(feedback).toBeVisible();

    const url = page.url();
    await page.setViewportSize({width: 390, height: 844});
    await expect.poll(() => page.evaluate(() => (history.state as {key?: string} | null)?.key)).toBe('responsive-dialog');
    await page.goBack();
    await expect(feedback).toHaveCount(0);
    await expect(page).toHaveURL(url);
  });

  test.describe('on a tablet', () => {
    test.use({viewport: {width: 900, height: 1000}});

    test('a dialog opened from the overlay sidebar dims the sidebar as much as the page', async ({page}) => {
      await page.emulateMedia({colorScheme: 'dark'});
      await new DemoProjectPage(page).goto();
      await page.getByRole('button', {name: 'Toggle Sidebar'}).first().click();
      const sidebar = page.locator('[data-slot=sidebar][data-overlay]');
      await expect(sidebar).toBeVisible();
      await sidebar.getByRole('button', {name: 'Help & More'}).click();
      await sidebar.getByRole('button', {name: 'Feedback & Support'}).click();
      await expect(page.getByRole('dialog', {name: 'Feedback & Support'})).toBeVisible();
      await expect(sidebar).toBeVisible();

      // The sidebar's own overlay dims only the page beside it, so it has to fade like a covered layer's
      const sheetOverlay = page.locator('[data-slot=sheet-overlay]');
      await expect.poll(() => sheetOverlay.evaluate((el) => {
        const channels = getComputedStyle(el, '::before').backgroundColor.match(/[\d.]+/g) ?? [];
        const ownAlpha = Number(getComputedStyle(el).backgroundColor.match(/[\d.]+/g)?.[3] ?? 0);
        return Math.max(channels.length === 4 ? Number(channels[3]) : 0, ownAlpha);
      })).toBeLessThan(0.15);
    });
  });

  test('the page stays dimmed while one dialog replaces another', async ({page}) => {
    const {manage} = await openManageCustomViews(page);
    await page.waitForTimeout(400); // let the overlay finish fading in
    await trackMinDim(page);
    await manage.getByRole('button', {name: 'New Custom View'}).click();
    await expect(page.getByRole('dialog', {name: 'Create Custom View'})).toBeVisible();
    await page.waitForTimeout(500);
    expect(await minDim(page)).toBeGreaterThan(0.4);
  });

  test('the page stays dimmed when a dialog over another one closes without animating', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    await page.evaluate((base) => window.__PLAYWRIGHT_UTILS__.addCustomView({
      id: crypto.randomUUID(),
      name: 'Components',
      base,
      entryFields: [{fieldId: 'lexemeForm'}, {fieldId: 'components'}],
      senseFields: [{fieldId: 'gloss'}],
      exampleFields: [{fieldId: 'sentence'}],
    }), ViewBase.FwLite);
    await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).click();
    await page.getByRole('radio', {name: 'Components (Lite)'}).click();
    await page.keyboard.press('Escape');
    await projectPage.entriesList.entryRows.first().click();
    await page.getByRole('button', {name: 'Component'}).click();
    const picker = page.getByRole('dialog');
    await picker.getByPlaceholder(/Find/).fill('qtxnothing');
    await picker.getByRole('button', {name: 'Add new word'}).click();
    // NewEntryDialog renders inside {#if open}, so closing it unmounts it at once
    const newWord = page.getByRole('dialog', {name: 'New Word'});
    await expect(newWord).toBeVisible();
    await page.waitForTimeout(400); // let the overlays settle

    await trackMinDim(page);
    await newWord.getByRole('button', {name: 'Cancel'}).click();
    await expect(newWord).toHaveCount(0);
    await page.waitForTimeout(400);
    expect(await minDim(page)).toBeGreaterThan(0.4);
  });
});
