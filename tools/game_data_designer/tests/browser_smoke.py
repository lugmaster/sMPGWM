"""Exercise the local frontend against an isolated database, never the live workspace."""

import json
from pathlib import Path
import tempfile
import threading

from playwright.sync_api import expect, sync_playwright
import uvicorn

from tools.game_data_designer.app import create_app
from tools.game_data_designer.tests.database import SEED


def field(container, pointer):
    return container.locator("[data-path='" + json.dumps(pointer, separators=(',', ':')) + "']")


def check_stacking_policy(page):
    page.locator('#entity-select').select_option('ability_definitions.yml')
    board = page.locator('#board')
    records = page.request.get('/records?document=ability_definitions.yml').json()
    infection = next(record for record in records if record['key'] == 'infection')
    pointer = infection['pointer'] + ['StackingPolicy']
    mode = field(board, pointer + ['Mode'])
    limit = field(board, pointer + ['MaxStacks'])
    add_limit = mode.locator('xpath=ancestor::div[@class="schema-object"][1]').get_by_role('button', name='Add field')
    expect(limit).to_have_value('5')
    limit.fill('65')
    expect(page.locator('#commit')).to_be_disabled()
    for label in ('RefreshDuration', 'Discard'):
        mode.select_option(label=label)
        expect(limit).to_have_count(0)
        expect(add_limit).to_have_count(0)
        expect(page.locator('#commit')).to_be_enabled()
    mode.select_option(label='IndependentStacks')
    add_limit.click()
    expect(limit).to_have_value('64')
    limit.fill('5')
    expect(page.locator('#draft-count')).to_have_text('0')


def check_world_forms(page):
    select = page.locator('#entity-select')
    board = page.locator('#board')
    select.select_option('worlds/asteroids/asteroid_fields.yml')
    layers = field(board, ['Generation', 'Layers'])
    original = layers.input_value()
    layers.fill('3')
    expect(page.locator('#commit')).to_be_disabled()
    layers.fill('1' if original == '2' else '2')
    expect(page.locator('#commit')).to_be_enabled()
    layers.fill(original)
    expect(page.locator('#draft-count')).to_have_text('0')

    resources = page.request.get('/records?document=items/resources.yml').json()
    options = [f"{record['value']['DisplayName']} ({record['key']})" for record in resources]
    select.select_option('worlds/asteroids/asteroid_types.yml')
    plain = board.get_by_role('article', name='asteroid_types: Plain Asteroid', exact=True)
    expect(plain.locator('.schema-form')).to_have_attribute('data-valid', 'true')
    expect(plain.locator('.schema-null-value')).to_have_text('null')
    expect(field(plain, ['Types', 0, 'ResourceAmount', 'Min'])).not_to_be_editable()
    picker = field(board, ['Types', 1, 'ResourceItemId'])
    expect(picker.locator('option:enabled')).to_have_text(options)

    plain.get_by_role('button', name='Create from this entry').click()
    create = page.locator('#create-form')
    identifier = field(create, ['Types', 0, 'Id'])
    identifier.fill('custom_ore')
    identifier.blur()
    field(create, ['Types', 0, 'ResourceItemId']).select_option(label=options[0])
    expect(page.locator('#create-submit')).to_be_enabled()
    identifier.fill('plain')
    identifier.blur()
    expect(create.locator('.schema-null-value')).to_have_text('null')
    expect(create.locator('.schema-form')).to_have_attribute('data-valid', 'true')
    page.keyboard.press('Escape')

    select.select_option('worlds/celestial_resources.yml')
    picker = field(board, ['Celestials', 0, 'Resources', 0])
    expect(picker.locator('option:enabled')).to_have_text(options)


def check_expanded_editor(page):
    page.locator('#entity-select').select_option('enemies.yml')
    page.locator('#zoom-out').click()
    node = page.get_by_role('article', name='enemies: alien_fighter', exact=True)
    expect(field(node, ['Enemies', 0, 'Tier'])).to_have_value('1')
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
    weapon = pointer[:-1]
    delivery = field(dialog, weapon + ['DeliveryType'])
    projectile = field(dialog, weapon + ['ProjectileId'])
    delivery.select_option(label='Projectile')
    projectile.select_option(label='Standard Rocket (standard_rocket)')
    expect(weapon_range).to_have_value(original)
    delivery.select_option(label='HitScan')
    expect(projectile).to_have_count(0)
    supply = field(dialog, weapon + ['SupplyMode'])
    capacity = field(dialog, weapon + ['AmmoCapacity'])
    supply.select_option(label='Ammunition')
    expect(capacity).to_be_visible()
    capacity.fill('0')
    capacity.blur()
    expect(page.locator('#commit')).to_be_disabled()
    supply.select_option(label='Energy')
    expect(capacity).to_have_count(0)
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


def check_station_spawner_tiers(page):
    page.locator('#entity-select').select_option('space_station_definitions.yml')
    page.locator('#fit').click()
    station = page.get_by_role('article', name='stations: Pirate Station T2', exact=True)
    station.locator('.graph-relation').filter(has_text='pirate_frigates').click()
    page.locator('#fit').click()
    spawner = page.get_by_role('article', name='agent_spawners: pirate_frigates', exact=True)
    radius = field(spawner, ['AgentSpawners', 1, 'Radius'])
    ship = field(spawner, ['AgentSpawners', 1, 'ShipId'])
    radius.fill('125')
    ship.select_option(label='Tier 4 · alien_frigate_t4')
    frigate = station.get_by_role('combobox', name='Spawned ship and tier').nth(1)
    expect(frigate.locator('option:checked')).to_have_text('Tier 4 · alien_frigate_t4')
    ship.select_option(label='Tier 2 · alien_frigate_t2')

    station.get_by_role('button', name='Expand editor').click()
    dialog = page.locator('#editor-dialog')
    tiers = dialog.get_by_role('combobox', name='Spawned ship and tier')
    expect(tiers.locator('option:checked')).to_have_text([
        'Tier 1 · alien_fighter', 'Tier 2 · alien_frigate_t2', 'Tier 3 · alien_destroyer_t3',
    ])
    upgraded = 'Tier 5 · alien_frigate_t5'
    tiers.nth(1).select_option(label=upgraded)
    dialog.get_by_role('button', name='Done', exact=True).click()
    expect(ship.locator('option:checked')).to_have_text(upgraded)
    expect(radius).to_have_value('125')
    expect(page.locator('#draft-count')).to_have_text('1')
    page.reload()
    expect(frigate.locator('option:checked')).to_have_text(upgraded)
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    records = page.request.get('/records?document=agent_spawners.yml').json()
    saved = next(record['value'] for record in records if record['key'] == 'pirate_frigates')
    assert saved['ShipId'] == 'alien_frigate_t5' and saved['Radius'] == 125


def check_station_creation(page):
    page.locator('#entity-select').select_option('space_station_definitions.yml')
    page.locator('#fit').click()
    station = page.get_by_role('article', name='stations: Pirate Station T2', exact=True)
    create = page.locator('#create-form')
    prefix = ['SpaceStations', 0]
    fighters = create.get_by_role('combobox', name='Spawned ship and tier for pirate_fighters')
    upgraded = 'Tier 4 · alien_fighter_t4'

    page.locator('#create-open').click()
    create.get_by_role('combobox', name='Optional field', exact=True).select_option('SpawnerIds')
    create.get_by_role('button', name='Add field', exact=True).click()
    spawners = create.locator('.schema-field').filter(has=page.locator('label', has_text='SpawnerIds'))
    spawners.get_by_role('button', name='Add item', exact=True).click()
    field(create, prefix + ['SpawnerIds', 0]).select_option(label='pirate_fighters')
    fighters.select_option(label=upgraded)
    page.keyboard.press('Escape')
    expect(page.locator('#draft-count')).to_have_text('0')

    station.get_by_role('button', name='Create from this entry').click()
    field(create, prefix + ['Id']).fill('pirate_station_test')
    expect(fighters.locator('option:checked')).to_have_text('Tier 1 · alien_fighter')
    fighters.select_option(label='Tier 3 · alien_fighter_t3')
    create.get_by_role('combobox', name='Spawned ship and tier for pirate_destroyers').select_option(label='Tier 5 · alien_destroyer_t5')
    field(create, prefix + ['SpawnerIds', 2]).locator('..').get_by_role('button', name='Remove').click()
    spawners.get_by_role('button', name='Add item', exact=True).click()
    field(create, prefix + ['SpawnerIds', 2]).select_option(label='pirate_fighters')
    expect(fighters.locator('option:checked')).to_have_text(['Tier 3 · alien_fighter_t3'] * 2)
    fighters.last.select_option(label=upgraded)
    expect(fighters.locator('option:checked')).to_have_text([upgraded] * 2)
    expect(page.locator('#create-submit')).to_be_enabled()
    page.route('**/records', lambda route: route.fulfill(status=422, json={'detail': 'Station rejected'}), times=1)
    page.locator('#create-submit').click()
    expect(page.locator('#create-errors')).to_have_text('Station rejected')
    expect(fighters.locator('option:checked')).to_have_text([upgraded] * 2)
    expect(page.locator('#draft-count')).to_have_text('0')
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    expect(page.locator('#draft-count')).to_have_text('1')
    page.locator('#refresh').click()
    copy = page.locator('.graph-node').filter(has=page.locator('.graph-node-identity', has_text='pirate_station_test'))
    expect(copy.get_by_role('combobox', name='Spawned ship and tier')).to_have_count(3)
    repeated = copy.get_by_role('combobox', name='Spawned ship and tier for pirate_fighters')
    expect(repeated.locator('option:checked')).to_have_text([upgraded] * 2)
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    records = page.request.get('/records?document=agent_spawners.yml').json()
    ships = {record['key']: record['value']['ShipId'] for record in records}
    assert ships['pirate_fighters'] == 'alien_fighter_t4'
    assert ships['pirate_destroyers'] == 'alien_destroyer_t3'
    stations = page.request.get('/records?document=space_station_definitions.yml').json()
    saved = next(record['value'] for record in stations if record['key'] == 'pirate_station_test')
    assert saved['SpawnerIds'] == ['pirate_fighters', 'pirate_frigates', 'pirate_fighters']


def check_entry_filters(page):
    select = page.locator('#entity-select')
    tier = page.locator('#tier-filter')
    subtype = page.locator('#subtype-filter')
    cards = page.locator('.graph-node')
    select.select_option('items/hull.yml')
    tier.select_option('1')
    subtype.select_option('light_hull')
    expect(page.locator('#entry-count')).to_have_text('1 of 15 entries')
    expect(cards.locator('.graph-node-title')).to_have_text(['Aluminum Hull'])
    armor = field(cards, ['Items', 0, 'Armor'])
    original = armor.input_value()
    armor.fill('17')

    select.select_option('items/medium_weapon.yml')
    subtype.select_option('RocketLauncher')
    expect(cards).to_have_count(10)
    tier.select_option('3')
    expect(cards).to_have_count(2)
    launcher = page.get_by_role('article', name='items: Rocket Launcher Mk3', exact=True)
    archetype = launcher.locator('input[data-path$=\'"Archetype"]\']')
    archetype.fill('Test')
    expect(archetype).to_be_focused()
    archetype.blur()
    expect(cards).to_have_count(1)
    subtype.select_option('Test')
    archetype.fill('RocketLauncher')
    archetype.blur()
    expect(subtype).to_have_value('')
    select.select_option('items/consumable.yml')
    expect(tier).to_be_hidden()
    subtype.select_option('kit')
    expect(cards).to_have_count(5)
    select.select_option('enemies.yml')
    expect(subtype).to_be_hidden()
    tier.select_option('4')
    expect(cards).to_have_count(3)
    select.select_option('items/materials.yml')
    expect(tier).to_be_hidden()
    expect(subtype).to_be_hidden()

    select.select_option('items/hull.yml')
    expect(tier).to_have_value('1')
    expect(subtype).to_have_value('light_hull')
    expect(armor).to_have_value('17')
    armor.fill(original)
    cards.get_by_role('button', name='Expand editor').click()
    editor = page.locator('#editor-dialog')
    category = field(editor, ['Items', 0, 'CategoryId'])
    category.select_option(label='Heavy Hulls (heavy_hull)')
    expect(category).to_be_visible()
    category.select_option(label='Light Hulls (light_hull)')
    editor.get_by_role('button', name='Done').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    page.locator('#clear-filters').click()
    expect(tier).to_have_value('')
    expect(subtype).to_have_value('')
    expect(cards).to_have_count(15)


def check_hull_creation(page):
    page.locator('#entity-select').select_option('items/hull.yml')
    page.locator('#create-open').click()
    create = page.locator('#create-form')
    prefix = ['Items', 0]
    category = field(create, prefix + ['CategoryId'])
    choices = ['Light Hulls (light_hull)', 'Medium Hulls (medium_hull)', 'Heavy Hulls (heavy_hull)']
    expect(category.locator('option:enabled')).to_have_text(choices)
    expect(category.locator('option:checked')).to_have_text(choices[0])
    category.select_option(label=choices[1])
    for key, value in [('Id', 'test_alloy'), ('DisplayName', 'Test Alloy'), ('Description', 'Browser test'),
                       ('Armor', '13'), ('Mass', '23')]:
        field(create, prefix + [key]).fill(value)
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    page.locator('#refresh').click()
    source = page.get_by_role('article', name='items: Test Alloy', exact=True)
    expect(source).to_be_visible()
    page.locator('#fit').click()
    source.get_by_role('button', name='Create from this entry').click()
    expect(category.locator('option:checked')).to_have_text(choices[1])
    expect(field(create, prefix + ['Armor'])).to_have_value('13')
    field(create, prefix + ['Id']).fill('test_heavy')
    category.select_option(label=choices[2])
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    hulls = page.request.get('/records?document=items/hull.yml').json()
    by_id = {record['key']: record['value'] for record in hulls}
    assert by_id['test_alloy']['CategoryId'] == 'medium_hull'
    assert by_id['test_heavy'] == dict(by_id['test_alloy'], Id='test_heavy', CategoryId='heavy_hull')


def check_stat_browser(page):
    page.locator('#stats-open').click()
    dialog = page.locator('#stats-dialog')
    dialog.locator('#stats-ship').select_option('fighter')
    dialog.locator('#stats-loadout').select_option('starter')
    expect(dialog.get_by_role('cell', name='Steel Hull (Heavy)', exact=True)).to_be_visible()
    health = dialog.get_by_role('row').filter(has_text='Health capacity').locator('td').last
    expect(health).to_have_text('200')
    dialog.locator('#stats-drafts').uncheck()
    expect(health).to_have_text('150')
    dialog.locator('#stats-drafts').check()
    dialog.locator('#stats-loadout').select_option('development')
    expect(dialog.get_by_role('cell', name='Titanium Hull (Heavy)', exact=True)).to_be_visible()
    dialog.locator('summary').filter(has_text='Passive consumption').click()
    expect(dialog.locator('details[open]')).to_contain_text('Radar Scanner')
    dialog.get_by_role('button', name='Total').click()
    expect(dialog.locator('th[aria-sort="ascending"]')).to_have_text('Total')
    page.keyboard.press('Escape')
    expect(page.locator('#draft-count')).to_have_text('1')


def check_draft_workflow(page):
    page.goto('/')
    expect(page.locator('#entity-select')).to_be_enabled()
    assert page.request.post('/exports', data={}).status == 201
    page.locator('#refresh').click()
    expect(page.locator('#version-label')).to_contain_text('v5.1')
    snapshot = page.request.get('/designer/snapshot').json()
    ship_count = sum(record['kind'] == 'ships' for record in snapshot['records'])
    expect(page.locator('.graph-node')).to_have_count(ship_count)
    fighter = next(record for record in snapshot['records'] if record['kind'] == 'ships' and record['key'] == 'fighter')
    fighter_node = page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]')
    health = field(fighter_node, ['Ships', 0, 'Health'])
    health.fill('200')
    expect(page.locator('#draft-count')).to_have_text('1')
    check_stat_browser(page)
    expect(page.locator('#commit')).to_be_enabled()
    page.reload()
    expect(page.locator('#draft-count')).to_have_text('1')
    expect(health).to_have_value('200')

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
    expect(page.locator('.graph-node')).to_have_count(ship_count)
    page.locator('#refresh').click()
    expect(page.locator('.graph-node')).to_have_count(ship_count + 1)
    expect(page.locator('#draft-count')).to_have_text('1')
    page.locator('#commit').click()
    expect(page.locator('#version-label')).to_contain_text('v5.2')
    expect(page.locator('#draft-count')).to_have_text('0')

    page.locator('#entity-select').select_option('crafting/crafting_recipe_definitions.yml')
    split = next(record for record in snapshot['records'] if record['key'] == 'water_electrolysis_recipe')
    source = page.locator(f'.graph-node[data-record-id="{split["id"]}"]')
    source.get_by_role('button', name='Create from this entry').press('Enter')
    prefix = ['CraftingRecipeDefinitions', 0]
    for path, name in [(['RequiredComponents', 0], 'Water'), (['Output'], 'Hydrogen'), (['AdditionalOutputs', 0], 'Oxygen')]:
        expect(field(create, prefix + path + ['ItemId']).locator('option:checked')).to_contain_text(name)
        expect(field(create, prefix + path + ['Quantity'])).to_have_value('1')
    page.get_by_role('button', name='Close create form').click()
    roots = page.locator('.graph-node').count()
    first = page.locator('.graph-node').first
    relation_select = field(first, ['CraftingRecipeDefinitions', 0, 'RequiredComponents', 0, 'ItemId'])
    resource = next(record for record in snapshot['records'] if record['document'] == 'items/resources.yml')
    resource_value = dict(resource['value'], Id='browser_new_resource', DisplayName='Browser new resource')
    assert page.request.post('/records', data={'document': 'items/resources.yml', 'value': resource_value}).status == 201
    assert relation_select.locator('option', has_text='Browser new resource').count() == 0
    first.locator('.graph-relation').filter(has_text='RequiredComponents').first.click()
    expect(page.locator('.graph-node')).to_have_count(roots + 1)
    expanded = page.locator('.graph-relation[aria-expanded=true]')
    expanded_before = expanded.count()
    page.locator('#refresh').click()
    expect(page.locator('.graph-node')).to_have_count(roots + 1)
    expect(expanded).to_have_count(expanded_before)
    expect(relation_select.locator('option', has_text='Browser new resource')).to_have_count(1)
    page.locator('#fit').click()

    page.locator('#entity-select').select_option('ship_definitions.yml')
    health.fill('210')
    saved = page.request.get('/records?document=ship_definitions.yml').json()
    current = next(record for record in saved if record['id'] == fighter['id'])
    current['value']['Health'] = 220
    assert page.request.put(f'/records/{fighter["id"]}', data=current['value']).status == 200
    page.locator('#commit').click()
    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
    expect(page.locator('#draft-count')).to_have_text('1')
    page.locator('#refresh').click()
    expect(page.locator('#board-notice')).to_contain_text('conflict')
    page.locator('#drafts-open').click()
    expect(page.locator('.draft-comparison')).to_have_count(1)
    page.get_by_role('button', name='Keep my draft', exact=True).click()
    page.get_by_role('button', name='Commit all drafts', exact=True).click()
    expect(page.locator('#version-label')).to_contain_text('v5.3')

    page.locator('#restore-open').click()
    page.locator('#restore-version').select_option('game_data_v5.1')
    page.locator('#restore-confirm').check()
    page.locator('#restore-submit').click()
    expect(page.locator('#restore-dialog')).not_to_be_visible()
    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
    page.locator('#refresh').click()
    expect(page.locator('.graph-node')).to_have_count(ship_count)
    expect(health).to_have_value('150')
    exports = page.request.get('/exports').json()
    assert [item['version'] for item in exports] == ['5.1', '5.2', '5.3']
    check_expanded_editor(page)
    check_stacking_policy(page)
    check_world_forms(page)
    check_station_spawner_tiers(page)
    check_station_creation(page)
    check_entry_filters(page)
    check_hull_creation(page)


def run():
    with tempfile.TemporaryDirectory() as temporary, sync_playwright() as playwright:
        root = Path(temporary)
        app = create_app(root / 'designer.sqlite3', SEED, root / 'exports')
        config = uvicorn.Config(app, host='127.0.0.1', port=0, log_level='warning')
        server = uvicorn.Server(config)
        with config.bind_socket() as listener:
            listener.listen()
            worker = threading.Thread(target=server.run, kwargs={'sockets': [listener]})
            worker.start()
            try:
                browser = playwright.chromium.launch()
                page = browser.new_page(base_url=f'http://127.0.0.1:{listener.getsockname()[1]}',
                                        viewport={'width': 1600, 'height': 1000})
                errors = []
                page.on('pageerror', lambda error: errors.append(str(error)))
                check_draft_workflow(page)
                assert not errors, errors
                browser.close()
            finally:
                server.should_exit = True
                worker.join()


if __name__ == '__main__':
    run()
