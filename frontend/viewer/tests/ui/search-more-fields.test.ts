import {expect, test, type Page} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';

// Words that are in no other demo entry, so the counts below are exactly these entries.
const DEFINITION_WORD = 'qzdefword';
const TRANSLATION_WORD = 'qztransword';

async function createEntry(page: Page, headword: string, definition: string, translation?: string): Promise<void> {
  await page.evaluate(async ({headword, definition, translation}) => {
    const senseId = crypto.randomUUID();
    await window.__PLAYWRIGHT_UTILS__.demoApi.createEntry({
      id: crypto.randomUUID(),
      lexemeForm: {seh: headword},
      citationForm: {},
      note: {},
      literalMeaning: {},
      morphType: 'Stem' as never,
      components: [],
      complexForms: [],
      complexFormTypes: [],
      publishIn: [],
      homographNumber: 0,
      senses: [{
        id: senseId,
        entryId: '',
        gloss: {en: 'thing'},
        definition: {en: {spans: [{text: definition, ws: 'en'}]}},
        semanticDomains: [],
        pictures: [],
        exampleSentences: translation ? [{
          id: crypto.randomUUID(),
          senseId,
          sentence: {seh: {spans: [{text: 'Mwana ali pano', ws: 'seh'}]}},
          translations: [{id: crypto.randomUUID(), text: {en: {spans: [{text: translation, ws: 'en'}]}}}],
        }] : [],
      }],
    }, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
  }, {headword, definition, translation});
}

test.describe('Results from definitions and examples', () => {
  let projectPage: DemoProjectPage;

  test.beforeEach(async ({page}) => {
    projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    await createEntry(page, 'qzmoreone', `a thing of ${DEFINITION_WORD} kind`);
    await createEntry(page, 'qzmoretwo', 'another thing', `The child has a ${TRANSLATION_WORD} here`);
    await createEntry(page, 'qzmorethree', `one more ${DEFINITION_WORD}`);
  });

  function parts(page: Page) {
    const list = projectPage.entriesList;
    const label = list.table.locator('[data-more-label]');
    return {
      list,
      label,
      button: label.getByRole('button'),
      moreRows: list.table.locator('[data-more-row] [role="row"]'),
      filtersToggle: page.getByRole('button', {name: 'Toggle filters'}),
      checkbox: page.getByRole('checkbox', {name: 'Also search definitions and examples'}),
    };
  }

  test('the button says how many there are, and pressing it lists them under a label', async ({page}) => {
    const {list, label, button, moreRows} = parts(page);

    await test.step('Under 3 letters nothing is offered', async () => {
      await list.searchInput.fill('qz');
      await expect(list.entryRows.first()).toContainText('qzmore');
      await expect(label).toHaveCount(0);
    });

    await test.step('The button comes after the word results and the create row', async () => {
      await list.searchInput.fill(DEFINITION_WORD);
      await expect(button).toContainText('2 more results');
      await expect(button).toContainText('In definitions and examples');
      await expect(list.table.getByRole('status')).toContainText(/No (entries|words) found/);
      await expect(moreRows).toHaveCount(0);
      const createRow = list.entryRows.filter({hasText: 'Add to dictionary'});
      expect((await createRow.boundingBox())!.y).toBeLessThan((await button.boundingBox())!.y);
      await expect(page.getByRole('status').filter({hasText: '2 more results. In definitions and examples'})).toHaveCount(1);
    });

    await test.step('Pressing it shows the rows, each with the text that matched, and moves focus to the label', async () => {
      await button.focus();
      await page.keyboard.press('Enter');
      await expect(moreRows).toHaveCount(2);
      await expect(button).toHaveCount(0);
      await expect(label).toContainText('2 more results');
      await expect(label).toBeFocused();
      await expect(moreRows.filter({hasText: 'qzmoreone'})).toContainText(`a thing of ${DEFINITION_WORD} kind`);
      await page.keyboard.press('Tab');
      await expect(moreRows.first()).toBeFocused();
    });

    await test.step('A row that does not show the match gets a line that does', async () => {
      await list.searchInput.fill(TRANSLATION_WORD);
      await expect(moreRows).toHaveCount(1);
      await expect(moreRows.getByTestId('match-line')).toContainText('Translation');
      await expect(moreRows.getByTestId('match-line')).toContainText(`The child has a ${TRANSLATION_WORD} here`);
    });

    await test.step('Selecting a row opens its entry', async () => {
      await moreRows.first().click();
      await expect(moreRows.first()).toHaveAttribute('aria-selected', 'true');
      await expect(page.locator('[data-field-id="lexemeForm"] input').first()).toHaveValue('qzmoretwo');
    });
  });

  test('a search with nothing in definitions or examples offers no button', async ({page}) => {
    const {list, label} = parts(page);
    await list.searchInput.fill('zzqx-no-such-word');
    await expect(list.table.getByRole('status')).toContainText(/No (entries|words) found/);
    await expect(label).toHaveCount(0);
  });

  test('the filters checkbox is partly checked after the button, checked by the user, and only then remembered', async ({page}) => {
    const {list, label, button, moreRows, filtersToggle, checkbox} = parts(page);

    await test.step('Unchecked to start with', async () => {
      await filtersToggle.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'false');
      await page.keyboard.press('Escape');
    });

    await test.step('The button turns it on for this search only', async () => {
      await list.searchInput.fill(DEFINITION_WORD);
      await button.click();
      await expect(moreRows).toHaveCount(2);
      await filtersToggle.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'mixed');
      await expect(page.getByText('On for this search, from "more results".')).toBeVisible();
      await page.keyboard.press('Escape');

      // a new search keeps it, emptying the search box ends it
      await list.searchInput.fill(TRANSLATION_WORD);
      await expect(moreRows).toHaveCount(1);
      await list.searchInput.fill('');
      await list.searchInput.fill(DEFINITION_WORD);
      await expect(button).toBeVisible();
      await expect(moreRows).toHaveCount(0);
    });

    await test.step('Checking the box keeps it on for every search, without a button', async () => {
      await filtersToggle.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'false');
      await checkbox.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'true');
      await page.keyboard.press('Escape');
      await expect(moreRows).toHaveCount(2);
      await expect(button).toHaveCount(0);

      await list.searchInput.fill('');
      await list.searchInput.fill(TRANSLATION_WORD);
      await expect(moreRows).toHaveCount(1);
      await expect(button).toHaveCount(0);

      // always on, a search without such results ends as any search does: no label
      await list.searchInput.fill('zzqx-no-such-word');
      await expect(list.table.getByRole('status')).toContainText(/No (entries|words) found/);
      await expect(label).toHaveCount(0);
    });

    await test.step('The choice is saved for the project', async () => {
      await page.reload();
      await projectPage.waitFor();
      await filtersToggle.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'true');
    });

    await test.step('Unchecking brings the button back', async () => {
      await checkbox.click();
      await expect(checkbox).toHaveAttribute('aria-checked', 'false');
      await page.keyboard.press('Escape');
      // the entries of this test were made before the reload; the demo project is back to its own
      await createEntry(page, 'qzmoreone', `a thing of ${DEFINITION_WORD} kind`);
      await list.searchInput.fill(DEFINITION_WORD);
      await expect(button).toContainText('1 more result');
    });
  });

  test('a slow answer shows a spinner and skeleton rows, then the rows', async ({page}) => {
    const {list, label, button, moreRows} = parts(page);
    await list.searchInput.fill(DEFINITION_WORD);
    await expect(button).toContainText('2 more results');

    await page.evaluate(() => {
      const api = window.__PLAYWRIGHT_UTILS__.demoApi;
      const gate = Promise.withResolvers<void>();
      (window as unknown as {releaseMore: () => void}).releaseMore = () => gate.resolve();
      const countEntries = api.countEntries.bind(api);
      api.countEntries = async (query, options) => {
        if (options?.searchFields) await gate.promise;
        return countEntries(query, options);
      };
    });
    await button.click();

    await expect(label).toHaveAttribute('aria-busy', 'true');
    // the count the button had stays, and as many skeleton rows stand in
    await expect(label).toContainText('2 more results');
    await expect(list.table.locator('[data-more-row] [data-skeleton]')).toHaveCount(2);
    await expect(list.table.getByRole('status')).toContainText(/No (entries|words) found/);

    await page.evaluate(() => (window as unknown as {releaseMore: () => void}).releaseMore());
    await expect(moreRows.filter({hasText: 'qzmoreone'})).toBeVisible();
    await expect(list.table.locator('[data-more-row] [data-skeleton]')).toHaveCount(0);
    await expect(label).toHaveAttribute('aria-busy', 'false');
  });
});
