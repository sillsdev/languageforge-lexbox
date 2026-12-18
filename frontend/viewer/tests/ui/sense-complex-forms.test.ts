import {expect, test, type Page} from '@playwright/test';
import {MorphTypeKind} from '$lib/dotnet-types/generated-types/MiniLcm/Models/MorphTypeKind';
import {ViewBase} from '$lib/dotnet-types/generated-types/MiniLcm/Models/ViewBase';
import {UserProjectRole} from '$lib/dotnet-types/generated-types/LcmCrdt/UserProjectRole';
import {DemoProjectPage} from './demo-project.page';

type Seeded = {componentId: string; senseIds: [string, string]; entryLinked: string; senseLinked: string; unlinked: string};

// One component entry with two senses, linked to one complex form as a whole and to another through its 2nd sense.
async function seed(page: Page): Promise<Seeded> {
  return page.evaluate(async ({morphType}) => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const suffix = crypto.randomUUID().slice(0, 6);
    function blank(headword: string) {
      return {
        id: crypto.randomUUID(), lexemeForm: {seh: headword}, citationForm: {}, senses: [], note: {}, literalMeaning: {},
        morphType, components: [], complexForms: [], complexFormTypes: [], publishIn: [], homographNumber: 0,
      };
    }
    const entryLinked = `cfwhole${suffix}`, senseLinked = `cfsense${suffix}`, unlinked = `cfnew${suffix}`;
    const whole = blank(entryLinked), bySense = blank(senseLinked);
    await api.createEntry(whole, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
    await api.createEntry(bySense, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
    await api.createEntry(blank(unlinked), {includeComplexFormsAndComponents: true, autoAddMainPublication: false});

    const component = blank(`cfpart${suffix}`);
    const senseIds: [string, string] = [crypto.randomUUID(), crypto.randomUUID()];
    function sense(id: string, gloss: string) {
      return {id, entryId: component.id, gloss: {en: gloss}, definition: {}, partOfSpeechId: undefined, semanticDomains: [], exampleSentences: [], pictures: []};
    }
    function link(complexForm: typeof whole, componentSenseId?: string) {
      return {
        id: crypto.randomUUID(), complexFormEntryId: complexForm.id, complexFormHeadword: complexForm.lexemeForm.seh,
        componentEntryId: component.id, componentSenseId, componentHeadword: component.lexemeForm.seh,
      };
    }
    await api.createEntry({
      ...component,
      senses: [sense(senseIds[0], 'first'), sense(senseIds[1], 'second')],
      complexForms: [link(whole), link(bySense, senseIds[1])],
    }, {includeComplexFormsAndComponents: true, autoAddMainPublication: false});
    return {componentId: component.id, senseIds, entryLinked, senseLinked, unlinked};
  }, {morphType: MorphTypeKind.Stem});
}

test.describe('Sense complex forms', () => {
  test('shows a complex form under the sense it uses, not at entry level', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    const seeded = await seed(page);
    await projectPage.selectEntryByFilter(`cfpart${seeded.entryLinked.slice(-6)}`);

    const [entryField, sense1Field, sense2Field] = await complexFormFields(page);
    await expect(entryField).toContainText(seeded.entryLinked);
    await expect(entryField).not.toContainText(seeded.senseLinked);
    await expect(sense1Field).not.toContainText(seeded.senseLinked);
    await expect(sense2Field).toContainText(seeded.senseLinked);
    // The sense block already says which sense it is
    await expect(sense2Field).not.toContainText('second');
  });

  test('adding a complex form from a sense links it to that sense', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    const seeded = await seed(page);
    await projectPage.selectEntryByFilter(`cfpart${seeded.entryLinked.slice(-6)}`);

    const [, sense1Field] = await complexFormFields(page);
    // The demo opens in the FieldWorks Lite view, which uses its simpler wording
    await sense1Field.getByRole('button', {name: 'Part of'}).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toHaveAccessibleDescription('Meaning 1: first');
    await dialog.getByPlaceholder('Find word...').fill(seeded.unlinked);
    await dialog.getByText(seeded.unlinked, {exact: true}).click();
    await dialog.getByRole('button', {name: 'Select Word'}).click();
    await expect(dialog).toBeHidden();

    await expect(sense1Field).toContainText(seeded.unlinked);
    await expect.poll(() => page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.complexForms.map(cf => cf.componentSenseId ?? null);
    }, seeded.componentId)).toEqual([null, seeded.senseIds[1], seeded.senseIds[0]]);

    // Removing it leaves the entry's other links alone
    await sense1Field.getByRole('button', {name: seeded.unlinked}).click();
    await page.getByRole('menuitem', {name: 'Remove'}).click();
    await expect(sense1Field).not.toContainText(seeded.unlinked);
    await expect.poll(() => page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.complexForms.map(cf => cf.componentSenseId ?? null);
    }, seeded.componentId)).toEqual([null, seeded.senseIds[1]]);
  });

  test('a custom view shows the sense field with the entry field', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    const seeded = await seed(page);
    const name = `Saved before sense complex forms ${seeded.entryLinked}`;
    // No other sense or example field, so the senses show for their complex forms alone
    await useCustomView(page, name, ['lexemeForm', 'complexForms'], []);
    await projectPage.selectEntryByFilter(`cfpart${seeded.entryLinked.slice(-6)}`);

    const [entryField, , sense2Field] = await complexFormFields(page);
    await expect(entryField).toBeVisible();
    await expect(entryField).not.toContainText(seeded.senseLinked);
    await expect(sense2Field).toBeVisible();
    await expect(sense2Field).toContainText(seeded.senseLinked);

    // A whole-entry link to a complex form already linked through a sense is allowed
    await entryField.getByRole('button', {name: 'Part of'}).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByPlaceholder('Find word...').fill(seeded.senseLinked);
    await dialog.getByText(seeded.senseLinked, {exact: true}).click();
    await dialog.getByRole('button', {name: 'Select Word'}).click();
    await expect(dialog).toBeHidden();
    await expect.poll(() => page.evaluate(async (id) => {
      const entry = await window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id);
      return entry?.complexForms.map(cf => cf.componentSenseId ?? null);
    }, seeded.componentId)).toEqual([null, seeded.senseIds[1], null]);
  });

  test('a custom view without the entry field shows no complex forms', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    const seeded = await seed(page);
    await useCustomView(page, `No complex forms ${seeded.entryLinked}`, ['lexemeForm']);
    await projectPage.selectEntryByFilter(`cfpart${seeded.entryLinked.slice(-6)}`);
    await expect(page.locator('[data-field-id="gloss"]:visible')).toHaveCount(2);
    await expect(page.locator('[data-field-id="complexForms"]:visible')).toHaveCount(0);
  });

  test('the custom view editor ties the sense field to the entry field and doesn\'t save it', async ({page}) => {
    const projectPage = new DemoProjectPage(page);
    await projectPage.goto();
    await page.evaluate((role) => window.__PLAYWRIGHT_UTILS__.setProjectRole(role), UserProjectRole.Manager);
    await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).first().click();
    await page.getByRole('button', {name: 'Manage custom views'}).click();
    await page.getByRole('button', {name: 'New Custom View'}).click();
    const create = page.getByRole('dialog', {name: 'Create Custom View'});
    const entryBox = create.locator('#field-entry-complexForms');
    const senseBox = create.locator('#field-sense-complexForms');
    await expect(senseBox).toHaveAccessibleName('Part of');
    await expect(senseBox).toHaveAccessibleDescription('Same as Word › Part of');
    await expect(senseBox).toBeDisabled();
    await expect(senseBox).toBeChecked();
    await entryBox.click();
    await expect(senseBox).not.toBeChecked();
    await entryBox.click();
    await expect(senseBox).toBeChecked();

    const name = `Sense field not saved ${crypto.randomUUID().slice(0, 6)}`;
    await create.getByPlaceholder('My custom view...').fill(name);
    await create.getByRole('button', {name: 'Create View'}).click();
    await expect(create).toBeHidden();
    const saved = await page.evaluate(async (name) => {
      const views = await window.__PLAYWRIGHT_UTILS__.demoApi.getCustomViews();
      const view = views.find(v => v.name === name);
      return view && {entry: view.entryFields.map(f => f.fieldId), sense: view.senseFields.map(f => f.fieldId)};
    }, name);
    expect(saved?.entry).toContain('complexForms');
    expect(saved?.sense).toContain('gloss');
    expect(saved?.sense).not.toContain('complexForms');
  });
});

async function useCustomView(page: Page, name: string, entryFields: string[], senseFields = ['gloss']) {
  await page.evaluate(({name, base, entryFields, senseFields}) => window.__PLAYWRIGHT_UTILS__.addCustomView({
    id: crypto.randomUUID(), name, base,
    entryFields: entryFields.map(fieldId => ({fieldId})),
    senseFields: senseFields.map(fieldId => ({fieldId})),
    exampleFields: [],
  }), {name, base: ViewBase.FwLite, entryFields, senseFields});
  await page.getByRole('button').filter({has: page.locator('.i-mdi-layers')}).first().click();
  await page.getByRole('radio', {name: `${name} (Lite)`}).click();
  await page.keyboard.press('Escape');
}

async function complexFormFields(page: Page) {
  const fields = page.locator('[data-field-id="complexForms"]');
  await expect(fields).toHaveCount(3);
  return [fields.nth(0), fields.nth(1), fields.nth(2)] as const;
}
