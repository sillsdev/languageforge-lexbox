import {expect, test, type FrameLocator, type Page} from '@playwright/test';
import {addPluginViaStudio, enablePlugins, pluginHtml, projectCard} from './plugin-helpers';

// A real (fake) microphone, granted without a prompt. Chromium only: WebKit has no such flags.
test.use({launchOptions: {args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream']}});
test.skip(({browserName}) => browserName !== 'chromium', 'needs Chromium\'s fake media devices');

test.beforeEach(async ({page}) => {
  await enablePlugins(page);
  // Every file the app saves goes through demoApi.saveFile: count the calls.
  await page.addInitScript(() => {
    const w = window as unknown as {saveFileCalls: number};
    w.saveFileCalls = 0;
    function wrap() {
      const api = window.__PLAYWRIGHT_UTILS__?.demoApi;
      if (!api) {
        setTimeout(wrap, 10);
        return;
      }
      const saveFile = api.saveFile.bind(api);
      api.saveFile = (...args: Parameters<typeof saveFile>) => {
        w.saveFileCalls++;
        return saveFile(...args);
      };
    }
    wrap();
  });
});

const AUDIO_WS = 'seh-Zxxx-x-audio';
const PLUGIN = 'Capture test';

const captureHtml = pluginHtml(PLUGIN, {
  head: '<meta name="fwlite-plugin-permissions" content="edit microphone">',
  body: `
<button id="dialog">Dialog</button>
<button id="photo">Photo</button>
<button id="start">Start</button>
<button id="start-short">Start short</button>
<button id="stop">Stop</button>
<button id="next-take">Next take</button>
<button id="attach-audio">Attach audio</button>
<button id="attach-photo">Attach photo</button>
<button id="poke">Poke</button>
<div id="status" data-testid="status">idle</div>
<div id="caps" data-testid="caps"></div>
<div id="events" data-testid="events"></div>
<div id="last-take" data-testid="last-take"></div>
<div id="entry" data-testid="entry"></div>
<script>
  var capture = null;
  function show(text) { document.getElementById('status').textContent = text; }
  function fail(error) { show('error:' + error.code + ':' + error.message); }
  function got(result) {
    capture = result;
    show(result ? 'captured:' + result.id.split(':')[1] + ':' + result.mimeType + ':' + result.data.size : 'cancelled');
  }
  function on(id, action) { document.getElementById(id).addEventListener('click', function () { action().catch(fail); }); }
  fwlite.ready.then(async function () {
    var caps = fwlite.capabilities;
    document.getElementById('caps').textContent = [caps.recordAudio, caps.microphone, caps.capturePhoto].join(',');
    fwlite.onRecordingStopped(function (event) { document.getElementById('events').textContent += event.reason + ';'; });
    var entry = (await fwlite.getEntries({limit: 1}))[0];
    document.getElementById('entry').textContent = entry.id;
    on('dialog', function () { return fwlite.recordAudio({label: 'nyumba'}).then(got); });
    on('photo', function () { return fwlite.capturePhoto({label: 'nyumba'}).then(got); });
    on('start', function () { return fwlite.startRecording().then(function () { show('recording'); }); });
    on('start-short', function () { return fwlite.startRecording({maxSeconds: 2}).then(function () { show('recording'); }); });
    on('stop', function () { return fwlite.stopRecording().then(got); });
    // Like a Skip button: start the next take without waiting for the last one.
    on('next-take', function () {
      fwlite.stopRecording().then(function (take) { document.getElementById('last-take').textContent = String(take.data.size); }, fail);
      return fwlite.startRecording().then(function () { show('recording'); });
    });
    async function attach(edit, readRef) {
      var before = await fwlite.getEntry(entry.id);
      var after = JSON.parse(JSON.stringify(before));
      edit(after);
      var updated = await fwlite.updateEntry(before, after);
      var ref = readRef(updated);
      var media = await fwlite.getMedia(ref);
      show('attached:' + ref + ':' + (media ? media.data.byteLength : 0));
    }
    on('poke', function () {
      return (async function () {
        var before = await fwlite.getEntry(entry.id);
        var after = JSON.parse(JSON.stringify(before));
        after.lexemeForm.seh = (after.lexemeForm.seh || '') + 'x';
        await fwlite.updateEntry(before, after);
      })();
    });
    on('attach-audio', function () {
      return attach(function (after) { after.lexemeForm['${AUDIO_WS}'] = capture.id; },
        function (updated) { return updated.lexemeForm['${AUDIO_WS}']; });
    });
    on('attach-photo', function () {
      return attach(function (after) { after.senses[0].pictures.push({id: crypto.randomUUID(), mediaUri: capture.id, caption: {}}); },
        function (updated) { var pictures = updated.senses[0].pictures; return pictures[pictures.length - 1].mediaUri; });
    });
  });
</script>`,
});

async function runCapturePlugin(page: Page): Promise<FrameLocator> {
  await addPluginViaStudio(page, captureHtml);
  const card = projectCard(page, PLUGIN);
  await expect(card.getByText('Microphone')).toBeVisible();
  // Adding it from the studio already counts as consent on this device.
  await card.getByRole('button', {name: 'Run'}).click();
  const frame = page.frameLocator(`iframe[title="${PLUGIN}"]`);
  await expect(frame.getByTestId('entry')).not.toBeEmpty({timeout: 15000});
  // Adding the plugin saved its own HTML file; only count what the captures save.
  await page.evaluate(() => (window as unknown as {saveFileCalls: number}).saveFileCalls = 0);
  return frame;
}

function saveFileCalls(page: Page): Promise<number> {
  return page.evaluate(() => (window as unknown as {saveFileCalls: number}).saveFileCalls);
}

async function approveWrite(page: Page, expectedSummary: string) {
  const dialog = page.getByRole('alertdialog');
  await expect(dialog.getByText(expectedSummary)).toBeVisible();
  expect(await saveFileCalls(page)).toBe(0);
  await dialog.getByRole('button', {name: 'Apply change'}).click();
}

async function storedEntry(page: Page, entryId: string) {
  return page.evaluate((id) => window.__PLAYWRIGHT_UTILS__.demoApi.getEntry(id), entryId);
}

test('recordAudio records in the app dialog and saves only once the attach is approved', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await expect(frame.getByTestId('caps')).toHaveText('true,true,true');
  const entryId = await frame.getByTestId('entry').textContent();

  await frame.getByRole('button', {name: 'Dialog', exact: true}).click();
  const dialog = page.getByRole('dialog', {name: 'Add audio'});
  await expect(dialog.getByTestId('capture-label')).toHaveText('nyumba');
  await expect(dialog.getByText(`Requested by ${PLUGIN}`)).toBeVisible();

  await dialog.getByRole('button', {name: 'Start recording'}).click();
  const stop = dialog.getByRole('button', {name: 'Stop recording'});
  await expect(stop).toBeVisible();
  await page.waitForTimeout(1500);
  await stop.click();
  await dialog.getByRole('button', {name: 'Use this audio'}).click({timeout: 30000});
  await expect(dialog).toBeHidden();

  await expect(frame.getByTestId('status')).toHaveText(/^captured:audio:audio\/flac:[1-9]\d*$/);
  expect(await saveFileCalls(page)).toBe(0);
  expect((await storedEntry(page, entryId!))?.lexemeForm[AUDIO_WS]).toBeFalsy();

  await frame.getByRole('button', {name: 'Attach audio'}).click();
  await approveWrite(page, `(${AUDIO_WS}): (empty) → (new recording)`);

  await expect(frame.getByTestId('status')).toHaveText(/^attached:demo-upload\/[^:]+:[1-9]\d*$/);
  expect(await saveFileCalls(page)).toBe(1);
  const savedRef = (await frame.getByTestId('status').textContent())!.split(':')[1];
  expect((await storedEntry(page, entryId!))?.lexemeForm[AUDIO_WS]).toBe(savedRef);
});

test('closing the recordAudio dialog resolves to null and saves nothing', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Dialog', exact: true}).click();
  const dialog = page.getByRole('dialog', {name: 'Add audio'});
  await expect(dialog).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(dialog).toBeHidden();
  await expect(frame.getByTestId('status')).toHaveText('cancelled');
  expect(await saveFileCalls(page)).toBe(0);
});

test('headless recording shows a badge whose Stop hands the take to the plugin; a declined attach saves nothing', async ({page}) => {
  const frame = await runCapturePlugin(page);
  const entryId = await frame.getByTestId('entry').textContent();
  const badge = page.getByTestId('plugin-recording');
  await expect(badge).toBeHidden();

  await frame.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText('recording');
  await expect(badge).toBeVisible();
  await expect(badge).toContainText('Recording');
  await frame.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText(/^error:invalid-state:/);

  await page.waitForTimeout(1200);
  await badge.getByRole('button', {name: 'Stop recording'}).click();
  await expect(badge).toBeHidden();
  await expect(frame.getByTestId('events')).toHaveText('user;');
  await frame.getByRole('button', {name: 'Stop', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText(/^captured:audio:audio\/flac:[1-9]\d*$/, {timeout: 30000});

  await frame.getByRole('button', {name: 'Attach audio'}).click();
  await page.getByRole('alertdialog').getByRole('button', {name: 'Don\'t allow'}).click();
  await expect(frame.getByTestId('status')).toHaveText(/^error:permission-denied:/);
  expect(await saveFileCalls(page)).toBe(0);
  expect((await storedEntry(page, entryId!))?.lexemeForm[AUDIO_WS]).toBeFalsy();

  // The take is still pending, so a second try can attach it.
  await frame.getByRole('button', {name: 'Attach audio'}).click();
  await approveWrite(page, '(new recording)');
  await expect(frame.getByTestId('status')).toHaveText(/^attached:demo-upload\/[^:]+:[1-9]\d*$/);
  expect(await saveFileCalls(page)).toBe(1);
});

test('starting the next take while the last one is still being stopped keeps recording the next one', async ({page}) => {
  const frame = await runCapturePlugin(page);
  const badge = page.getByTestId('plugin-recording');
  await frame.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText('recording');
  await page.waitForTimeout(1000);

  await frame.getByRole('button', {name: 'Next take'}).click();
  await expect(frame.getByTestId('last-take')).toHaveText(/^[1-9]\d*$/, {timeout: 30000});
  await expect(frame.getByTestId('status')).toHaveText('recording');
  await expect(badge).toBeVisible();

  await page.waitForTimeout(1000);
  await badge.getByRole('button', {name: 'Stop recording'}).click();
  await frame.getByRole('button', {name: 'Stop', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText(/^captured:audio:audio\/flac:[1-9]\d*$/, {timeout: 30000});
});

test('a headless recording stops itself at its time limit', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Start short'}).click();
  await expect(page.getByTestId('plugin-recording')).toBeVisible();
  await expect(frame.getByTestId('events')).toHaveText('limit;', {timeout: 10000});
  await expect(page.getByTestId('plugin-recording')).toBeHidden();
  await frame.getByRole('button', {name: 'Stop', exact: true}).click();
  await expect(frame.getByTestId('status')).toHaveText(/^captured:audio:audio\/flac:[1-9]\d*$/, {timeout: 30000});
});

test('leaving the plugin while recording stops the recording and saves nothing', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(page.getByTestId('plugin-recording')).toBeVisible();
  await page.getByRole('navigation', {name: 'Breadcrumb'}).getByRole('button', {name: 'Plugins'}).click();
  await expect(page.getByRole('heading', {name: 'Plugins', exact: true})).toBeVisible();
  await expect(page.getByTestId('plugin-recording')).toBeHidden();
  await page.waitForTimeout(500);
  expect(await saveFileCalls(page)).toBe(0);
});

test('hiding the app stops a headless recording', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(page.getByTestId('plugin-recording')).toBeVisible();
  await page.evaluate(() => {
    Object.defineProperty(document, 'visibilityState', {configurable: true, get: () => 'hidden'});
    document.dispatchEvent(new Event('visibilitychange'));
  });
  await expect(frame.getByTestId('events')).toHaveText('hidden;');
  await expect(page.getByTestId('plugin-recording')).toBeHidden();
});

test('capturePhoto takes a picked file, and the picture is saved only with the approved write', async ({page}) => {
  const frame = await runCapturePlugin(page);
  const entryId = await frame.getByTestId('entry').textContent();

  await frame.getByRole('button', {name: 'Photo', exact: true}).click();
  const dialog = page.getByRole('dialog', {name: 'Add picture'});
  await expect(dialog.getByTestId('capture-label')).toHaveText('nyumba');
  const chooser = page.waitForEvent('filechooser');
  await dialog.getByRole('button', {name: 'Choose file'}).click();
  // A 1x1 PNG.
  const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');
  await (await chooser).setFiles({name: 'photo.png', mimeType: 'image/png', buffer: png});
  await expect(dialog).toBeHidden();
  await expect(frame.getByTestId('status')).toHaveText(`captured:picture:image/png:${png.length}`);
  expect(await saveFileCalls(page)).toBe(0);

  await frame.getByRole('button', {name: 'Attach photo'}).click();
  await approveWrite(page, '(new picture)');
  await expect(frame.getByTestId('status')).toHaveText(/^attached:demo-upload\/[^:]+:[1-9]\d*$/);
  expect(await saveFileCalls(page)).toBe(1);
  const pictures = (await storedEntry(page, entryId!))!.senses[0].pictures;
  expect(pictures.at(-1)!.mediaUri).toMatch(/^demo-upload\//);
});

test('capturePhoto turns away a picture too big to save, before the plugin gets it', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Photo', exact: true}).click();
  const dialog = page.getByRole('dialog', {name: 'Add picture'});
  const chooser = page.waitForEvent('filechooser');
  await dialog.getByRole('button', {name: 'Choose file'}).click();
  await (await chooser).setFiles({name: 'huge.jpg', mimeType: 'image/jpeg', buffer: Buffer.alloc(10 * 1024 * 1024 + 1)});
  await expect(dialog.getByRole('alert')).toContainText('too large to upload');
  await expect(frame.getByTestId('status')).toHaveText('idle');

  await dialog.getByRole('button', {name: 'Cancel'}).click();
  await expect(frame.getByTestId('status')).toHaveText('cancelled');
});

test('Back closes a capture dialog and stays in the plugin', async ({page}) => {
  const frame = await runCapturePlugin(page);
  await frame.getByRole('button', {name: 'Photo', exact: true}).click();
  const dialog = page.getByRole('dialog', {name: 'Add picture'});
  await expect(dialog).toBeVisible();
  await page.goBack();
  await expect(dialog).toBeHidden();
  await expect(frame.getByTestId('status')).toHaveText('cancelled');
  await expect(page.locator(`iframe[title="${PLUGIN}"]`)).toBeVisible();
});

test('reloading a plugin the app stopped gives the fresh run working captures', async ({page}) => {
  const frame = await runCapturePlugin(page);
  for (let denied = 0; denied < 3; denied++) {
    await frame.getByRole('button', {name: 'Poke', exact: true}).click();
    await page.getByRole('alertdialog').getByRole('button', {name: 'Don\'t allow'}).click();
  }
  await expect(page.getByText('Plugin stopped')).toBeVisible();

  await page.getByRole('button', {name: 'Reload plugin'}).click();
  const reloaded = page.frameLocator(`iframe[title="${PLUGIN}"]`);
  await expect(reloaded.getByTestId('entry')).not.toBeEmpty({timeout: 15000});
  await reloaded.getByRole('button', {name: 'Start', exact: true}).click();
  await expect(reloaded.getByTestId('status')).toHaveText('recording');
  await expect(page.getByTestId('plugin-recording')).toBeVisible();
});
