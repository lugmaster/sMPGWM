// Run with Node and playwright-core available on NODE_PATH; uses installed Chrome.
const assert = require('node:assert/strict');
const {execFileSync} = require('node:child_process');
const {readFileSync} = require('node:fs');
const http = require('node:http');
const path = require('node:path');
const {chromium} = require('playwright-core');

const root = path.resolve(__dirname, '..');
const configuration = JSON.parse(execFileSync(process.env.ASTEROID_PYTHON || 'python', ['-c',
  'import json; from batch_config import DEFAULTS; from appearance_settings import APPEARANCE_PRESETS; print(json.dumps({"defaults": DEFAULTS, "appearance_presets": APPEARANCE_PRESETS, "ready": True}))',
], {cwd: root, encoding: 'utf8'}));
const material = {id: 'default', revision: 1, name: 'Original', read_only: true, materials: {}};
const responses = {
  '/api/config': configuration,
  '/api/material-presets': {presets: [material]},
  '/api/bulk-runs': {runs: []},
  '/api/jobs': {jobs: [], total: 0, offset: 0, limit: 50},
};
const server = http.createServer((request, response) => {
  const pathname = new URL(request.url, 'http://localhost').pathname;
  if (responses[pathname]) {
    response.setHeader('Content-Type', 'application/json');
    response.end(JSON.stringify(responses[pathname]));
  } else if (['/', '/app.js', '/styles.css'].includes(pathname)) {
    response.setHeader('Content-Type', pathname === '/' ? 'text/html' : pathname.endsWith('.js') ? 'text/javascript' : 'text/css');
    response.end(readFileSync(path.join(root, 'web', pathname === '/' ? 'index.html' : pathname.slice(1))));
  } else {
    response.writeHead(404);
    response.end();
  }
});

async function main() {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const browser = await chromium.launch({channel: 'chrome', headless: true});
  try {
    const page = await browser.newPage({viewport: {width: 1440, height: 1100}});
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(`http://127.0.0.1:${server.address().port}`);
    await page.waitForFunction(() => !document.querySelector('#reset-settings').disabled);
    const appearance = page.locator('select[name="template"]');
    const group = name => page.locator(`[data-appearance-setting="${name}"]`);
    const settings = () => page.evaluate(() => readSettings());

    assert.equal(await group('use_antialiasing').isVisible(), true);
    assert.equal(await group('use_palette').isVisible(), false);
    assert.equal(await group('outline_colors').isVisible(), false);
    assert.deepEqual((await settings()).appearance_settings, configuration.appearance_presets.realistic);

    for (const [template, preset] of Object.entries(configuration.appearance_presets)) {
      await appearance.selectOption(template);
      assert.deepEqual((await settings()).appearance_settings, preset);
      for (const name of ['use_antialiasing', 'use_palette', 'preserve_custom_colors', 'trim_pixel_edges', 'outline_colors', 'alpha_clip', 'median_filter_size']) {
        assert.equal(await group(name).isVisible(), Object.hasOwn(preset, name), `${template}: ${name}`);
      }
      assert.equal(await page.locator('#appearance-options [name]').count(), 0);
      assert.equal(await page.evaluate(() => document.querySelector('#batch-form').checkValidity()), true);
    }

    await appearance.selectOption('pixel-art-dusty-space');
    await page.getByRole('button', {name: 'Remove outline layer 2', exact: true}).click();
    assert.deepEqual((await settings()).appearance_settings.outline_colors, ['#000000']);
    await page.locator('#appearance-custom-colors').uncheck();
    await page.locator('#appearance-palette').uncheck();
    assert.equal(await group('preserve_custom_colors').isVisible(), false);
    assert.equal(await page.locator('#appearance-custom-colors').isDisabled(), true);
    await page.locator('#appearance-palette').check();
    assert.equal(await group('preserve_custom_colors').isVisible(), true);
    assert.equal(await page.locator('#appearance-custom-colors').isChecked(), false);
    await page.locator('#appearance-custom-colors').check();
    await page.locator('#appearance-palette').uncheck();
    await page.locator('#appearance-alpha-enabled').uncheck();
    assert.equal(await page.locator('#appearance-alpha').isVisible(), false);
    assert.equal(await page.locator('#appearance-alpha').isDisabled(), true);
    await page.locator('#appearance-median').selectOption('3');
    await page.locator('#appearance-trim').fill('2');
    const edited = (await settings()).appearance_settings;
    assert.deepEqual(edited, {alpha_clip: null, median_filter_size: 3, use_palette: false, preserve_custom_colors: true, trim_pixel_edges: 2, outline_colors: ['#000000']});
    await appearance.selectOption('realistic');
    assert.deepEqual((await settings()).appearance_settings, configuration.appearance_presets.realistic);
    assert.equal(await page.locator('#appearance-trim').isDisabled(), true);
    await appearance.selectOption('pixel-art-dusty-space');
    assert.deepEqual((await settings()).appearance_settings, edited);
    assert.equal(await group('preserve_custom_colors').isVisible(), false);
    await page.locator('#appearance-palette').check();
    assert.equal(await page.locator('#appearance-custom-colors').isChecked(), true);
    await page.locator('#appearance-custom-colors').uncheck();

    await page.getByRole('button', {name: 'Remove outline layer 1', exact: true}).click();
    assert.deepEqual((await settings()).appearance_settings.outline_colors, []);
    for (let count = 0; count < 4; count++) await page.locator('#add-appearance-outline').click();
    assert.equal(await page.locator('#add-appearance-outline').isDisabled(), true);
    assert.equal((await settings()).appearance_settings.outline_colors.length, 4);
    await page.locator('#reset-appearance').click();
    assert.deepEqual((await settings()).appearance_settings, configuration.appearance_presets['pixel-art-dusty-space']);

    await page.evaluate(() => setSettings({template: 'pixel-art-steam-lords-32x', appearance_settings: {
      alpha_clip: 42, median_filter_size: 5, use_palette: false, preserve_custom_colors: false, trim_pixel_edges: 0, outline_colors: ['#123456', '#abcdef'],
    }}));
    assert.deepEqual((await settings()).appearance_settings, {
      alpha_clip: 42, median_filter_size: 5, use_palette: false, preserve_custom_colors: false, trim_pixel_edges: 0, outline_colors: ['#123456', '#abcdef'],
    });
    await page.locator('#appearance-alpha').fill('255');
    assert.equal(await page.evaluate(() => document.querySelector('#batch-form').checkValidity()), false);
    await page.locator('#appearance-alpha-enabled').uncheck();
    assert.equal(await page.evaluate(() => document.querySelector('#batch-form').checkValidity()), true);
    await page.evaluate(() => setSettings({template: 'pixel-art-dusty-space'}));
    assert.deepEqual((await settings()).appearance_settings, configuration.appearance_presets['pixel-art-dusty-space']);
    await page.locator('#reset-settings').click();
    assert.equal(await appearance.inputValue(), 'realistic');
    await appearance.selectOption('pixel-art-steam-lords-32x');
    assert.deepEqual((await settings()).appearance_settings, configuration.appearance_presets['pixel-art-steam-lords-32x']);
    const serialized = await settings();
    for (const name of Object.keys(serialized.appearance_settings)) assert.equal(Object.hasOwn(serialized, name), false);
    await page.route('**/api/jobs', async route => {
      if (route.request().method() !== 'POST') return route.continue();
      const config = route.request().postDataJSON();
      await route.fulfill({status: 202, contentType: 'application/json', body: JSON.stringify({
        id: 'a'.repeat(32), status: 'completed', created_at: new Date().toISOString(),
        config, effective_config: config, progress: {completed: 0, total: 0},
      })});
    });
    await appearance.selectOption('pixel-art-dusty-space');
    const submission = page.waitForRequest(request => request.method() === 'POST' && request.url().endsWith('/api/jobs'));
    await page.locator('#run-button').click();
    const payload = (await submission).postDataJSON();
    assert.equal(payload.template, 'pixel-art-dusty-space');
    assert.equal(payload.appearance_settings.use_palette, true);
    assert.equal(payload.appearance_settings.preserve_custom_colors, true);
    assert.equal(Object.hasOwn(payload, 'preserve_custom_colors'), false);
    assert.deepEqual(errors, []);
    console.log('Appearance UI verified: all presets, relevant controls, outline editing, draft retention, reset, saved settings, serialization, and validation.');
  } finally {
    await browser.close();
  }
}

main().catch(error => { console.error(error); process.exitCode = 1; }).finally(() => server.close());
