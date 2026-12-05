import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';

type GateWindow = Window & {
  entryLoadGate: (id: string) => Promise<void>;
  returnedEntryIds: string[];
};

/** Holds getEntry for `gatedId` until the returned release function is called; other entries load normally. */
async function gateGetEntry(page: Page, gatedId: string): Promise<() => void> {
  let release!: () => void;
  const gate = new Promise<void>((resolve) => (release = resolve));
  await page.exposeFunction('entryLoadGate', (id: string) => (id === gatedId ? gate : undefined));
  await page.evaluate(() => {
    const w = window as unknown as GateWindow;
    w.returnedEntryIds = [];
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const getEntry = api.getEntry.bind(api);
    api.getEntry = async (id) => {
      await w.entryLoadGate(id);
      const entry = await getEntry(id);
      w.returnedEntryIds.push(id);
      return entry;
    };
  });
  return release;
}

/** Opens entries B and C once, recording the heading each shows, then settles on entry A. */
async function visitEntries(projectPage: DemoProjectPage) {
  const heading = projectPage.page.locator('header h2[title]');
  const titles: string[] = [];
  for (const index of [1, 2]) {
    const {entryId} = await projectPage.api.getEntryAtIndex(index);
    await projectPage.entriesList.selectEntryByIndex(index);
    await expect(projectPage.page).toHaveURL(new RegExp(entryId));
    await expect(await projectPage.entryView.getLexemeInput())
      .toHaveValue(await projectPage.api.getEntryLexeme(entryId));
    await expect(projectPage.page.locator('.i-mdi-loading')).toHaveCount(0);
    titles.push((await heading.getAttribute('title'))!);
  }
  const [titleB, titleC] = titles;
  expect(titleB).not.toBe(titleC);
  await projectPage.entriesList.selectEntryByIndex(0);
  await expect(heading).not.toHaveAttribute('title', titleC);
  await projectPage.entryView.waitForEntryLoaded();
  return {heading, titleB, titleC};
}

async function waitForEntryReturned(page: Page, id: string) {
  await page.waitForFunction((id) => (window as unknown as GateWindow).returnedEntryIds.includes(id), id);
  // Let the resource's continuation and Svelte's flush run
  await page.waitForTimeout(200);
}

test.describe('Switching entries quickly', () => {
  test('a superseded entry load that lands late does not replace the current entry', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();

    const entryB = await projectPage.api.getEntryAtIndex(1);
    const entryC = await projectPage.api.getEntryAtIndex(2);
    const lexemeC = await projectPage.api.getEntryLexeme(entryC.entryId);

    const {heading, titleC} = await visitEntries(projectPage);

    const releaseB = await gateGetEntry(page, entryB.entryId);
    await projectPage.entriesList.selectEntryByIndex(1);
    await projectPage.entriesList.selectEntryByIndex(2);
    await expect(page).toHaveURL(new RegExp(entryC.entryId));

    const lexemeInput = await projectPage.entryView.getLexemeInput();
    await expect(heading).toHaveAttribute('title', titleC);
    await expect(lexemeInput).toHaveValue(lexemeC);

    releaseB();
    await waitForEntryReturned(page, entryB.entryId);

    await expect(page).toHaveURL(new RegExp(entryC.entryId));
    await expect(heading).toHaveAttribute('title', titleC);
    await expect(lexemeInput).toHaveValue(lexemeC);
  });

  test('the loading state holds until the latest entry load lands', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();

    const entryB = await projectPage.api.getEntryAtIndex(1);
    const entryC = await projectPage.api.getEntryAtIndex(2);
    const lexemeC = await projectPage.api.getEntryLexeme(entryC.entryId);

    const {heading, titleB, titleC} = await visitEntries(projectPage);

    // Gate C, so B (superseded) lands first while C is still in flight
    const releaseC = await gateGetEntry(page, entryC.entryId);
    await projectPage.entriesList.selectEntryByIndex(1);
    await projectPage.entriesList.selectEntryByIndex(2);
    await expect(page).toHaveURL(new RegExp(entryC.entryId));
    await waitForEntryReturned(page, entryB.entryId);

    await expect(heading).not.toHaveAttribute('title', titleB);
    await expect(page.locator('.i-mdi-loading')).toBeVisible();
    await expect(page.locator('[inert] [data-field-id="lexemeForm"]')).toHaveCount(1);

    releaseC();
    await expect(heading).toHaveAttribute('title', titleC);
    await expect(await projectPage.entryView.getLexemeInput()).toHaveValue(lexemeC);
    await expect(page.locator('.i-mdi-loading')).toHaveCount(0);
    await expect(page.locator('[inert] [data-field-id="lexemeForm"]')).toHaveCount(0);
  });
});
