import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';
import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

// The multi-select saves each toggle at once, while the list stays open.
test.describe('Multi-select save', () => {
  let projectPage: DemoProjectPage;

  test.beforeEach(async ({page}) => {
    projectPage = new DemoProjectPage(page);
    await projectPage.goto();
  });

  async function createEntryWithSense(page: Page, headword: string): Promise<string> {
    return page.evaluate(async ({hw, morphType}) => {
      const id = crypto.randomUUID();
      await window.__PLAYWRIGHT_UTILS__.demoApi.createEntry({
        id,
        lexemeForm: {seh: hw},
        citationForm: {},
        senses: [{id: crypto.randomUUID(), entryId: id, gloss: {en: 'gloss'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []}],
        note: {},
        literalMeaning: {},
        morphType,
        components: [],
        complexForms: [],
        complexFormTypes: [],
        publishIn: [],
        homographNumber: 0,
      }, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
      return id;
    }, {hw: headword, morphType: MorphTypeKind.Stem});
  }

  function senseDomainNames(page: Page, entryId: string): Promise<string[]> {
    return page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.senses[0].semanticDomains.map((d) => d.name['en'] ?? '') ?? [];
    }, entryId);
  }

  async function openDomainPicker(page: Page, headword: string, filter = headword) {
    await projectPage.entriesList.filterByText(filter);
    await projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'}).filter({hasText: headword}).click();
    await page.locator('[data-field-id="semanticDomains"]').getByRole('combobox').click();
    await expect(page.getByRole('option', {name: 'Fruit'})).toBeVisible();
  }

  test('closing without toggling keeps a change made elsewhere meanwhile', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsremote');
    await openDomainPicker(page, 'qmsremote');

    await page.evaluate(async (id) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const before = (await api.getEntry(id))!;
      const animal = (await api.getSemanticDomains()).find((d) => d.name['en'] === 'Animal')!;
      const after = structuredClone(before);
      after.senses[0].semanticDomains = [animal];
      await api.updateEntry(before, after);
    }, entryId);
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Animal']);

    await page.keyboard.press('Escape');
    await expect(page.getByRole('option', {name: 'Fruit'})).toBeHidden();
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Animal']);
  });

  test('a toggle keeps a change made elsewhere while the list is open', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsmerge');
    await openDomainPicker(page, 'qmsmerge');

    await page.evaluate(async (id) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const before = (await api.getEntry(id))!;
      const animal = (await api.getSemanticDomains()).find((d) => d.name['en'] === 'Animal')!;
      const after = structuredClone(before);
      after.senses[0].semanticDomains = [animal];
      await api.updateEntry(before, after);
    }, entryId);
    await expect(page.getByRole('option', {name: 'Animal'})).toHaveAttribute('aria-checked', 'true');

    await page.getByRole('option', {name: 'Fruit'}).click();
    await expect.poll(async () => (await senseDomainNames(page, entryId)).sort()).toEqual(['Animal', 'Fruit']);
  });

  test('the open trigger says Done, and clicking it closes and saves', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsdone');
    const trigger = page.locator('[data-field-id="semanticDomains"]').getByRole('combobox');
    await openDomainPicker(page, 'qmsdone');
    await expect(trigger.getByText('Done')).toBeVisible();
    await page.getByRole('option', {name: 'Fruit'}).click();

    await trigger.click();

    await expect(trigger).toHaveAttribute('aria-expanded', 'false');
    await expect(trigger.getByText('Done')).toBeHidden();
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Fruit']);
  });

  test('a toggle reaches a new meaning when Add Meaning is clicked with the list open', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsaddsense');
    await projectPage.entriesList.filterByText('qmsaddsense');
    await projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'}).filter({hasText: 'qmsaddsense'}).click();
    await page.getByRole('button', {name: 'Add Meaning'}).first().click();
    const dialog = page.getByRole('dialog');
    await dialog.locator('[data-field-id="gloss"] input').first().fill('second');
    await dialog.locator('[data-field-id="semanticDomains"]').getByRole('combobox').click();
    await page.getByRole('option', {name: 'Fruit'}).click();

    // One click both closes the list and submits the dialog.
    await dialog.getByRole('button', {name: 'Add Meaning'}).click();

    await expect(dialog).toBeHidden();
    await expect.poll(() => page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.senses.map((s) => s.semanticDomains.map((d) => d.name['en']));
    }, entryId)).toEqual([[], ['Fruit']]);
  });

  test('a toggle is saved when the editor goes away while the list is open', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsunmount');
    await openDomainPicker(page, 'qmsunmount');
    await page.getByRole('option', {name: 'Fruit'}).click();
    await expect(page.getByRole('option', {name: 'Fruit'})).toHaveAttribute('aria-checked', 'true');

    await page.evaluate(() => history.back());

    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Fruit']);
  });

  // The demo api replaces the entry with `after`; the real one applies the diff from `before`.
  async function recordSlowSaveBases(page: Page) {
    await page.evaluate(() => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const w = window as unknown as {saveBases: string[][]};
      w.saveBases = [];
      const updateEntry = api.updateEntry.bind(api);
      api.updateEntry = async (before, after) => {
        w.saveBases.push(before.senses[0].semanticDomains.map((d) => d.name['en'] ?? ''));
        await new Promise((resolve) => setTimeout(resolve, 1000));
        return updateEntry(before, after);
      };
    });
  }

  function saveBases(page: Page) {
    return page.evaluate(() => (window as unknown as {saveBases: string[][]}).saveBases);
  }

  test('unticking while the tick is still saving diffs against the saved tick', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsslow');
    await recordSlowSaveBases(page);
    await openDomainPicker(page, 'qmsslow');
    const fruit = page.getByRole('option', {name: 'Fruit'});
    await fruit.click();
    await fruit.click();
    await expect(fruit).toHaveAttribute('aria-checked', 'false');

    await expect.poll(() => saveBases(page)).toEqual([[], ['Fruit']]);
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual([]);
  });

  test('unticking then opening another entry before the tick saves still diffs against the saved tick', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsswitcha');
    await createEntryWithSense(page, 'qmsswitchb');
    await recordSlowSaveBases(page);
    await openDomainPicker(page, 'qmsswitcha', 'qmsswitch');
    const fruit = page.getByRole('option', {name: 'Fruit'});
    await fruit.click();
    await fruit.click();
    await page.keyboard.press('Escape');
    await projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'}).filter({hasText: 'qmsswitchb'}).click();
    expect(await saveBases(page)).toEqual([[]]);

    await expect.poll(() => saveBases(page)).toEqual([[], ['Fruit']]);
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual([]);
  });
});
