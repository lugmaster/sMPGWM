"""Browser regression for transient whole-palette HSV controls; no GPU capture required."""

import colorsys
from copy import deepcopy
from pathlib import Path
import shutil
import tempfile
import threading

from playwright.sync_api import expect, sync_playwright

from orb_model import color_identity
from serve import UniverseServer


SLIDERS = ('palette-hue', 'palette-saturation', 'palette-value')


def transformed(colors, hue=0, saturation=0, value=0):
    result = []
    for color in colors:
        rgb = [int(color[index:index + 2], 16) / 255 for index in (1, 3, 5)]
        h, s, v = colorsys.rgb_to_hsv(*rgb)
        rgb = colorsys.hsv_to_rgb((h + hue / 360) % 1, min(1, max(0, s + saturation / 100)),
                                 min(1, max(0, v + value / 100)))
        result.append('#' + ''.join(f'{int(component * 255 + 0.5):02x}' for component in rgb))
    return result


def verify(url, server, output):
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(channel='msedge', headless=True)
        page = browser.new_page(viewport={'width': 1440, 'height': 1000})
        errors = []
        page.on('pageerror', lambda error: errors.append(str(error)))
        page.on('dialog', lambda dialog: dialog.accept())
        page.goto(url)
        expect(page.locator('#type option')).to_have_count(10, timeout=30000)
        colors = page.locator('#palette input[type=color]')
        alpha = page.locator('#palette input[type=number]')
        original_id = page.locator('#color-select').input_value()
        original_collection = server.recipes.load_collection(page.locator('#edit-collection').input_value())
        original_orb = deepcopy(original_collection['content']['orb_presets'][0])
        known = ['#ff0000', '#00ff00', '#0000ff', '#808080', '#000000', '#ffffff', '#804020']
        baseline = [known[index % len(known)] for index in range(colors.count())]
        for index, value in enumerate(baseline):
            colors.nth(index).fill(value)
            alpha.nth(index).fill(str((index * 37 + 41) % 256))
        original_alpha = alpha.evaluate_all('(inputs) => inputs.map(input => input.value)')

        def slider(name, value):
            page.locator('#' + name).evaluate('(input, value) => { input.value = value; input.dispatchEvent(new Event("input", {bubbles: true})); }', str(value))

        def assert_rgb(expected, tolerance=0):
            actual = colors.evaluate_all('(inputs) => inputs.map(input => input.value)')
            assert len(actual) == len(expected)
            assert all(abs(int(a[index:index + 2], 16) - int(b[index:index + 2], 16)) <= tolerance
                       for a, b in zip(actual, expected) for index in (1, 3, 5)), (actual, expected)
            assert alpha.evaluate_all('(inputs) => inputs.map(input => input.value)') == original_alpha

        def neutral():
            for name in SLIDERS:
                expect(page.locator('#' + name)).to_have_value('0')

        neutral()
        slider('palette-hue', 120)
        assert_rgb(transformed(baseline, hue=120), tolerance=1)
        slider('palette-hue', -180)
        assert_rgb(transformed(baseline, hue=-180), tolerance=1)
        slider('palette-hue', 0)
        assert_rgb(baseline)
        slider('palette-saturation', -100)
        assert_rgb(transformed(baseline, saturation=-100), tolerance=1)
        slider('palette-saturation', 0)
        assert_rgb(baseline)
        slider('palette-value', 100)
        assert_rgb(transformed(baseline, value=100), tolerance=1)
        slider('palette-value', -100)
        assert_rgb(['#000000'] * len(baseline))
        slider('palette-value', 0)
        assert_rgb(baseline)
        slider('palette-hue', 37)
        slider('palette-saturation', -25)
        slider('palette-value', -15)
        adjusted = transformed(baseline, hue=37, saturation=-25, value=-15)
        assert_rgb(adjusted, tolerance=1)
        adjusted = colors.evaluate_all('(inputs) => inputs.map(input => input.value)')
        page.locator('#reset-hsv').click()
        neutral()
        assert_rgb(baseline)
        slider('palette-hue', 37)
        slider('palette-saturation', -25)
        slider('palette-value', -15)
        page.locator('#palette-name').fill('HSV adjusted palette')
        page.locator('#save-color').click()
        expect(page.locator('#color-status')).to_contain_text('HSV adjusted palette')
        adjusted_id = page.locator('#color-select').input_value()
        assert adjusted_id != original_id
        page.locator('#color-select').select_option(original_id)
        neutral()
        page.locator('#color-select').select_option(adjusted_id)
        neutral()
        assert_rgb(adjusted)

        # Feed the normal color/tuple representation to the existing API, then reload it in the UI.
        scene = server.recipes.catalogue[original_orb['scene_type']]
        rgba = [value + f'{int(original_alpha[index]):02x}' for index, value in enumerate(adjusted)]
        color = {'format_version': 1, 'name': 'HSV adjusted palette', 'scene_type': scene['id'],
                 'slots': scene['slots'], 'palette_groups': scene['palette_groups'], 'rgba': rgba}
        color['color_preset_id'] = color_identity(color)
        assert color['color_preset_id'] == adjusted_id
        original_orb['tuples'] = [{'frame_index': 4, 'color_preset_id': adjusted_id}]
        response = page.request.post(url + '/api/recipes/orb/save',
                                     headers={'X-Universe-Request': '1'}, data={
                                         'name': 'HSV reload regression', 'content': {
                                             'orb_presets': [original_orb], 'colors': {adjusted_id: color}}})
        assert response.ok, response.text()
        saved = response.json()
        assert saved['content']['colors'][adjusted_id]['rgba'] == rgba
        assert set(saved['content']['colors'][adjusted_id]) == {'format_version', 'name', 'scene_type', 'slots',
                                                              'palette_groups', 'rgba', 'color_preset_id'}
        assert all('hsv' not in key.lower() for key in saved['content']['orb_presets'][0])
        slider('palette-hue', 90)
        page.locator('#load-orb').click()
        page.locator('#library-orb').select_option(saved['id'])
        page.locator('#confirm-orb').click()
        expect(page.locator('#orb-name')).to_have_value('HSV reload regression')
        neutral()
        assert_rgb(adjusted)
        page.locator('#orb-name').fill('HSV normal save regression')
        with page.expect_response(lambda result: result.url.endswith('/api/recipes/orb/save')) as response:
            page.locator('#save-orb').click()
        assert response.value.ok, response.value.text()
        resaved = response.value.json()
        assert resaved['content']['colors'][adjusted_id]['rgba'] == rgba
        assert set(resaved['content']) == {'model_version', 'seed_policy', 'orb_presets', 'colors'}
        assert server.recipes.load_collection(original_collection['id']) == original_collection

        slider('palette-hue', 20)
        before_manual = colors.evaluate_all('(inputs) => inputs.map(input => input.value)')
        colors.first.fill('#123456')
        neutral()
        before_manual[0] = '#123456'
        assert_rgb(before_manual)
        slider('palette-value', -10)
        alpha.first.fill('123')
        expect(page.locator('#palette-value')).to_have_value('-10')
        page.locator('#type').select_option('terran_dry')
        neutral()
        slider('palette-hue', 15)
        page.locator('#reset-colors').click()
        neutral()
        page.locator('#palette-hue').scroll_into_view_if_needed()
        page.screenshot(path=str(output / 'palette-hsv-desktop.png'), full_page=True)
        page.set_viewport_size({'width': 390, 'height': 844})
        page.wait_for_function('document.documentElement.scrollWidth <= innerWidth')
        page.screenshot(path=str(output / 'palette-hsv-mobile.png'), full_page=True)
        assert not errors, errors
        expect(page.locator('#error')).to_be_hidden()
        browser.close()


def main():
    prototype = Path(__file__).resolve().parent
    output = prototype / 'diagnostics/browser'
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='palette_hsv_') as temporary:
        root = Path(temporary)
        shutil.copy2(prototype / 'config.json', root / 'config.json')
        shutil.copytree(prototype / 'web', root / 'web')
        server = UniverseServer(('127.0.0.1', 0), root)
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            verify(f'http://127.0.0.1:{server.server_port}', server, output)
        finally:
            server.shutdown()
            server.server_close()
            thread.join()
    print('Palette HSV browser verification passed', flush=True)


if __name__ == '__main__':
    main()
