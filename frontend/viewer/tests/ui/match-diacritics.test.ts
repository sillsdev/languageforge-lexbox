import {expect, test} from '@playwright/test';

import {DemoProjectPage} from './demo-project.page';

test('Match diacritics exactly narrows the search and the empty state can undo it', async ({page}) => {
  const projectPage = new DemoProjectPage(page);
  await projectPage.goto();
  await projectPage.api.createEntryWithHeadword('kabana');
  await projectPage.api.createEntryWithHeadword('kabáná');
  await projectPage.api.createEntryWithHeadword('kabanà');

  const {entryRows, searchInput} = projectPage.entriesList;
  function row(headword: string) {
    // by heading, so the "Add to dictionary" row for the query doesn't count
    return entryRows.filter({has: page.getByRole('heading', {name: headword, exact: true})});
  }
  const matchSwitch = page.getByRole('switch', {name: 'Match diacritics exactly'});
  const hint = page.getByText('Diacritics must match exactly.');

  await test.step('By default diacritics are ignored, even ones in the query', async () => {
    await searchInput.fill('kabáná');
    await expect(row('kabana')).toHaveCount(1);
    await expect(row('kabáná')).toHaveCount(1);
    await expect(row('kabanà')).toHaveCount(1);
  });

  await test.step('Turning the switch on hides the other spellings', async () => {
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await expect(matchSwitch).not.toBeChecked();
    await matchSwitch.click();
    await expect(matchSwitch).toBeChecked();
    await expect(row('kabana')).toHaveCount(0);
    await expect(row('kabanà')).toHaveCount(0);
    await expect(row('kabáná')).toHaveCount(1);
    await page.keyboard.press('Escape');
  });

  await test.step('No matches offers to ignore diacritics', async () => {
    await searchInput.fill('kabanâ');
    await expect(page.getByText('No words found')).toBeVisible();
    await expect(hint).toBeVisible();
    await page.getByRole('button', {name: 'Ignore diacritics'}).click();
    await expect(row('kabana')).toHaveCount(1);
    await expect(row('kabáná')).toHaveCount(1);
    await expect(row('kabanà')).toHaveCount(1);
    await expect(hint).toBeHidden();
    await page.getByRole('button', {name: 'Toggle filters'}).click();
    await expect(matchSwitch).not.toBeChecked();
  });
});
