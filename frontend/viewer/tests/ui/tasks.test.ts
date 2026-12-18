import {expect, test} from '@playwright/test';

const tasksUrl = '/testing/project-view/tasks';

test('tasks page: open, close, deep-link back, help card', async ({page}) => {
  await page.goto(tasksUrl);
  await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();

  let taskId = '';
  let otherTaskId = '';
  await test.step('picking a multi-language field shows its languages; starting a task opens it', async () => {
    // Rows that start a task directly carry data-task-id; the others have a language step.
    const field = page.locator('[data-field-key]:not([data-task-id])').first();
    await field.click();
    await expect(page).toHaveURL(/[?&]field=/);
    await expect(page.locator('#task-languages-heading')).toBeVisible();
    const languageRow = page.locator('[data-task-id]:not([data-field-key])').first();
    await expect(languageRow).toBeVisible();
    taskId = (await languageRow.getAttribute('data-task-id'))!;
    otherTaskId = (await page.locator('[data-task-id]:not([data-field-key])').nth(1).getAttribute('data-task-id'))!;
    await languageRow.click();
    await expect(page).toHaveURL(new RegExp(`[?&]taskId=${taskId}`));
    await expect(page.getByRole('button', {name: 'Back to tasks'}).first()).toBeVisible();
  });

  await test.step('Back button returns to the list, focuses the task row, and lists it under Recent', async () => {
    await page.getByRole('button', {name: 'Back to tasks'}).first().click();
    await expect(page).not.toHaveURL(/taskId=/);
    await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();
    await expect(page.locator(`[data-task-id="${taskId}"]`)).toBeFocused();
    await expect(page.getByRole('heading', {name: 'Recent'})).toBeVisible();
    await expect(page.locator(`[data-recent-task-id="${taskId}"]`)).toBeVisible();
  });

  await test.step('a deep-linked task counts as recent, and browser Back after closing it does not reopen it', async () => {
    await page.goto(`${tasksUrl}?taskId=${otherTaskId}`);
    await expect(page.getByRole('button', {name: 'Back to tasks'}).first()).toBeVisible();
    await page.getByRole('button', {name: 'Back to tasks'}).first().click();
    await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();
    await expect(page.locator(`[data-recent-task-id="${otherTaskId}"]`)).toBeVisible();
    await page.goBack();
    await expect(page).not.toHaveURL(/taskId=/);
    await expect(page.getByRole('button', {name: 'Back to tasks'})).toHaveCount(0);
  });

  await test.step('help card stays dismissed after reload', async () => {
    // Opening a task above already dismissed it; reopen it to test dismissing explicitly.
    await page.goto(tasksUrl);
    const help = page.getByRole('button', {name: 'How tasks work'});
    await help.click();
    await expect(page.locator('#tasks-help')).toBeVisible();
    await page.getByRole('button', {name: 'Got it'}).click();
    await expect(page.locator('#tasks-help')).toBeHidden();
    await page.reload();
    await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();
    await expect(page.locator('#tasks-help')).toBeHidden();
  });
});

test('tasks page: Back skips field picks on desktop but steps out of a field on phones', async ({page}) => {
  const multiLanguageField = page.locator('[data-field-key]:not([data-task-id])');

  await test.step('desktop: picking fields replaces history', async () => {
    await page.goto('/testing/project-view/browse');
    await page.goto(tasksUrl);
    await multiLanguageField.nth(0).click();
    await multiLanguageField.nth(1).click();
    await expect(page).toHaveURL(/[?&]field=/);
    await page.goBack();
    await expect(page).toHaveURL(/\/browse/);
  });

  await test.step('phone: Back leaves the picked field', async () => {
    await page.setViewportSize({width: 375, height: 812});
    await page.goto(tasksUrl);
    await multiLanguageField.first().click();
    await expect(page.locator('#task-languages-heading')).toBeVisible();
    await page.goBack();
    await expect(page).not.toHaveURL(/field=/);
    await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();
  });
});

type DoubleSaveWindow = {senseSaves: number, holdIndexLookups?: Promise<void>, releaseIndexLookups?: () => void};

test('task drawer: Next again while moving to the next entry does not save the subject twice', async ({page}) => {
  await page.goto(`${tasksUrl}?taskId=missing-part-of-speech`);
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  await page.evaluate(async () => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const w = window as unknown as DoubleSaveWindow;
    w.senseSaves = 0;
    const updateSense = api.updateSense.bind(api);
    api.updateSense = async (...args) => {
      w.senseSaves++;
      const result = await updateSense(...args);
      // Like a slow real save: the list drops the saved entry first, so finding the next one asks the api.
      while ([...document.querySelectorAll('[role=row]')].some(row => row.textContent?.includes('doublesave'))) {
        await new Promise(resolve => setTimeout(resolve, 50));
      }
      return result;
    };
    const getEntryIndex = api.getEntryIndex.bind(api);
    api.getEntryIndex = async (...args) => {
      await w.holdIndexLookups;
      return getEntryIndex(...args);
    };
    const id = crypto.randomUUID();
    await api.createEntry({
      id, lexemeForm: {seh: '!!doublesave'}, citationForm: {}, note: {}, literalMeaning: {},
      senses: [{id: crypto.randomUUID(), entryId: id, gloss: {en: 'gloss'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []}],
      components: [], complexForms: [], complexFormTypes: [], publishIn: [],
    } as unknown as Parameters<typeof api.createEntry>[0], {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
  });

  await page.getByRole('row', {name: /doublesave/}).click();
  const dialog = page.getByRole('dialog');
  const progress = dialog.getByRole('progressbar', {name: 'Progress'});
  await expect(progress).toHaveAttribute('aria-valuetext', '0 of 10 done');
  await dialog.getByRole('combobox').first().click();
  await page.getByRole('option', {checked: false}).first().click();
  await page.evaluate(() => {
    const w = window as unknown as DoubleSaveWindow;
    w.holdIndexLookups = new Promise(resolve => w.releaseIndexLookups = resolve);
  });
  const next = dialog.getByRole('button', {name: 'Next'});
  await next.click();
  await expect(progress).toHaveAttribute('aria-valuetext', '1 of 10 done');
  await next.click();
  await page.evaluate(() => (window as unknown as DoubleSaveWindow).releaseIndexLookups!());

  await expect(dialog.getByText('!!doublesave')).toBeHidden();
  expect(await page.evaluate(() => (window as unknown as DoubleSaveWindow).senseSaves)).toBe(1);
});

test('task drawer: a ticked semantic domain is saved by Next and dropped by Skip, with the list still open', async ({page}) => {
  await page.goto(`${tasksUrl}?taskId=missing-semantic-domain`);
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  const [nextEntryId, skipEntryId] = await page.evaluate(async () => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const ids: string[] = [];
    for (const headword of ['!!onedomain', '!!skipdomain']) {
      const id = crypto.randomUUID();
      await api.createEntry({
        id, lexemeForm: {seh: headword}, citationForm: {}, note: {}, literalMeaning: {},
        senses: [{id: crypto.randomUUID(), entryId: id, gloss: {en: 'gloss'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []}],
        components: [], complexForms: [], complexFormTypes: [], publishIn: [],
      } as unknown as Parameters<typeof api.createEntry>[0], {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
      ids.push(id);
    }
    return ids;
  });
  function savedDomains(entryId: string) {
    return page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.senses[0].semanticDomains.map((d) => d.name['en']);
    }, entryId);
  }

  await page.getByRole('row', {name: /onedomain/}).click();
  const dialog = page.getByRole('dialog');
  const next = dialog.getByRole('button', {name: 'Next'});
  const progress = dialog.getByRole('progressbar', {name: 'Progress'});
  async function tickFruit() {
    await expect(next).toBeDisabled();
    await dialog.locator('[data-field-id="semanticDomains"]').getByRole('combobox').click();
    await page.getByRole('option', {name: 'Fruit'}).click();
    await expect(page.getByRole('option', {name: 'Fruit'})).toHaveAttribute('aria-checked', 'true');
    await expect(next).toBeEnabled();
  }

  await test.step('Next saves the tick', async () => {
    await tickFruit();
    await next.click();
    await expect(progress).toHaveAttribute('aria-valuetext', /^1 of /);
    expect(await savedDomains(nextEntryId)).toEqual(['Fruit']);
  });

  await test.step('Skip drops the tick instead of passing it on to the next subject', async () => {
    await expect(dialog.getByText('!!skipdomain').first()).toBeVisible();
    await tickFruit();
    await dialog.getByRole('button', {name: 'Skip'}).click();
    await expect(dialog.getByText('!!skipdomain')).toBeHidden();
    await expect(next).toBeDisabled();
    await expect(progress).toHaveAttribute('aria-valuetext', /^1 of /);
    expect(await savedDomains(skipEntryId)).toEqual([]);
  });
});

test('task drawer on a phone: a semantic domain picked in the drawer list stays picked after Done', async ({page}) => {
  await page.setViewportSize({width: 375, height: 812});
  await page.goto(`${tasksUrl}?taskId=missing-semantic-domain`);
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  const entryId = await page.evaluate(async () => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const id = crypto.randomUUID();
    await api.createEntry({
      id, lexemeForm: {seh: '!!phonedomain'}, citationForm: {}, note: {}, literalMeaning: {},
      senses: [{id: crypto.randomUUID(), entryId: id, gloss: {en: 'gloss'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []}],
      components: [], complexForms: [], complexFormTypes: [], publishIn: [],
    } as unknown as Parameters<typeof api.createEntry>[0], {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
    return id;
  });

  await page.getByRole('row', {name: /phonedomain/}).click();
  const field = page.locator('[data-field-id="semanticDomains"]');
  const next = page.getByRole('button', {name: 'Next'});
  await expect(next).toBeDisabled();
  await field.getByRole('combobox').click();
  await page.getByRole('option', {name: 'Fruit'}).click();
  await expect(page.getByRole('option', {name: 'Fruit'})).toHaveAttribute('aria-checked', 'true');
  await page.getByRole('button', {name: 'Done', exact: true}).last().click();
  await expect(page.getByRole('option', {name: 'Fruit'})).toBeHidden();

  await expect(field.getByRole('combobox')).toContainText('Fruit');
  await expect(next).toBeEnabled();
  await next.click();
  await expect(page.getByRole('progressbar', {name: 'Progress'})).toHaveAttribute('aria-valuetext', /^1 of /);
  expect(await page.evaluate(async (id) => {
    const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
    return entry?.senses[0].semanticDomains.map((d) => d.name['en']);
  }, entryId)).toEqual(['Fruit']);
});

test('read-only projects send /tasks to Browse and hide Tasks in the sidebar', async ({page}) => {
  await page.goto(tasksUrl);
  await expect(page.getByRole('heading', {name: 'All tasks'})).toBeVisible();

  await page.evaluate(async () => {
    await window.__PLAYWRIGHT_UTILS__.setWrite(false);
  });
  await expect(page).toHaveURL(/\/browse/);
  await expect(page.getByRole('heading', {name: 'All tasks'})).toHaveCount(0);
  await expect(page.getByRole('button', {name: 'Tasks', exact: true})).toHaveCount(0);
});

test('task drawer: a tall entry on a short screen keeps Next on screen', async ({page}) => {
  await page.setViewportSize({width: 375, height: 420});
  await page.goto(`${tasksUrl}?taskId=sense-no-gloss-en`);
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi);
  await page.evaluate(async () => {
    const id = crypto.randomUUID();
    function sense() {
      return {
        id: crypto.randomUUID(), entryId: id, gloss: {}, semanticDomains: [], exampleSentences: [], pictures: [],
        definition: {en: {spans: [{text: 'a definition long enough to wrap over a couple of lines on a phone', ws: 'en'}]}},
      };
    }
    await window.__PLAYWRIGHT_UTILS__.demoApi.createEntry({
      id, lexemeForm: {seh: '!!tallentry'}, citationForm: {}, note: {}, literalMeaning: {},
      senses: [sense(), sense()],
      components: [], complexForms: [], complexFormTypes: [], publishIn: [],
    } as unknown as Parameters<typeof window.__PLAYWRIGHT_UTILS__.demoApi.createEntry>[0], {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
  });

  await page.getByRole('row', {name: /tallentry/}).click();
  const dialog = page.getByRole('dialog');
  const gloss = dialog.getByRole('textbox', {name: 'Eng'});
  // fill() scrolls the field into view itself, so check it opened on screen first
  await expect(gloss).toBeFocused();
  await expect(gloss).toBeInViewport({ratio: 1});
  await gloss.fill('gloss');
  const next = dialog.getByRole('button', {name: 'Next'});
  await expect(next).toBeInViewport({ratio: 1});
  await next.click();
  await expect(dialog.getByRole('progressbar', {name: 'Progress'})).toHaveAttribute('aria-valuetext', '1 of 10 done');
});
