import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';
import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

// Like text fields, the multi-select writes each toggle into the entry at once but saves once, when the list closes.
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

  test('shows the current domain title without rewriting a stale sense', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsrename');
    await page.evaluate(async (id) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const before = (await api.getEntry(id))!;
      const after = structuredClone(before);
      const fruit = (await api.getSemanticDomains()).find((d) => d.name['en'] === 'Fruit')!;
      after.senses[0].semanticDomains = [{...fruit, name: {en: 'Former title'}}];
      await api.updateEntry(before, after);
    }, entryId);
    await projectPage.entriesList.filterByText('qmsrename');
    await projectPage.entriesList.entryRows.filter({hasText: 'qmsrename'}).filter({hasNotText: 'Add to dictionary'}).click();
    const field = page.locator('[data-field-id="semanticDomains"]');
    await expect(field).toContainText('Fruit');
    await expect(field).not.toContainText('Former title');
    await field.getByRole('combobox').click();
    await expect(page.getByRole('option', {name: 'Fruit'})).toHaveAttribute('aria-checked', 'true');
    await page.keyboard.press('Escape');
    expect(await senseDomainNames(page, entryId)).toEqual(['Former title']);
  });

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

  test('a toggle and changes made elsewhere meanwhile all survive closing', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsmerge');
    await openDomainPicker(page, 'qmsmerge');
    const fruit = page.getByRole('option', {name: 'Fruit'});
    const animal = page.getByRole('option', {name: 'Animal'});
    await fruit.click();

    function setDomainsElsewhere(names: string[]) {
      return page.evaluate(async ({id, names}) => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const before = (await api.getEntry(id))!;
        const domains = await api.getSemanticDomains();
        const after = structuredClone(before);
        after.senses[0].semanticDomains = names.map((name) => domains.find((d) => d.name['en'] === name)!);
        await api.updateEntry(before, after);
      }, {id: entryId, names});
    }
    // A change that agrees with the tick must not make a later one undo it.
    await setDomainsElsewhere(['Animal', 'Fruit']);
    await expect(animal).toHaveAttribute('aria-checked', 'true');
    await setDomainsElsewhere([]);
    await expect(animal).toHaveAttribute('aria-checked', 'false');
    await expect(fruit).toHaveAttribute('aria-checked', 'true');
    await setDomainsElsewhere(['Animal']);
    await expect(animal).toHaveAttribute('aria-checked', 'true');
    await expect(fruit).toHaveAttribute('aria-checked', 'true');

    await page.keyboard.press('Escape');
    await expect.poll(async () => (await senseDomainNames(page, entryId)).sort()).toEqual(['Animal', 'Fruit']);
  });

  test('toggles save once, when Tab closes the list', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsonce');
    await page.evaluate(() => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const w = window as unknown as {entrySaves: number};
      w.entrySaves = 0;
      const updateEntry = api.updateEntry.bind(api);
      api.updateEntry = (before, after) => {
        w.entrySaves++;
        return updateEntry(before, after);
      };
    });
    function entrySaves() {
      return page.evaluate(() => (window as unknown as {entrySaves: number}).entrySaves);
    }
    await openDomainPicker(page, 'qmsonce');
    await page.getByRole('option', {name: 'Fruit'}).click();
    await page.getByRole('option', {name: 'Animal'}).click();
    await expect(page.getByRole('option', {name: 'Animal'})).toHaveAttribute('aria-checked', 'true');
    expect(await entrySaves()).toBe(0);

    await page.keyboard.press('Tab');
    await expect(page.getByRole('option', {name: 'Fruit'})).toBeHidden();
    await expect.poll(async () => (await senseDomainNames(page, entryId)).sort()).toEqual(['Animal', 'Fruit']);
    expect(await entrySaves()).toBe(1);
  });

  test('a tick survives a change made elsewhere to another field before the list closes', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsother');
    await openDomainPicker(page, 'qmsother');
    await page.getByRole('option', {name: 'Fruit'}).click();

    await page.evaluate(async (id) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const before = (await api.getEntry(id))!;
      const after = structuredClone(before);
      after.senses[0].gloss = {en: 'remote'};
      await api.updateEntry(before, after);
    }, entryId);
    await expect(page.locator('[data-field-id="gloss"] input').first()).toHaveValue('remote');
    await expect(page.getByRole('option', {name: 'Fruit'})).toHaveAttribute('aria-checked', 'true');

    await page.keyboard.press('Escape');
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Fruit']);
    expect(await page.evaluate(async (id) => (await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id))?.senses[0].gloss['en'], entryId)).toBe('remote');
  });

  test('opening another entry with the list open saves the tick to the first entry', async ({page}) => {
    const entryId = await createEntryWithSense(page, 'qmsswitcha');
    const otherEntryId = await createEntryWithSense(page, 'qmsswitchb');
    await openDomainPicker(page, 'qmsswitcha', 'qmsswitch');
    await page.getByRole('option', {name: 'Fruit'}).click();

    await projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'}).filter({hasText: 'qmsswitchb'}).click();

    await expect(page.locator('[data-field-id="lexemeForm"] input').first()).toHaveValue('qmsswitchb');
    await expect.poll(() => senseDomainNames(page, entryId)).toEqual(['Fruit']);
    expect(await senseDomainNames(page, otherEntryId)).toEqual([]);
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
});
