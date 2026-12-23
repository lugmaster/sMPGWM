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


def check_enemy_energy(page):
    page.locator('#entity-select').select_option('enemies.yml')
    node = page.get_by_role('article', name='enemies: alien_fighter', exact=True)
    prefix = ['Enemies', 0]
    records = page.request.get('/records?document=enemies.yml').json()
    fighter = next(record['value'] for record in records if record['key'] == 'alien_fighter')
    energy = {key: str(fighter[key]) for key in ('EnergyRegenerationPerSecond', 'EnergyStorage')}
    for key, value in energy.items():
        control = field(node, prefix + [key])
        expect(control).to_have_value(value)
        expect(control).to_be_editable()
        assert control.bounding_box()['y'] < node.locator('label[for$="/Weapon"]').bounding_box()['y']

    node.get_by_role('button', name='Expand editor').click()
    editor = page.locator('#editor-dialog')
    search = editor.get_by_role('searchbox', name='Filter fields')
    search.fill('turrets')
    expect(editor.get_by_role('combobox', name='Optional field')).to_have_value('Turrets')
    search.fill('energy')
    expect(editor.get_by_role('button', name='Add field')).to_have_count(0)
    expect(field(editor, prefix + ['Health'])).to_be_hidden()
    expect(field(editor, prefix + ['Weapon', 'EnergyPerShot'])).to_be_visible()
    for key in energy:
        control = field(editor, prefix + [key])
        expect(control).to_be_in_viewport()
        control.fill('-1')
        control.blur()
        expect(control).to_have_attribute('aria-invalid', 'true')
        expect(page.locator('#commit')).to_be_disabled()
        control.fill('0')
        expect(page.locator('#commit')).to_be_enabled()
        control.fill('12.5')
    editor.get_by_role('button', name='Done').click()
    expect(field(node, prefix + ['Health'])).to_be_visible()
    node.get_by_role('button', name='Create from this entry').click()
    create = page.locator('#create-form')
    for key in energy:
        expect(field(create, prefix + [key])).to_have_value('12.5')
    page.keyboard.press('Escape')
    for key, value in energy.items():
        field(node, prefix + [key]).fill(value)
    expect(page.locator('#draft-count')).to_have_text('0')

    page.locator('#create-open').click()
    for key in energy:
        expect(field(create, prefix + [key])).to_be_editable()
    expect(field(create, prefix + ['Weapon', 'ProjectileId'])).to_have_count(0)
    capacity = field(create, prefix + ['ShieldCapacity'])
    rates = ('ShieldRegenerationPerSecond', 'ShieldRecoveryPerSecond')
    for key in rates:
        expect(field(create, prefix + [key])).not_to_be_editable()
    capacity.fill('60')
    capacity.blur()
    for key in rates:
        expect(field(create, prefix + [key])).to_have_attribute('aria-invalid', 'true')
    for key in (*rates, 'EnergyPerShieldPoint', 'DownTime'):
        field(create, prefix + [key]).fill('2')
    for key in rates:
        expect(field(create, prefix + [key])).not_to_have_attribute('aria-invalid', 'true')
    capacity.fill('0')
    capacity.blur()
    for key in (*rates, 'EnergyPerShieldPoint', 'DownTime'):
        expect(field(create, prefix + [key])).to_have_value('0')
        expect(field(create, prefix + [key])).not_to_be_editable()
    page.keyboard.press('Escape')


def check_effect_forms(page):
    def effects():
        return {row['key']: row for row in page.request.get('/records?document=effect_definitions.yml').json()}

    def check_block(container, pointer, values):
        expect(field(container, pointer + ['Kind'])).to_have_value('ShieldBlock')
        for key, value in values.items():
            control = field(container, pointer + [key])
            expect(control).to_be_in_viewport(ratio=0.9)
            expect(control).to_be_editable()
            expect(control).to_have_value(str(value))

    page.locator('#entity-select').select_option('effect_definitions.yml')
    page.locator('#fit').click()
    records = effects()
    prefix = ['EffectDefinitions', 0]
    create = page.locator('#create-form')
    kind = field(create, prefix + ['Kind'])
    cloak = records['cloak']
    source = page.locator(f'.graph-node[data-record-id="{cloak["id"]}"]')
    drain = field(source, cloak['pointer'] + ['EnergyPerSec'])
    drain.fill('32.5')
    source.get_by_role('button', name='Create from this entry').click()
    expect(kind).to_have_value('Cloak')
    expect(field(create, prefix + ['EnergyPerSec'])).to_have_value('32.5')
    kind.select_option(label='Teleport')
    expect(field(create, prefix + ['Range'])).to_be_editable()
    expect(field(create, prefix + ['EnergyPerSec'])).to_have_count(0)
    page.keyboard.press('Escape')
    drain.fill(str(cloak['value']['EnergyPerSec']))
    expect(page.locator('#draft-count')).to_have_text('0')

    block = records['shieldBlock']
    node = page.locator(f'.graph-node[data-record-id="{block["id"]}"]')
    updated = {'EnergyPerSec': 30, 'Reduction': 0.8, 'AccelerationFactor': 0.6, 'RotationFactor': 0.4}
    check_block(node, block['pointer'], {key: block['value'][key] for key in updated})
    node.get_by_role('button', name='Expand editor').click()
    editor = page.locator('#editor-dialog')
    reduction = field(editor, block['pointer'] + ['Reduction'])
    reduction.fill('1.1')
    reduction.blur()
    expect(reduction).to_have_attribute('aria-invalid', 'true')
    expect(page.locator('#commit')).to_be_disabled()
    for key, value in updated.items():
        field(editor, block['pointer'] + [key]).fill(str(value))
    check_block(editor, block['pointer'], updated)
    editor.get_by_role('button', name='Done').click()
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    saved = effects()['shieldBlock']['value']
    assert saved == block['value'] | updated

    node.get_by_role('button', name='Create from this entry').click()
    check_block(create, prefix, updated)
    field(create, prefix + ['Id']).fill('testBlockClone')
    field(create, prefix + ['RotationFactor']).fill('0.2')
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    clone = effects()['testBlockClone']['value']
    assert clone == dict(saved, Id='testBlockClone', RotationFactor=0.2)
    page.locator('#refresh').click()
    expect(page.locator('#board-notice')).to_be_hidden()

    page.locator('#create-open').click()
    kind.select_option(label='DeployOrb')
    expect(field(create, prefix + ['Speed'])).to_be_editable()
    expect(field(create, prefix + ['BehaviourId'])).to_be_enabled()
    kind.select_option(label='RestoreResource')
    expect(field(create, prefix + ['Speed'])).to_have_count(0)
    expect(field(create, prefix + ['Amount', 'Value'])).to_be_editable()
    kind.select_option(label='ShieldBlock')
    expect(field(create, prefix + ['Amount', 'Value'])).to_have_count(0)
    defaults = {'EnergyPerSec': 25, 'Reduction': 0.7, 'AccelerationFactor': 0.5, 'RotationFactor': 0.5}
    check_block(create, prefix, defaults)
    identity = {'Id': 'testBlock', 'DisplayName': 'Test block', 'Description': 'Browser test'}
    for key, value in identity.items():
        field(create, prefix + [key]).fill(value)
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    assert effects()['testBlock']['value'] == dict(identity, Kind='ShieldBlock', **defaults)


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
    page.locator('#create-open').click()
    expect(page.locator('#create-errors')).to_contain_text('at most 2 entries')
    expect(page.locator('#create-submit')).to_be_disabled()
    page.keyboard.press('Escape')

    resources = page.request.get('/records?document=items/resources.yml').json()
    options = [f"{record['value']['DisplayName']} ({record['key']})" for record in resources]
    select.select_option('worlds/asteroids/asteroid_types.yml')
    plain = board.get_by_role('article', name='asteroid_types: Plain Asteroid', exact=True)
    expect(plain.locator('.schema-form')).to_have_attribute('data-valid', 'true')
    expect(plain.locator('.schema-null-value')).to_have_text('null')
    expect(field(plain, ['Types', 0, 'ResourceAmount', 'Min'])).not_to_be_editable()
    picker = field(board, ['Types', 1, 'ResourceItemId'])
    expect(picker.locator('option:enabled')).to_have_text(options)

    plain_id = field(plain, ['Types', 0, 'Id'])
    plain_id.fill('another_type')
    plain_id.blur()
    field(board, ['Types', 0, 'ResourceItemId']).select_option(label=options[0])
    expect(plain.locator('.schema-form')).to_have_attribute('data-valid', 'true')
    expect(page.locator('#commit')).to_be_disabled()
    page.locator('#drafts-open').click()
    expect(page.locator('.invalid-summary')).to_contain_text('Id: plain')
    page.keyboard.press('Escape')
    plain_id.fill('plain')
    plain_id.blur()
    expect(page.locator('#draft-count')).to_have_text('0')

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


def check_loadout_equipment(page):
    page.locator('#entity-select').select_option('loadouts/loadouts.yml')
    records = page.request.get('/designer/snapshot').json()['records']
    loadout = next(row for row in records if row['kind'] == 'loadouts' and row['key'] == 'development')
    equipment = loadout['value']['Equipment']
    indices = {entry['Slot']: index for index, entry in enumerate(equipment)}
    items = {row['key']: row['value'] for row in records if row['kind'] == 'items'}

    def label(item):
        return f"Tier {item['Tier']} · {item['DisplayName']} ({item['Id']})"

    def choices(category):
        matches = [item for item in items.values() if item['CategoryId'] == category]
        return [label(item) for item in sorted(matches, key=lambda item: (item['Tier'], item['DisplayName']))]

    node = page.locator(f'.graph-node[data-record-id="{loadout["id"]}"]')
    node.get_by_role('button', name='Expand editor').click()
    dialog = page.locator('#editor-dialog')
    prefix = loadout['pointer'] + ['Equipment']
    shield = prefix + [indices['shield_generator']]
    slot = field(dialog, shield + ['Slot'])
    picker = field(dialog, shield + ['ItemId'])
    original = label(items[equipment[indices['shield_generator']]['ItemId']])
    expect(slot.locator('option:checked')).to_contain_text('shield_generator')
    expect(picker.locator('option:enabled')).to_have_text(choices('shield_generator'))
    expect(picker.locator('option:checked')).to_have_text(original)

    slot.select_option(label=slot.locator('option:enabled', has_text='tool_1').text_content())
    expect(picker).to_have_value('')
    expect(page.locator('#commit')).to_be_disabled()
    lasers = choices('mining_lasers')
    expect(picker.locator('option:enabled')).to_have_text(lasers)
    picker.select_option(label=lasers[0])
    expect(picker.locator('option:checked')).to_have_text(lasers[0])
    engine = field(dialog, prefix + [indices['engine'], 'ItemId'])
    expect(engine.locator('option:checked')).to_have_text(label(items[equipment[indices['engine']]['ItemId']]))

    slot.select_option(label=slot.locator('option:enabled', has_text='shield_generator').text_content())
    picker.select_option(label=original)
    dialog.get_by_role('button', name='Done', exact=True).click()
    expect(page.locator('#draft-count')).to_have_text('0')

    page.locator('#create-open').click()
    create = page.locator('#create-form')
    group = create.locator('.schema-field').filter(has=page.locator('label[for$="/Equipment"]'))
    group.get_by_role('button', name='Add item', exact=True).click()
    row = ['Loadouts', 0, 'Equipment', 0]
    slot = field(create, row + ['Slot'])
    picker = field(create, row + ['ItemId'])
    expect(picker).to_be_disabled()
    expect(picker.locator('option:enabled')).to_have_count(0)
    slot.select_option(label=slot.locator('option:enabled', has_text='hightech_slot_1').text_content())
    picker.select_option(label=label(items['heavy_weapon_upgrade']))
    slot.select_option(label=slot.locator('option:enabled', has_text='hightech_slot_2').text_content())
    expect(picker.locator('option:checked')).to_have_text(label(items['heavy_weapon_upgrade']))
    page.keyboard.press('Escape')


def check_loadout_weapon_groups(page):
    def starter():
        records = page.request.get('/records?document=loadouts/loadouts.yml').json()
        return next(row for row in records if row['key'] == 'starter')

    loadout = starter()
    expected = loadout['value']
    index = len(expected['Equipment'])
    expected['Equipment'].append({'Slot': 'weapon_2', 'ItemId': 'laser_mk1'})
    expected['SecondaryWeapons'] = ['weapon_2']
    assert page.request.put(f'/records/{loadout["id"]}', data=expected).status == 200
    page.locator('#refresh').click()
    page.locator('#entity-select').select_option('loadouts/loadouts.yml')
    node = page.locator(f'.graph-node[data-record-id="{loadout["id"]}"]')
    node.get_by_role('button', name='Expand editor').click()
    dialog = page.locator('#editor-dialog')
    primary_second = dialog.get_by_role('group', name='PrimaryWeapons').get_by_role('checkbox').nth(1)
    expect(primary_second).to_be_disabled()
    picker = field(dialog, loadout['pointer'] + ['Equipment', index, 'ItemId'])
    picker.select_option(label=picker.locator('option', has_text='(vulcan_mk2)').text_content())
    primary_second.check()
    picker.select_option(label=picker.locator('option', has_text='(laser_mk1)').text_content())
    expect(primary_second).not_to_be_checked()
    expect(primary_second).to_be_disabled()
    row = dialog.locator(f'label[for$="/Equipment/{index}"]').locator('..')
    row.get_by_role('button', name='Remove', exact=True).click()

    def weapon_checkbox(name):
        group = dialog.get_by_role('group', name=name, exact=True)
        expect(group).to_contain_text('weapon_1')
        checkbox = group.get_by_role('checkbox')
        expect(checkbox).to_have_count(1)
        return checkbox

    primary = weapon_checkbox('PrimaryWeapons')
    secondary = weapon_checkbox('SecondaryWeapons')
    expect(primary).to_be_checked()
    expect(secondary).not_to_be_checked()
    secondary.click()
    expect(secondary).to_be_checked()
    expect(primary).to_be_checked()
    secondary.click()
    expect(secondary).not_to_be_checked()
    expect(primary).to_be_checked()
    dialog.get_by_role('button', name='Done', exact=True).click()
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    expected['Equipment'].pop(index)
    assert starter()['value'] == dict(expected, PrimaryWeapons=['weapon_1'], SecondaryWeapons=[])


def check_station_spawning_definition(page):
    page.locator('#entity-select').select_option('space_station_definitions.yml')
    page.locator('#fit').click()
    station = page.get_by_role('article', name='stations: Pirate Station T2', exact=True)
    station.get_by_role('button', name='Expand SpawningDefinitionId: pirate_t2').click()
    page.locator('#fit').click()
    definition = page.get_by_role('article', name='spawning_definitions: pirate_t2', exact=True)
    prefix = ['SpawningDefinitions', 1]
    frigate = prefix + ['Spawnings', 1]
    ship = field(definition, frigate + ['ShipId'])
    for index, label in enumerate(['Tier 1 · alien_fighter', 'Tier 2 · alien_frigate_t2', 'Tier 3 · alien_destroyer_t3']):
        expect(field(definition, prefix + ['Spawnings', index, 'ShipId']).locator('option:checked')).to_have_text(label)
    field(definition, prefix + ['MaxSpawned']).fill('0')
    expect(page.locator('#commit')).to_be_disabled()
    field(definition, prefix + ['MaxSpawned']).fill('5')
    definition.get_by_role('button', name='Expand editor').click()
    dialog = page.locator('#editor-dialog')
    upgraded = 'Tier 5 · alien_frigate_t5'
    field(dialog, frigate + ['ShipId']).select_option(label=upgraded)
    field(dialog, frigate + ['IntervalMs']).fill('45000')
    field(dialog, frigate + ['MaxSpawned']).fill('2')
    field(dialog, frigate + ['Count']).fill('2')
    dialog.get_by_role('button', name='Done', exact=True).click()
    expect(ship.locator('option:checked')).to_have_text(upgraded)
    expect(page.locator('#draft-count')).to_have_text('1')
    page.reload()
    expect(ship.locator('option:checked')).to_have_text(upgraded)
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    records = page.request.get('/records?document=spawning_definition.yml').json()
    saved = next(record['value'] for record in records if record['key'] == 'pirate_t2')
    assert saved['MaxSpawned'] == 5
    entry = saved['Spawnings'][1]
    assert entry['ShipId'] == 'alien_frigate_t5' and entry['IntervalMs'] == 45000
    assert entry['MaxSpawned'] == entry['Count'] == 2


def check_station_creation(page):
    page.locator('#entity-select').select_option('spawning_definition.yml')
    page.locator('#fit').click()
    definition = page.get_by_role('article', name='spawning_definitions: pirate_t1', exact=True)
    definition.get_by_role('button', name='Create from this entry').click()
    create = page.locator('#create-form')
    prefix = ['SpawningDefinitions', 0]
    field(create, prefix + ['Id']).fill('pirate_test')
    field(create, prefix + ['Spawnings', 0, 'ShipId']).select_option(label='Tier 4 · alien_fighter_t4')
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    page.locator('#refresh').click()
    expect(page.get_by_role('article', name='spawning_definitions: pirate_test', exact=True)).to_be_visible()

    page.locator('#entity-select').select_option('space_station_definitions.yml')
    page.locator('#fit').click()
    station = page.get_by_role('article', name='stations: Pirate Station T2', exact=True)
    prefix = ['SpaceStations', 0]
    picker = field(create, prefix + ['SpawningDefinitionId'])
    page.locator('#create-open').click()
    expect(picker).to_have_count(0)
    create.get_by_role('combobox', name='Optional field', exact=True).select_option('SpawningDefinitionId')
    create.get_by_role('button', name='Add field', exact=True).click()
    picker.select_option(label='pirate_test')
    page.keyboard.press('Escape')
    expect(page.locator('#draft-count')).to_have_text('0')

    station.get_by_role('button', name='Create from this entry').click()
    field(create, prefix + ['Id']).fill('pirate_station_test')
    expect(picker.locator('option:checked')).to_have_text('pirate_t2')
    picker.select_option(label='pirate_test')
    expect(page.locator('#create-submit')).to_be_enabled()
    page.route('**/records', lambda route: route.fulfill(status=422, json={'detail': 'Station rejected'}), times=1)
    page.locator('#create-submit').click()
    expect(page.locator('#create-errors')).to_have_text('Station rejected')
    expect(picker.locator('option:checked')).to_have_text('pirate_test')
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    expect(page.locator('#draft-count')).to_have_text('0')
    page.locator('#refresh').click()
    copy = page.locator('.graph-node').filter(has=page.locator('.graph-node-identity', has_text='pirate_station_test'))
    expect(copy.get_by_role('button', name='Expand SpawningDefinitionId: pirate_test')).to_be_visible()
    stations = page.request.get('/records?document=space_station_definitions.yml').json()
    saved = next(record['value'] for record in stations if record['key'] == 'pirate_station_test')
    assert saved['SpawningDefinitionId'] == 'pirate_test'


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
    archetype = launcher.locator('select[data-path$=\'"Archetype"]\']')
    archetype.select_option(label='Plasma')
    expect(cards).to_have_count(1)
    subtype.select_option('Plasma')
    expect(cards).to_have_count(2)
    archetype.select_option(label='RocketLauncher')
    expect(cards).to_have_count(1)
    for category_id, count in (('drone', 6), ('kit', 5)):
        select.select_option(f'items/{category_id}.yml')
        expect(tier).to_be_hidden()
        expect(subtype).to_be_hidden()
        expect(cards).to_have_count(count)
        category = field(cards.first, ['Items', 0, 'CategoryId'])
        expect(category).to_have_value(category_id)
        expect(category).not_to_be_editable()
        page.locator('#create-open').click()
        create = page.locator('#create-form')
        expect(field(create, ['Items', 0, 'CategoryId'])).to_have_value(category_id)
        expect(create.locator('label[for$="/Targets"]')).to_have_count(1 if category_id == 'drone' else 0)
        page.keyboard.press('Escape')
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


def check_engine_forms(page):
    page.locator('#entity-select').select_option('items/engine.yml')
    engine = page.get_by_role('article', name='items: Ion Thruster', exact=True)
    pointer = ['Items', 0, 'AfterBurnerEnergyConsumption']
    records = page.request.get('/records?document=items/engine.yml').json()
    cost_before = str(next(record['value'][pointer[-1]] for record in records if record['key'] == 'ion_thruster'))
    expect(field(engine, pointer)).to_have_value(cost_before)
    engine.get_by_role('button', name='Expand editor').click()
    editor = page.locator('#editor-dialog')
    field(editor, pointer).fill('7.5')
    editor.get_by_role('button', name='Done', exact=True).click()
    expect(field(engine, pointer)).to_have_value('7.5')
    expect(page.locator('#commit')).to_be_enabled()

    create = page.locator('#create-form')
    engine.get_by_role('button', name='Create from this entry').click()
    expect(field(create, pointer)).to_have_value('7.5')
    field(create, ['Items', 0, 'Id']).fill('test_engine')
    expect(page.locator('#create-submit')).to_be_enabled()
    page.keyboard.press('Escape')
    field(engine, pointer).fill(cost_before)
    expect(page.locator('#draft-count')).to_have_text('0')

    page.locator('#create-open').click()
    cost = field(create, pointer)
    expect(cost).to_have_value('0')
    cost.fill('-1')
    cost.blur()
    expect(cost).to_have_attribute('aria-invalid', 'true')
    cost.fill('8')
    expect(cost).not_to_have_attribute('aria-invalid', 'true')
    page.keyboard.press('Escape')
    return cost_before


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


def check_stat_browser(page, afterburner_cost):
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
    expect(dialog.get_by_role('cell', name='Steel Alloy Hull (Medium)', exact=True)).to_be_visible()
    boost = dialog.get_by_role('row').filter(has_text='Extra afterburner consumption')
    expect(boost.locator('td').last).to_have_text(f'{afterburner_cost}/s')
    recovery = dialog.get_by_role('row').filter(has_text='Shield recovery').filter(has=page.locator('summary'))
    expect(recovery.locator('td').last).to_have_text('10/s')
    dialog.locator('summary').filter(has_text='Passive consumption').click()
    expect(dialog.locator('details[open]')).to_contain_text('Radar Scanner')
    dialog.get_by_role('button', name='Total').click()
    expect(dialog.locator('th[aria-sort="ascending"]')).to_have_text('Total')
    page.keyboard.press('Escape')
    expect(page.locator('#draft-count')).to_have_text('1')


def check_pickup_sprites(page):
    page.goto('/')
    select = page.locator('#entity-select')
    categories = 'items/item_category_definitions.yml'
    presentations = 'item_drop_presentations.yml'
    crate = 'res://assets/world/item_drops/crate_drop.png'
    soil = 'res://assets/world/item_drops/soil_drop.png'
    loose = 'user://item_drops/designer/powder.png'

    select.select_option(presentations)
    page.locator('#create-open').click()
    expect(page.locator(f'#create-entity option[value="{categories}"]')).to_have_count(0)
    create = page.locator('#create-form')
    prefix = ['ItemDropPresentations', 0]
    field(create, prefix + ['Id']).fill('test_powder')
    sprite = field(create, prefix + ['TexturePath'])
    sprite.select_option(soil)
    expect(create.locator('canvas.drop-preview')).to_have_attribute('title', soil)
    upload = page.request.get('/designer/drop-texture', params={'path': soil}).body()
    create.locator('input[type=file]').set_input_files(dict(name='powder.png', mimeType='image/png', buffer=upload))
    expect(sprite).to_have_value(loose)
    create.get_by_role('button', name='Add field').click()
    field(create, prefix + ['Tint', 0]).fill('1')
    page.wait_for_function("""() => {
        const canvas = document.querySelector('#create-form canvas.drop-preview');
        const pixels = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
        return pixels.some((channel, i) => i % 4 === 0 && channel > 0 && pixels[i + 1] === 0);
    }""")
    create.get_by_role('button', name='Remove').click()
    expect(create.locator('.drop-tint')).to_have_count(0)
    page.locator('#create-submit').click()
    expect(page.locator('#create-dialog')).not_to_be_visible()
    page.locator('#refresh').click()

    select.select_option(categories)
    page.locator('#fit').click()
    material = page.get_by_role('article', name='categories: Materials', exact=True)
    product = page.get_by_role('article', name='categories: Products', exact=True)
    expect(page.locator('#create-open')).to_be_disabled()
    expect(material.get_by_role('button', name='Create from this entry')).to_have_count(0)
    expect(material.locator('input[id$="/Id"]')).not_to_be_editable()
    expect(material.get_by_label('DisplayName')).to_be_editable()
    material.locator('.drop-choice select').select_option(label='test_powder')
    expect(material.locator('canvas.drop-preview')).to_have_attribute('title', loose)
    expect(product.locator('canvas.drop-preview')).to_have_attribute('title', crate)
    resources = page.get_by_role('article', name='categories: Resources', exact=True)
    resources.get_by_role('button', name='Expand editor').press('Enter')
    editor = page.locator('#editor-dialog')
    editor.get_by_role('button', name='Add item').click()
    editor.locator('input[id$="/Id"]').last.fill('powder')
    for index in (0, -1):
        editor.locator('.drop-choice select').nth(index).select_option(label='test_powder')
        expect(editor.locator('canvas.drop-preview').nth(index)).to_have_attribute('title', loose)
    editor.get_by_role('button', name='Done').click()
    page.locator('#commit').click()
    expect(page.locator('#draft-count')).to_have_text('0')
    page.reload()
    expect(material.locator('canvas.drop-preview')).to_have_attribute('title', loose)
    saved = page.request.get('/document?path=' + categories).json()['Categories']
    resource = next(row for row in saved if row['Id'] == 'resource')
    assert resource['Subcategories'][0]['DropPresentationId'] == 'test_powder'
    assert resource['Subcategories'][-1] == dict(Id='powder', DropPresentationId='test_powder')

    select.select_option('items/resources.yml')
    page.locator('#create-open').click()
    expect(field(create, ['Items', 0, 'CategoryId'])).to_have_value('resource')
    subcategory = field(create, ['Items', 0, 'SubcategoryId'])
    expect(subcategory.locator('option:enabled')).to_have_text([row['Id'] for row in resource['Subcategories']])
    subcategory.select_option(label='powder')
    expect(create.locator('canvas.drop-preview')).to_have_attribute('title', loose)
    page.keyboard.press('Escape')


def check_draft_workflow(page):
    page.goto('/')
    expect(page.locator('#entity-select')).to_be_enabled()
    page.evaluate(Path(__file__).with_name('check_entity_forms.js').read_text(encoding='utf-8'))
    check_enemy_energy(page)
    afterburner_cost = check_engine_forms(page)
    page.locator('#entity-select').select_option('ship_definitions.yml')
    assert page.request.post('/exports', data={}).status == 201
    page.locator('#refresh').click()
    expect(page.locator('#version-label')).to_contain_text('v6.1')
    snapshot = page.request.get('/designer/snapshot').json()
    ship_count = sum(record['kind'] == 'ships' for record in snapshot['records'])
    expect(page.locator('.graph-node')).to_have_count(ship_count)
    fighter = next(record for record in snapshot['records'] if record['kind'] == 'ships' and record['key'] == 'fighter')
    fighter_node = page.locator(f'.graph-node[data-record-id="{fighter["id"]}"]')
    health = field(fighter_node, ['Ships', 0, 'Health'])
    health.fill('200')
    expect(page.locator('#draft-count')).to_have_text('1')
    check_stat_browser(page, afterburner_cost)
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
    expect(page.locator('#version-label')).to_contain_text('v6.2')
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
    expect(page.locator('#version-label')).to_contain_text('v6.3')

    page.locator('#restore-open').click()
    page.locator('#restore-version').select_option('game_data_v6.1')
    page.locator('#restore-confirm').check()
    page.locator('#restore-submit').click()
    expect(page.locator('#restore-dialog')).not_to_be_visible()
    expect(page.locator('#board-notice')).to_contain_text('Stale data found')
    page.locator('#refresh').click()
    expect(page.locator('.graph-node')).to_have_count(ship_count)
    expect(health).to_have_value('150')
    exports = page.request.get('/exports').json()
    assert [item['version'] for item in exports] == ['6.1', '6.2', '6.3']
    check_expanded_editor(page)
    check_stacking_policy(page)
    check_world_forms(page)
    check_loadout_equipment(page)
    check_station_spawning_definition(page)
    check_station_creation(page)
    check_entry_filters(page)
    check_hull_creation(page)
    page.locator('#refresh').click()
    expect(page.locator('#board-notice')).to_be_hidden()
    check_loadout_weapon_groups(page)
    check_effect_forms(page)
    check_pickup_sprites(page)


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
