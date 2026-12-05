import {expect, test, type Locator, type Page} from '@playwright/test';
import {DemoProjectPage} from './demo-project.page';
import {UserProjectRole} from '$lib/dotnet-types/generated-types/LcmCrdt/UserProjectRole';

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

      if (browserName === 'chromium') { // CDP touch events
        const box = (await page.locator('[data-slot=drawer-content]').boundingBox())!;
        const x = box.x + box.width / 2;
        let y = box.y + 20;
        const cdp = await page.context().newCDPSession(page);
        await cdp.send('Input.dispatchTouchEvent', {type: 'touchStart', touchPoints: [{x, y}]});
        for (let i = 0; i < 15; i++) {
          y += 20;
          await cdp.send('Input.dispatchTouchEvent', {type: 'touchMove', touchPoints: [{x, y}]});
        }
        await cdp.send('Input.dispatchTouchEvent', {type: 'touchEnd', touchPoints: []});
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
  });

  test('a delete prompt covers the dialog it was opened from and hands focus back', async ({page}) => {
    const {manage, trash} = await openManageCustomViews(page);
    expect(await isCovered(trash)).toBe(false);
    await trash.click();
    const alert = page.getByRole('alertdialog');
    await expect(alert).toBeVisible();
    await expect.poll(() => isCovered(trash)).toBe(true);

    await page.keyboard.press('Escape');
    await expect(alert).toHaveCount(0);
    await expect(manage).toBeVisible();
    await expect(trash).toBeFocused();
  });

  test('the page stays dimmed while one dialog replaces another', async ({page}) => {
    const {manage} = await openManageCustomViews(page);
    await page.waitForTimeout(400); // let the overlay finish fading in
    await page.evaluate(() => {
      const w = window as unknown as {minDim: number};
      w.minDim = 1;
      function sample() {
        let light = 1;
        for (const overlay of document.querySelectorAll('[data-slot$=overlay]')) {
          const style = getComputedStyle(overlay);
          const channels = style.backgroundColor.match(/[\d.]+/g) ?? [];
          const alpha = channels.length === 4 ? Number(channels[3]) : 1;
          if (style.display !== 'none') light *= 1 - alpha * Number(style.opacity);
        }
        w.minDim = Math.min(w.minDim, 1 - light);
        requestAnimationFrame(sample);
      }
      requestAnimationFrame(sample);
    });
    await manage.getByRole('button', {name: 'New Custom View'}).click();
    await expect(page.getByRole('dialog', {name: 'Create Custom View'})).toBeVisible();
    await page.waitForTimeout(500);
    const minDim = await page.evaluate(() => (window as unknown as {minDim: number}).minDim);
    expect(minDim).toBeGreaterThan(0.3);
  });
});
