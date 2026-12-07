import {createRequire} from 'node:module';
const require = createRequire('/home/user/lexbox-search-proto/frontend/viewer/package.json');
const {chromium} = require('playwright');
const out = '/tmp/claude-0/s/885314866705/scratchpad/search-more-fields-ui/';
const browser = await chromium.launch({executablePath: '/opt/pw-browsers/chromium-1243/real/chrome-linux64/chrome'});

async function open(viewport, colorScheme = 'light') {
  const context = await browser.newContext({viewport, deviceScaleFactor: 2, colorScheme});
  await context.addInitScript(() => localStorage.setItem('isPlaywright', 'true'));
  const page = await context.newPage();
  page.on('pageerror', e => console.log('PAGEERROR', e.message));
  await page.goto('http://localhost:5173/testing/project-view');
  await page.waitForFunction(() => window.__PLAYWRIGHT_UTILS__?.demoApi, {timeout: 60000});
  await page.evaluate(async () => {
    const api = window.__PLAYWRIGHT_UTILS__.demoApi;
    const rich = (text, ws) => ({spans: [{text, ws}]});
    const entry = (headword, gloss, definition, examples = []) => {
      const senseId = crypto.randomUUID();
      return {
        id: crypto.randomUUID(), lexemeForm: {seh: headword}, citationForm: {}, note: {}, literalMeaning: {},
        morphType: 'Stem', components: [], complexForms: [], complexFormTypes: [], publishIn: [], homographNumber: 0,
        senses: [{
          id: senseId, entryId: '', gloss: {en: gloss}, definition: definition ? {en: rich(definition, 'en')} : {},
          semanticDomains: [], pictures: [],
          exampleSentences: examples.map(([sentence, translation]) => ({
            id: crypto.randomUUID(), senseId, sentence: {seh: rich(sentence, 'seh')},
            translations: translation ? [{id: crypto.randomUUID(), text: {en: rich(translation, 'en')}}] : [],
          })),
        }],
      };
    };
    const options = {includeComplexFormsAndComponents: true, autoAddMainPublication: false};
    for (const e of [
      entry('madzi', 'water', 'the clear liquid in rivers and rain'),
      entry('madzimadzi', 'watery', 'thin, like water'),
      entry('mtsuko', 'pot', 'a clay container for carrying water'),
      entry('kutunga', 'to draw', 'to lift from a well', [['Iye atunga pa mcera', 'She drew water at the well']]),
      entry('mcera', 'well', 'a deep hole dug in the ground', [['Mcera uli na madzi mazinji', 'The well has much water']]),
      entry('kumwa', 'to drink', '', [['Mwana amwa pang\'ono', 'The child drinks a little water']]),
      entry('nyanja', 'lake', 'a large area of fresh water'),
      (() => { const e = entry('kugona', 'to sleep', '', [['Iye agona masikati', 'He sleeps']]);
        e.senses[0].exampleSentences[0].translations.push({id: crypto.randomUUID(), text: {en: rich('He rests at midday', 'en')}}); return e; })(),
      {...entry('kasupe', 'spring', ''), senses: [{...entry('x', 'spring', '').senses[0], gloss: {en: 'spring', pt: 'nascente'}}]},
      entry('kufamba', 'to walk', '', [['Mulendo afamba ntsiku zitatu mu njira ya ku gombe mbakafika pa mudzi wa mbale wace', 'The traveler walked for three days along the road by the river bank before he reached the village where his brother fetched water every morning']]),
    ]) await api.createEntry(e, options);
  });
  return page;
}
async function search(page, text) {
  const input = page.locator('input.real-input').first();
  await input.fill(text);
  await page.waitForTimeout(1500);
}
async function shot(page, name) {
  await page.waitForTimeout(900);
  await page.screenshot({path: out + name + '.png'});
  console.log(out + name + '.png');
}

let page = await open({width: 1280, height: 720});
await search(page, 'water');
await page.getByRole('button', {name: /definitions and examples/}).scrollIntoViewIfNeeded();
await shot(page, '1-collapsed-action-row');
await page.getByRole('button', {name: /definitions and examples/}).click();
await page.waitForTimeout(1200);
await shot(page, '2-expanded-section');
await page.mouse.move(400, 500);
await page.mouse.wheel(0, 520);
await shot(page, '2b-expanded-section-rows');
await page.mouse.wheel(0, 900);
await shot(page, '2c-expanded-section-more-rows');
await search(page, 'wate');
await shot(page, '3-expansion-kept-while-editing');
await search(page, '');
await search(page, 'carrying');
await shot(page, '4-no-results-offer');
await page.getByRole('button', {name: /definitions and examples/}).click();
await page.waitForTimeout(1200);
await shot(page, '5-no-core-results-expanded');
await search(page, '');
await search(page, 'zq');
await shot(page, '6-short-query-hint');
await search(page, '');
await search(page, 'zzqxj');
await shot(page, '7-nothing-anywhere');
await search(page, '');
await search(page, 'nascente');
await shot(page, '10-core-match-line-hidden-writing-system');
await search(page, '');
await search(page, 'brother');
await page.getByRole('button', {name: /definitions and examples/}).click();
await page.waitForTimeout(1200);
await page.mouse.move(400, 500);
await page.mouse.wheel(0, 900);
await shot(page, '11-match-line-long-example-snippet');
await search(page, '');
await search(page, 'midday');
await page.getByRole('button', {name: /definitions and examples/}).click();
await page.waitForTimeout(1200);
await shot(page, '12-simple-mode-second-translation');
await page.locator('button:has(.i-mdi-layers)').first().click();
await page.getByRole('tab').nth(1).click();
await page.waitForTimeout(1200);
await shot(page, '13-preview-mode-match-line');
await search(page, '');
await search(page, 'water');
await shot(page, '14-preview-mode-core-results');
await page.context().close();

page = await open({width: 390, height: 844}, 'dark');
await search(page, 'water');
await page.getByRole('button', {name: /definitions and examples/}).scrollIntoViewIfNeeded();
await shot(page, '8-mobile-dark-collapsed');
await page.getByRole('button', {name: /definitions and examples/}).click();
await page.waitForTimeout(1200);
await shot(page, '9-mobile-dark-expanded');
await browser.close();
