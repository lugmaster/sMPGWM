"""Exercise the local frontend against an isolated database, never the live workspace."""

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from urllib.request import urlopen

from playwright.sync_api import expect, sync_playwright


def field(container, pointer):
    return container.locator("[data-path='" + json.dumps(pointer, separators=(',', ':')) + "']")


def check_expanded_editor(page):
    page.locator('#entity-select').select_option('enemies.yml')
    page.locator('#zoom-out').click()
    node = page.get_by_role('article', name='enemies: alien_fighter')
    relation = node.locator('.graph-relation').filter(has_text='DamageSource')
    relation.click()
    scene = page.locator('.graph-scene')
    transform = scene.evaluate('el => el.style.transform')
    pointer = ['Enemies', 0, 'Weapon', 'Range']
    original = field(node, pointer).input_value()
    expand = node.get_by_role('button', name='Expand editor')
    dialog = page.locator('#editor-dialog')
    weapon_range = field(dialog, pointer)
    fields = node.locator('.graph-node-fields')
    compact_height = fields.evaluate('el => el.clientHeight')
    fields.evaluate('el => el.scrollTop = el.scrollHeight')
    scroll = fields.evaluate('el => el.scrollTop')
    expand.click()
    expect(dialog).to_be_visible()
    expect(weapon_range).to_be_in_viewport()
    assert dialog.locator('.graph-node-fields').evaluate('el => el.clientHeight') > compact_height
    weapon_range.fill('0')
    weapon_range.blur()
    expect(weapon_range).to_have_attribute('aria-invalid', 'true')
    expect(page.locator('#commit')).to_be_disabled()
    weapon_range.fill('7')
    dialog.get_by_role('button', name='Done', exact=True).click()
    expect(dialog).not_to_be_visible()
    expect(field(node, pointer)).to_have_value('7')
    expect(expand).to_be_focused()
    assert fields.evaluate('el => el.scrollTop') == scroll
    expect(page.locator('#commit')).to_be_enabled()
    expand.click()
    expect(weapon_range).to_have_value('7')
    weapon_range.fill('8')
    page.keyboard.press('Escape')
    expect(dialog).not_to_be_visible()
    expect(field(node, pointer)).to_have_value('8')
    expect(page.locator('#draft-count')).to_have_text('1')
    expect(relation).to_have_attribute('aria-expanded', 'true')
    assert scene.evaluate('el => el.style.transform') == transform
    field(node, pointer).fill(original)
    expect(page.locator('#draft-count')).to_have_text('0')


def check_stat_browser(page, output):
    page.locator('#stats-open').click()
    dialog = page.locator('#stats-dialog')
    dialog.locator('#stats-ship').select_option('fighter')
    dialog.locator('#stats-loadout').select_option('starter')
    mass = dialog.locator('.stats-summary div').filter(has_text='Total mass').locator('strong')
    expect(mass).to_have_text('458 · Light')
    expect(dialog.locator('.stats-summary')).to_contain_text('+79/s')
    light = dialog.get_by_role('table', name='Movement · Light')
    expect(light.get_by_role('row').filter(has_text='Rotation speed').locator('td').last).to_have_text('9.6')
    expect(dialog).to_contain_text('Medium starts at a total mass of 500.')
    radar = dialog.get_by_role('row').filter(has_text='Radar range').locator('td').last
    expect(radar).to_have_text('0')
    health = dialog.get_by_role('row').filter(has_text='Health capacity').locator('td').last
    expect(health).to_have_text('200')
    dialog.locator('#stats-drafts').uncheck()
    expect(health).to_have_text('150')
    dialog.locator('#stats-drafts').check()
    dialog.locator('#stats-loadout').select_option('development')
    expect(mass).to_have_text('523 · Medium')
    dialog.locator('#stats-ship').select_option('fighter_m')
    expect(mass).to_have_text('543 · Heavy')
    dialog.locator('#stats-ship').select_option('fighter')
    expect(mass).to_have_text('523 · Medium')
    expect(dialog.locator('.stats-summary')).to_contain_text('+25/s')
    medium = dialog.get_by_role('table', name='Movement · Medium')
    expect(medium.get_by_role('row').filter(has_text='Afterburner acceleration').locator('td').last).to_have_text('2.024')
    expect(dialog).to_contain_text('Heavy starts at a total mass of 540.')
    expect(radar).to_have_text('1,500')
    armor = dialog.get_by_role('row').filter(has_text='Armor')
    expect(armor.locator('td').last).to_have_text('15 (13.04%)')
    armor.locator('summary').click()
    expect(armor).to_contain_text('20.00% (+6.96 percentage points)')
    armor.locator('summary').click()
    dialog.locator('.stats-summary').scroll_into_view_if_needed()
    page.screenshot(path=str(output / 'stats.png'))
    dialog.locator('summary').filter(has_text='Passive consumption').click()
    expect(dialog.locator('details[open]')).to_contain_text('Radar Scanner')
    dialog.get_by_role('button', name='Total').click()
    expect(dialog.locator('th[aria-sort="ascending"]')).to_have_text('Total')
    page.keyboard.press('Escape')
    expect(page.locator('#draft-count')).to_have_text('1')


def check_mass_class_draft(page):
    page.locator('#entity-select').select_option('mass_classes.yml')
    threshold = field(page.locator('.graph-node'), ['MassClasses', 1, 'MinMass'])
    threshold.fill('458')
    page.locator('#stats-open').click()
    dialog = page.locator('#stats-dialog')
    dialog.locator('#stats-loadout').select_option('starter')
    mass = dialog.locator('.stats-summary div').filter(has_text='Total mass').locator('strong')
    expect(mass).to_have_text('458 · Medium')
    expect(dialog.get_by_role('table', name='Movement · Medium')).to_be_visible()
    dialog.locator('#stats-drafts').uncheck()
    expect(mass).to_have_text('458 · Light')
    expect(dialog.get_by_role('table', name='Movement · Light')).to_be_visible()
    page.keyboard.press('Escape')
    threshold.fill('500')
    expect(page.locator('#draft-count')).to_have_text('0')


def run():
    output = Path(os.environ.get('BROWSER_OUTPUT', '/results'))
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as temporary:
        environment = dict(os.environ, DESIGNER_DATABASE=temporary + '/designer.sqlite3', DESIGNER_EXPORTS=temporary + '/exports')
        server = subprocess.Popen([sys.executable, '-m', 'uvicorn', 'tools.game_data_designer.app:create_app', '--factory',
                                   '--host', '127.0.0.1', '--port', '8767'], env=environment,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        try:
            for attempt in range(100):
                try:
                    with urlopen('http://127.0.0.1:8767/health') as response:
                        if response.status == 200:
                            break
                except OSError:
                    if server.poll() is not None:
                        raise RuntimeError(server.stderr.read().decode())
                    time.sleep(.1)
            else:
                raise RuntimeError('Test server did not start')
            with sync_playwright() as playwright:
                browser = playwright.chromium.launch(args=['--no-sandbox'])
                page = browser.new_page(viewport={'width': 1600, 'height': 1000}, device_scale_factor=1)
                errors = []
                page.on('pageerror', lambda error: errors.append(str(error)))
                try:
                    page.goto('http://127.0.0.1:8767/')
                    expect(page.locator('#entity-select')).to_be_enabled()
                    expect(page.locator('.graph-node')).to_have_count(3)
                    assert page.request.post('http://127.0.0.1:8767/exports', data={}).status == 201
                    page.locator('#refresh').click()
                    expect(page.locator('#version-label')).to_contain_text('v4.1')
                    snapshot = page.request.get('http://127.0.0.1:8767/designer/snapshot').json()
                    fighter = next(record for record in snapshot['records'] if record['kind'] == 'ships' and record['key'] == 'fighter')
                    fighter_node = page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]')
                    health = field(fighter_node, ['Ships', 0, 'Health'])
                    health.fill('200')
                    expect(page.locator('#draft-count')).to_have_text('1')
                    check_stat_browser(page, output)
                    expect(page.locator('#commit')).to_be_enabled()
                    page.reload()
                    expect(page.locator('#draft-count')).to_have_text('1')
                    expect(field(page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]'), ['Ships', 0, 'Health'])).to_have_value('200')

                    page.locator('#create-open').click()
                    create = page.locator('#create-form')
                    field(create, ['Ships', 0, 'Name']).fill('browser_created_ship')
                    field(create, ['Ships', 0, 'Description']).fill('Created by isolated browser test')
                    field(create, ['Ships', 0, 'PresentationId']).select_option(label='fighter')
                    field(create, ['Ships', 0, 'Health']).fill('150')
                    expect(page.locator('#create-submit')).to_be_enabled()
                    page.locator('#create-submit').click()
                    expect(page.locator('#create-dialog')).not_to_be_visible()
                    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
                    expect(page.locator('#commit')).to_be_disabled()
                    expect(page.locator('.graph-node')).to_have_count(3)
                    page.locator('#refresh').click()
                    expect(page.locator('.graph-node')).to_have_count(4)
                    expect(page.locator('#draft-count')).to_have_text('1')
                    page.locator('#commit').click()
                    expect(page.locator('#version-label')).to_contain_text('v4.2')
                    expect(page.locator('#draft-count')).to_have_text('0')

                    page.locator('#entity-select').select_option('crafting/crafting_recipe_definitions.yml')
                    roots = page.locator('.graph-node').count()
                    first = page.locator('.graph-node').first
                    relation_select = field(first, ['CraftingRecipeDefinitions', 0, 'RequiredComponents', 0, 'ItemId'])
                    resource = next(record for record in snapshot['records'] if record['document'] == 'items/resources.yml')
                    resource_value = dict(resource['value'], Id='browser_new_resource', DisplayName='Browser new resource')
                    assert page.request.post('http://127.0.0.1:8767/records', data={'document': 'items/resources.yml', 'value': resource_value}).status == 201
                    assert relation_select.locator('option', has_text='Browser new resource').count() == 0
                    first.locator('.graph-relation').filter(has_text='RequiredComponents').first.click()
                    expect(page.locator('.graph-node')).to_have_count(roots + 1)
                    expanded_before = page.locator('.graph-relation[aria-expanded=true]').count()
                    state_before = page.evaluate("JSON.parse(localStorage.getItem(Object.keys(localStorage).find(key=>key.startsWith('smpgwm.designer.board.'))))")
                    page.locator('#refresh').click()
                    expect(page.locator('.graph-node')).to_have_count(roots + 1)
                    assert page.locator('.graph-relation[aria-expanded=true]').count() == expanded_before
                    state_after = page.evaluate("JSON.parse(localStorage.getItem(Object.keys(localStorage).find(key=>key.startsWith('smpgwm.designer.board.'))))")
                    assert state_before['pan'] == state_after['pan'] and state_before['zoom'] == state_after['zoom']
                    expect(field(page.locator('.graph-node').first, ['CraftingRecipeDefinitions', 0, 'RequiredComponents', 0, 'ItemId']).locator('option', has_text='Browser new resource')).to_have_count(1)
                    page.locator('#fit').click()
                    page.screenshot(path=str(output / 'node-browser.png'), full_page=True)

                    page.locator('#entity-select').select_option('ship_definitions.yml')
                    fighter_node = page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]')
                    field(fighter_node, ['Ships', 0, 'Health']).fill('210')
                    saved = page.request.get('http://127.0.0.1:8767/records?document=ship_definitions.yml').json()
                    current = next(record for record in saved if record['id'] == fighter['id'])
                    current['value']['Health'] = 220
                    assert page.request.put(f'http://127.0.0.1:8767/records/{fighter["id"]}', data=current['value']).status == 200
                    page.locator('#commit').click()
                    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
                    expect(page.locator('#draft-count')).to_have_text('1')
                    page.locator('#refresh').click()
                    expect(page.locator('#board-notice')).to_contain_text('conflict')
                    page.locator('#drafts-open').click()
                    expect(page.locator('.draft-comparison')).to_have_count(1)
                    page.get_by_role('button', name='Keep my draft', exact=True).click()
                    page.get_by_role('button', name='Commit all drafts', exact=True).click()
                    expect(page.locator('#version-label')).to_contain_text('v4.3')

                    page.locator('#restore-open').click()
                    page.locator('#restore-version').select_option('game_data_v4.1')
                    page.locator('#restore-confirm').check()
                    page.locator('#restore-submit').click()
                    expect(page.locator('#restore-dialog')).not_to_be_visible()
                    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
                    page.locator('#refresh').click()
                    expect(page.locator('.graph-node')).to_have_count(3)
                    expect(field(page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]'), ['Ships', 0, 'Health'])).to_have_value('150')
                    exports = page.request.get('http://127.0.0.1:8767/exports').json()
                    assert [item['version'] for item in exports] == ['4.1', '4.2', '4.3']
                    check_expanded_editor(page)
                    check_mass_class_draft(page)
                    page.locator('#entity-select').select_option('crafting/crafting_recipe_definitions.yml')
                    recipes = [record for record in snapshot['records'] if record['kind'] == 'recipes']
                    producers = {record['value']['Output']['ItemId']: record for record in recipes}
                    recipe, index = next((record, index) for record in recipes for index, component in enumerate(record['value']['RequiredComponents'])
                                         if component['ItemId'] in producers and producers[component['ItemId']]['id'] != record['id'])
                    recipe_node = page.locator(f'.graph-node[data-record-id="{recipe["id"]}"]').first
                    recipe_node.locator('.graph-relation').filter(has_text=f'RequiredComponents[{index + 1}].ItemId').evaluate('(button) => button.click()')
                    component_key = recipe['value']['RequiredComponents'][index]['ItemId']
                    component_id = next(record['id'] for record in snapshot['records'] if record['kind'] == 'items' and record['key'] == component_key)
                    component_node = page.locator(f'.graph-node[data-record-id="{component_id}"]').first
                    expect(component_node.locator('.graph-relation').filter(has_text='Produced by')).to_have_count(1)
                    component_node.locator('.graph-relation').filter(has_text='Produced by').evaluate('(button) => button.click()')
                    producer_id = producers[component_key]['id']
                    expect(page.locator(f'.graph-node[data-record-id="{producer_id}"]')).to_have_count(2)
                    assert page.locator('.graph-connections path').count() >= 2
                    page.locator('#entity-select').select_option('ship_definitions.yml')
                    page.locator('.graph-node-fields').evaluate_all('(nodes) => nodes.forEach(node => node.scrollTop = 0)')
                    page.locator('#notifications').evaluate('(node) => node.replaceChildren()')
                    assert not errors, errors
                    page.screenshot(path=str(output / 'designer.png'), full_page=True)
                    print('PASS: create/refresh, draft retention, expanded editor, stale guard, batch export, expanded refresh, conflicts, restore, browser console')
                except BaseException:
                    page.screenshot(path=str(output / 'failure.png'), full_page=True)
                    print('BROWSER ERRORS:', errors)
                    print('BODY:', page.locator('body').inner_text()[:3500])
                    raise
                finally:
                    browser.close()
        finally:
            if os.name == 'nt':
                subprocess.run(['taskkill', '/PID', str(server.pid), '/T', '/F'], capture_output=True, check=False)
            else:
                server.terminate()
            server.wait(timeout=10)


if __name__ == '__main__':
    run()
