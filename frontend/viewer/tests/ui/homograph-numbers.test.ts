import {expect, test} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';
import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';

// FLEx shows homograph number N > 0 as a subscript after the headword (bank₁, bank₂); 0 shows nothing.
test.describe('Homograph numbers', () => {
  let projectPage: DemoProjectPage;
  const headword = 'qhomograph';

  test.beforeEach(async ({page}) => {
    projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    await page.evaluate(async ({hw, morphType}) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      for (const homographNumber of [1, 2, 0]) {
        await api.createEntry({
          id: crypto.randomUUID(),
          // the 0 entry gets a different headword, so it can be told apart
          lexemeForm: {seh: homographNumber ? hw : hw + 'solo'},
          citationForm: {},
          senses: [],
          note: {},
          literalMeaning: {},
          morphType,
          components: [],
          complexForms: [],
          complexFormTypes: [],
          publishIn: [],
          homographNumber,
        }, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
      }
    }, {hw: headword, morphType: MorphTypeKind.Stem});
    // Only part of the headword, so the "create from search" row can't match it.
    await projectPage.entriesList.filterByText('qhomogr');
  });

  function entryRows() {
    return projectPage.entriesList.entryRows.filter({hasNotText: 'Add to dictionary'});
  }

  function rowWithHomographNumber(n: string) {
    return entryRows().filter({has: projectPage.page.getByTestId('homograph-number').filter({hasText: new RegExp(`^${n}$`)})});
  }

  test('entry list shows the homograph number as a subscript, and nothing for 0', async () => {
    const rows = entryRows();
    await expect(rows).toHaveCount(3);
    await expect(rows.filter({hasText: 'qhomographsolo'}).getByTestId('homograph-number')).toHaveCount(0);
    await expect(rowWithHomographNumber('1')).toHaveCount(1);
    await expect(rowWithHomographNumber('2')).toHaveCount(1);
  });

  test('entry editor title and dictionary preview show the homograph number', async ({page}) => {
    await rowWithHomographNumber('2').click();
    await projectPage.entryView.waitForEntryLoaded();

    // The plain-text title uses Unicode subscript digits; the visible heading uses <sub>
    const title = page.locator(`h2[title="${headword}₂"]`);
    await expect(title).toBeVisible();
    await expect(title.getByTestId('homograph-number')).toHaveText('2');

    const preview = page.locator('strong', {hasText: headword});
    await expect(preview.getByTestId('homograph-number')).toHaveText('2');
  });

  test('complex form links show the linked entry, not the headword saved on the link', async ({page}) => {
    const componentId = crypto.randomUUID();
    const complexFormId = crypto.randomUUID();
    await page.evaluate(async ({componentId, complexFormId, morphType}) => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const options = {includeComplexFormsAndComponents: true, autoAddMainPublication: false};
      const blank = {citationForm: {}, note: {}, literalMeaning: {}, morphType, complexFormTypes: [], publishIn: []};
      const senseId = crypto.randomUUID();
      // the demo api doesn't mirror links, so both entries get it
      const link = {
        id: crypto.randomUUID(),
        complexFormEntryId: complexFormId,
        complexFormHeadword: 'qcomplexform',
        componentEntryId: componentId,
        componentSenseId: senseId,
        componentHeadword: 'stale',
      };
      await api.createEntry({
        ...blank,
        id: componentId,
        lexemeForm: {seh: 'qlinked'},
        senses: [
          {id: crypto.randomUUID(), entryId: componentId, gloss: {en: 'money'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []},
          {id: senseId, entryId: componentId, gloss: {en: 'river edge'}, definition: {}, semanticDomains: [], exampleSentences: [], pictures: []},
        ],
        components: [],
        complexForms: [link],
        homographNumber: 2,
      }, options);
      await api.createEntry({
        ...blank,
        id: complexFormId,
        lexemeForm: {seh: 'qcomplexform'},
        senses: [],
        components: [link],
        complexForms: [],
        homographNumber: 0,
      }, options);
    }, {componentId, complexFormId, morphType: MorphTypeKind.Stem});

    async function rename(id: string, lexemeForm: string) {
      await page.evaluate(async ({id, lexemeForm}) => {
        const api = window.__PLAYWRIGHT_UTILS__.demoApi;
        const entry = await api.getEntry(id);
        if (!entry) throw new Error(`entry ${id} not found`);
        await api.updateEntry(entry, {...entry, lexemeForm: {seh: lexemeForm}});
      }, {id, lexemeForm});
    }

    async function open(headword: string) {
      await projectPage.entriesList.filterByText(headword);
      await entryRows().filter({hasText: headword}).click();
      await projectPage.entryView.waitForEntryLoaded();
    }

    await test.step('the component lists its complex form by its current headword', async () => {
      await open('qlinked');
      await rename(complexFormId, 'qcfrenamed');
      await expect(page.locator('[data-field-id="complexForms"]').getByText('qcfrenamed')).toBeVisible();
    });

    const components = page.locator('[data-field-id="components"]');
    await test.step('the complex form lists its component sense by the current headword', async () => {
      await open('qcfrenamed');
      await expect(components.getByText('qlinked₂ (2 · river edge)')).toBeVisible();
      await rename(componentId, 'qrenamed');
      await expect(components.getByText('qrenamed₂ (2 · river edge)')).toBeVisible();
    });

    await test.step('a deleted component falls back to the saved headword', async () => {
      await page.evaluate(id => window.__PLAYWRIGHT_UTILS__.demoApi.deleteEntry(id), componentId);
      await expect(components.getByText('stale', {exact: true})).toBeVisible();
    });
  });
});
