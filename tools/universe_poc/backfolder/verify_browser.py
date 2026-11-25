"""Exercise the recipe editor in an isolated store using a real browser.

--demo also captures nine actual GPU frames and accepts their tuples.
"""

import argparse
from copy import deepcopy
from pathlib import Path
import shutil
import tempfile
import threading

from playwright.sync_api import expect, sync_playwright

from serve import UniverseServer
from universe_settings import GENERATOR_VERSION


def recipe_request(page, action, payload):
    result = page.evaluate('''async ({action, payload}) => {
        const response = await fetch(`/api/recipes/${action}`, {
            method: 'POST', headers: {'Content-Type': 'application/json', 'X-Universe-Request': '1'},
            body: JSON.stringify(payload)
        });
        return {ok: response.ok, body: await response.json()};
    }''', {'action': action, 'payload': payload})
    assert result['ok'], result['body']
    return result['body']


def verify_member_actions(page, saved_orb, saved_collection):
    identity = saved_orb['id']
    group = page.locator(f'#collection-members tbody[data-orb-id="{identity}"]')
    expect(group.locator('tr')).to_have_count(2)
    expect(group.locator('.member-role')).to_have_count(1)
    expect(group.locator('.member-heading')).to_contain_text(saved_orb['revision'][:16])
    expect(group.locator('.member-role input, .member-role button')).to_have_count(0)

    newer_content = deepcopy(saved_orb['content'])
    newer_content['orb_presets'][0]['body_roles'] = ['suns', 'planets', 'moons']
    newer_content['orb_presets'][0]['size_types'] = ['large', 'small']
    newer = recipe_request(page, 'orb/save', {
        'id': identity, 'name': 'Updated browser sun', 'content': newer_content,
    })
    assert newer['revision'] != saved_orb['revision']
    expect(group.locator('.member-heading')).to_contain_text(saved_orb['revision'][:16])
    expect(group.locator('.member-role')).to_have_count(1)

    # A failed current-revision lookup leaves the owned member snapshot intact.
    page.route('**/api/recipes/orb/load', lambda route: route.fulfill(
        status=404, json={'error': 'Saved orb unavailable for update'}))
    group.locator('[data-member-action="update"]').click()
    expect(page.locator('#error')).to_contain_text('Saved orb unavailable for update')
    expect(group.locator('.member-heading')).to_contain_text(saved_orb['revision'][:16])
    page.unroute('**/api/recipes/orb/load')

    group.locator('[data-member-action="update"]').click()
    expect(group.locator('.member-heading')).to_contain_text(newer['revision'][:16])
    expect(group.locator('.member-heading')).to_contain_text('Updated browser sun')
    expect(group.locator('[data-member-action="update"]')).to_be_focused()
    expect(group.locator('tr')).to_have_count(4)
    expect(group.locator('.member-role')).to_have_count(3)
    for size in ('Large', 'Small'):
        expect(group.locator(f'[role="img"][aria-label="{size} eligible"]')).to_have_count(3)
    for size in ('Ultra Large', 'Medium'):
        expect(group.locator(f'[role="img"][aria-label="{size} not eligible"]')).to_have_count(3)
    expect(page.locator('#coverage td.covered')).to_have_count(6)
    expect(page.locator('#orb-name')).to_have_value('Browser dry terran')
    expect(page.locator('#collection-status')).to_contain_text('Unsaved')
    if group.locator('[data-member-action="update"]').is_enabled():
        group.locator('[data-member-action="update"]').click()
        expect(group.locator('.member-heading')).to_contain_text(newer['revision'][:16])
    expect(page.locator('#member-select option')).to_have_count(1)

    group.locator('[data-member-action="delete"]').click()
    expect(page.locator('#collection-members tbody[data-orb-id]')).to_have_count(0)
    expect(page.locator('#member-select option')).to_have_count(0)
    retained_orb = recipe_request(page, 'orb/load', {'id': identity})
    assert retained_orb['revision'] == newer['revision']
    retained_collection = recipe_request(page, 'collection/load', {'id': saved_collection['id']})
    assert retained_collection['revision'] == saved_collection['revision']
    assert retained_collection['content']['member_pins'][0]['revision'] == saved_orb['revision']

    # Restore the original selection for the subsequent authoring/export checks.
    page.locator('#collection-orb').select_option(identity)
    page.locator('#collection-orb-revision').select_option(saved_orb['revision'])
    page.locator('#add-member').click()
    expect(group.locator('.member-role')).to_have_count(1)
    expect(page.locator('#orb-name')).to_have_value('Browser dry terran')
    if page.locator('#add-member').is_enabled():
        page.locator('#add-member').click()
    expect(page.locator('#member-select option')).to_have_count(1)


def verify(url, output, demo=False, server=None):
    import json
    import time
    started = time.monotonic()
    evidence = {'demo': demo, 'source_resolution': 4096, 'viewport': [1440, 1000]}
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(channel="msedge", headless=True)
        page = browser.new_page(viewport={"width": 1440, "height": 1000})
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("dialog", lambda dialog: dialog.accept(dialog.default_value) if dialog.type == 'prompt' else dialog.accept())
        page.goto(url)
        expect(page.locator("#type option")).to_have_count(10, timeout=30000)
        expect(page.locator("#coverage td.covered")).to_have_count(12)
        expect(page.locator("#save-collection")).to_be_disabled()
        expect(page.locator("#orb-select")).to_have_count(0)
        expect(page.locator("#apply-scene")).to_have_count(0)
        expect(page.locator("#tuples img")).to_have_count(3)
        expect(page.locator('#collection-members thead th')).to_have_text([
            'Name', 'Revision', 'Body role', 'Ultra Large', 'Large', 'Medium', 'Small', 'Actions'])
        expect(page.locator('#collection-members .member-heading')).to_have_count(2)
        expect(page.locator('#collection-members .member-role')).to_have_count(3)
        expect(page.locator('#collection-members tbody tr')).to_have_count(5)
        expect(page.locator('#collection-members .member-role button')).to_have_count(0)
        width = page.locator('#orb-editor').bounding_box()['width']
        assert 240 <= width <= 260, width
        evidence['editor_width'] = width
        original_collection = page.locator('#edit-collection').input_value()
        original_revision = page.locator('#edit-collection-revision').input_value()
        original_universe = page.locator('#edit-universe').input_value()
        original_universe_revision = page.locator('#edit-universe-revision').input_value()
        page.locator('#orb-name').fill('Reusable browser sun')
        with page.expect_response(lambda response: response.url.endswith('/api/recipes/orb/save')) as response:
            page.locator('#save-orb').click()
        saved_sun = response.value.json()
        assert response.value.ok, saved_sun
        page.locator('#new-collection').click()
        page.locator('#collection-name').fill('Browser collection')
        page.locator('#new-orb').click()
        page.locator('#orb-name').fill('Browser dry terran')
        page.locator('#collection-orb').select_option(saved_sun['id'])
        page.locator('#collection-orb-revision').select_option(saved_sun['revision'])
        expect(page.locator('#member-select option')).to_have_count(0)
        expect(page.locator('#orb-name')).to_have_value('Browser dry terran')
        page.locator('#add-member').click()
        expect(page.locator('#save-orb')).to_be_disabled()
        expect(page.locator('#copy-orb')).to_be_disabled()
        expect(page.locator('#member-select option')).to_have_count(1)
        with page.expect_response(lambda response: response.url.endswith('/api/recipes/collection/save')) as response:
            page.locator('#save-collection').click()
        saved_collection = response.value.json()
        assert response.value.ok, saved_collection
        assert len(saved_collection['content']['orb_presets']) == 1
        expect(page.locator('#orb-name')).to_have_value('Browser dry terran')
        expect(page.locator('#collection-status')).to_contain_text('Active orb draft is not included')
        verify_member_actions(page, saved_sun, saved_collection)
        evidence['collection_member_actions'] = 'dropdown add, current update, failed update, delete, immutable saved pins'
        salt = page.locator('#seed-salt').input_value()
        page.locator('#rotation').fill('0.25')
        page.locator('#light-x').fill('0.2')
        if server:
            for specification in server.recipes.types:
                page.locator('#type').select_option(specification['id'])
                expect(page.locator('#layer-options input')).to_have_count(len(specification['layers']))
                for layer in specification['layers']:
                    expect(page.locator(f'#layer-options input[value="{layer["id"]}"]')).to_be_checked(checked=layer['default_enabled'])
                expect(page.locator('#palette input[type=color]')).to_have_count(len(specification['slots']))
                expect(page.locator('#roles input[value=planets]')).to_be_checked()
                expect(page.locator('#roles input[value=moons]')).to_be_checked()
                expect(page.locator('#sizes input:checked')).to_have_count(4)
                expect(page.locator('#seed-salt')).to_have_value(salt)
                expect(page.locator('#rotation')).to_have_value('0.25')
                expect(page.locator('#light-x')).to_have_value('0.2')
        page.locator('#type').select_option('terran_dry')
        layer = page.locator('#layer-options input').first
        layer.set_checked(not layer.is_checked())
        custom_checked = layer.is_checked()
        page.locator('#palette input[type=number]').first.fill('191')
        page.locator('#type').select_option('terran_dry')
        expect(layer).to_be_checked(checked=custom_checked)
        page.locator('#type').select_option('star')
        page.locator('#undo-scene').click()
        expect(page.locator('#type')).to_have_value('terran_dry')
        expect(page.locator('#layer-options input').first).to_be_checked(checked=custom_checked)
        expect(page.locator('#palette input[type=number]').first).to_have_value('191')
        page.locator('#load-orb').click()
        expect(page.locator('#orb-library')).to_be_visible()
        page.locator('#library-orb').select_option(saved_sun['id'])
        page.keyboard.press('Escape')
        expect(page.locator('#orb-library')).not_to_be_visible()
        expect(page.locator('#load-orb')).to_be_focused()
        expect(page.locator('#orb-name')).to_have_value('Browser dry terran')
        # A completed obsolete A preview must not repopulate the later A draft.
        page.route('**/api/recipes/preview', lambda route: route.fulfill(json={'id': 'obsolete'}))
        page.route('**/api/recipes/jobs/obsolete', lambda route: route.fulfill(json={'status': 'complete', 'frames': [{'frame_index': 0, 'thumbnail_url': '/missing.png'}]}))
        page.route('**/api/recipes/cancel', lambda route: route.fulfill(json={'status': 'cancelled'}))
        page.locator('#capture').click()
        page.locator('#type').select_option('star')
        page.locator('#type').select_option('terran_dry')
        page.wait_for_timeout(1800)
        expect(page.locator('#frames .frame-card')).to_have_count(0)
        expect(page.locator('#accept')).to_be_disabled()
        page.unroute('**/api/recipes/preview')
        page.unroute('**/api/recipes/jobs/obsolete')
        page.unroute('**/api/recipes/cancel')
        page.locator('#type').select_option('gas_giant_2')
        page.locator('#orb-name').fill('Browser gas giant')
        page.locator('#palette input[type=number]').first.fill('191')
        layer = page.locator('#layer-options input').last
        layer.set_checked(not layer.is_checked())
        custom_checked = layer.is_checked()
        page.locator('#palette-name').fill('Upstream gas giant with reviewed alpha')
        if demo:
            preview_start = time.monotonic()
            page.locator('#preview-seed').fill('42')
            page.locator('#capture').click()
            expect(page.locator('#frames .frame-card')).to_have_count(9, timeout=300000)
            evidence['preview_seconds'] = round(time.monotonic() - preview_start, 3)
            expect(page.locator('#save-orb')).to_be_disabled()
            for frame in (0, 3, 6):
                page.locator(f'#frames input[value="{frame}"]').check()
            page.locator('#accept').click()
            expect(page.locator('#tuples .tuple-row')).to_have_count(3)
            page.locator('#accept').click()
            expect(page.locator('#tuple-status')).to_contain_text('3 duplicates skipped')
            with page.expect_response(lambda response: response.url.endswith('/api/recipes/orb/save')) as response:
                page.locator('#save-orb').click()
            saved_orb = response.value.json()
            assert response.value.ok, saved_orb
            evidence['orb_revision'] = saved_orb['revision']
            assert len(saved_orb['previews']) == 3, saved_orb.get('preview_error')
            page.locator('#new-orb').click()
            page.locator('#load-orb').click()
            page.locator('#library-orb').select_option(saved_orb['id'])
            page.locator('#library-orb-revision').select_option(saved_orb['revision'])
            page.locator('#confirm-orb').click()
            expect(page.locator('#orb-name')).to_have_value('Browser gas giant')
            expect(page.locator('#layer-options input').last).to_be_checked(checked=custom_checked)
            expect(page.locator('#palette input[type=number]').first).to_have_value('191')
            expect(page.locator('#tuples .tuple-row')).to_have_count(3)
            expect(page.locator('#tuples img')).to_have_count(3)
            page.locator('#collection-orb').select_option(saved_orb['id'])
            page.locator('#collection-orb-revision').select_option(saved_orb['revision'])
            page.locator('#add-member').click()
            expect(page.locator('#member-select option')).to_have_count(2)
            expect(page.locator('#coverage td.covered')).to_have_count(12)
            while page.locator('#tuples .tuple-row').count():
                page.locator('#tuples button').first.click()
            expect(page.locator('#save-orb')).to_be_disabled()
            with page.expect_response(lambda response: response.url.endswith('/api/recipes/collection/save')) as response:
                page.locator('#save-collection').click()
            saved_collection = response.value.json()
            assert response.value.ok, saved_collection
            assert saved_collection['readiness']['ready']
            assert len(saved_collection['content']['orb_presets'][1]['tuples']) == 3
            page.locator('#load-orb').click()
            page.locator('#confirm-orb').click()
            expect(page.locator('#tuples .tuple-row')).to_have_count(3)
        page.screenshot(path=str(output / 'recipe-editor.png'), full_page=True)
        page.locator('#settings-tab').click()
        expect(page.locator('#save-universe')).to_be_disabled()
        page.locator('#universe-name').fill('Browser universe')
        expect(page.locator('#config-fields select')).to_have_count(5)
        expect(page.locator('#config-fields input')).to_have_count(0)
        expect(page.locator('#setting-universe_size option')).to_have_text(['Small', 'Medium', 'Large'])
        page.locator('#setting-universe_size').select_option('large')
        expect(page.locator('#setting-universe_size-help')).to_contain_text('1 ultra-large, 3 large and 5 medium')
        expect(page.locator('#setting-small_systems-help')).to_contain_text('Many: 15–20')
        page.locator('#setting-universe_size').select_option('small')
        expect(page.locator('#setting-small_systems-help')).to_contain_text('Few: 2–3')
        for key, value in [('planets', 'few'), ('moons', 'few'), ('small_systems', 'average'), ('placement', 'isolated')]:
            page.locator(f'#setting-{key}').select_option(value)
        expect(page.locator('#setting-placement-help')).to_contain_text('avoid clusters')
        with page.expect_response(lambda response: response.url.endswith('/api/recipes/universe/save')) as response:
            page.locator('#copy-universe').click()
        saved_universe = response.value.json()
        assert response.value.ok, saved_universe
        assert saved_universe['content'] == {
            'generator_version': GENERATOR_VERSION, 'universe_size': 'small', 'planets': 'few',
            'moons': 'few', 'small_systems': 'average', 'placement': 'isolated',
        }
        expect(page.locator('#edit-universe')).to_have_value(saved_universe['id'])
        page.screenshot(path=str(output / 'generation-settings.png'), full_page=True)
        page.locator('#generator-tab').click()
        page.locator('#run-universe').select_option(saved_universe['id'])
        expect(page.locator('#generate')).to_be_enabled()
        requests = []
        simulated_state = {'status': 'idle', 'log': '', 'error': None}
        simulated_exports = {'exports': []}
        terminal_status = 'cancelled'

        def capture_generation(route):
            requests.append(route.request.post_data_json)
            simulated_state['status'] = terminal_status
            simulated_exports['exports'] = [{
                'id': f'browser-partial-{len(requests)}', 'completed_at': '2026-11-22T12:00:00+00:00',
                'manifest': {}, 'images': [],
            }]
            route.fulfill(json={'status': 'running'})

        page.route('**/api/recipes/generate', capture_generation)
        page.route('**/api/status', lambda route: route.fulfill(json=simulated_state))
        page.route('**/api/exports', lambda route: route.fulfill(json=simulated_exports))
        page.locator('#world-seed').fill('9007199254740991')
        page.locator('#output-count').fill('2')
        page.locator('#generate').click()
        expect(page.locator('#error')).to_contain_text('last output seed exceeds')
        assert not requests
        page.locator('#world-seed').fill('42')
        page.locator('#output-count').fill('0')
        page.locator('#generate').click()
        expect(page.locator('#error')).to_contain_text('between 1 and 20')
        assert not requests
        page.locator('#output-count').fill('3')
        expect(page.locator('#batch-seeds')).to_contain_text('42 through 44')
        with page.expect_response(lambda response: response.url.endswith('/api/recipes/generate')):
            page.locator('#generate').click()
        assert len(requests) == 1 and requests[0]['seed'] == 42 and requests[0]['output_count'] == 3
        assert requests[0]['universe_revision'] == saved_universe['revision']
        expect(page.locator('#error')).to_be_hidden()
        expect(page.locator('#generation-status')).to_have_text('cancelled', timeout=10000)
        expect(page.locator('#export-select')).to_have_value('browser-partial-1')
        for terminal_status in ('failed', 'complete', 'complete'):
            expect(page.locator('#generate')).to_be_enabled(timeout=10000)
            with page.expect_response(lambda response: response.url.endswith('/api/recipes/generate')):
                page.locator('#generate').click()
            expect(page.locator('#generation-status')).to_have_text(terminal_status, timeout=10000)
            expect(page.locator('#export-select')).to_have_value(f'browser-partial-{len(requests)}')
        expect(page.locator('#generate')).to_be_enabled(timeout=10000)
        page.unroute('**/api/recipes/generate')
        page.unroute('**/api/status')
        page.unroute('**/api/exports')
        page.reload()
        expect(page.locator('#type option')).to_have_count(10, timeout=30000)
        page.locator('#generator-tab').click()
        page.locator('#output-count').fill('1')
        if demo:
            page.locator('#generator-tab').click()
            page.locator('#run-collection').select_option(saved_collection['id'])
            page.locator('#run-collection-revision').select_option(saved_collection['revision'])
            page.locator('#run-universe').select_option(saved_universe['id'])
            expect(page.locator('#generate')).to_be_enabled()
            page.locator('#world-seed').fill('42')
            export_start = time.monotonic()
            page.locator('#generate').click()
            expect(page.locator('#generation-status')).to_have_text('complete', timeout=600000)
            evidence['export_seconds'] = round(time.monotonic() - export_start, 3)
            evidence['export_settings'] = saved_universe['content']
            expect(page.locator('#export-gallery img').first).to_be_visible()
            page.screenshot(path=str(output / 'recipe-universe.png'), full_page=True)
        for panel in ('builder', 'settings', 'generator'):
            page.locator(f'#{panel}-tab').click()
            page.set_viewport_size({'width': 390, 'height': 844})
            page.keyboard.press('Escape')
            page.wait_for_function('() => document.documentElement.scrollWidth <= innerWidth')
            page.screenshot(path=str(output / f'recipe-{panel}-mobile.png'), full_page=True)
        if server:
            assert server.recipes.load_collection(original_collection)['revision'] == original_revision
            assert server.recipes.load_universe(original_universe)['revision'] == original_universe_revision
        assert not errors, errors
        expect(page.locator('#error')).to_be_hidden()
        browser.close()
    evidence['total_seconds'] = round(time.monotonic() - started, 3)
    (output / 'evidence.json').write_text(json.dumps(evidence, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--demo", action="store_true")
    parser.add_argument("--review", action="store_true", help="Run the same current-workflow checks")
    parser.add_argument("--url", help="Use an existing server; otherwise create an isolated store")
    args = parser.parse_args()
    prototype = Path(__file__).resolve().parent
    output = prototype / "diagnostics/browser"
    output.mkdir(parents=True, exist_ok=True)
    if args.url:
        verify(args.url, output, args.demo)
    else:
        with tempfile.TemporaryDirectory(prefix="recipe_ui_", dir=prototype) as temporary:
            root = Path(temporary)
            shutil.copy2(prototype / "config.json", root / "config.json")
            shutil.copytree(prototype / "web", root / "web")
            server = UniverseServer(("127.0.0.1", 0), root)
            thread = threading.Thread(target=server.serve_forever, daemon=True)
            thread.start()
            try:
                verify(f"http://127.0.0.1:{server.server_port}", output, args.demo, server)
            finally:
                server.shutdown(); server.server_close(); thread.join()
    print("Recipe browser verification passed", flush=True)


if __name__ == "__main__":
    main()
