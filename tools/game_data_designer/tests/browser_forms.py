"""Check schema forms in Chromium against a temporary authoring database."""

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
from urllib.request import urlopen

from playwright.sync_api import expect, sync_playwright


def field(page, pointer):
    return page.locator("#form-fixture [data-path='" + json.dumps(pointer, separators=(',', ':')) + "']")


def run():
    with tempfile.TemporaryDirectory() as temporary:
        environment = dict(os.environ, DESIGNER_DATABASE=temporary + '/designer.sqlite3', DESIGNER_EXPORTS=temporary + '/exports')
        server = subprocess.Popen([sys.executable, '-m', 'uvicorn', 'tools.game_data_designer.app:create_app', '--factory',
                                   '--host', '127.0.0.1', '--port', '8768'], env=environment,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        try:
            for attempt in range(100):
                try:
                    with urlopen('http://127.0.0.1:8768/health') as response:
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
                page = browser.new_page(viewport={'width': 1400, 'height': 1000})
                errors = []
                page.on('pageerror', lambda error: errors.append(str(error)))
                try:
                    page.goto('http://127.0.0.1:8768/')
                    expect(page.locator('#entity-select')).to_be_enabled()
                    page.evaluate("""async () => {
                        window.forms = await import('/static/forms.js');
                        window.snapshot = await (await fetch('/designer/snapshot')).json();
                        const fixture = document.createElement('div');
                        fixture.id = 'form-fixture';
                        Object.assign(fixture.style, {position:'fixed',inset:'0',zIndex:'9999',overflow:'auto',padding:'30px',background:'#111923'});
                        document.body.append(fixture);
                        window.renderFixture = options => {
                            window.fixtureForm?.destroy();
                            window.fixtureForm = forms.createForm(fixture, options);
                        };
                    }""")
                    result = page.evaluate("""() => {
                        let recordCount = 0;
                        let leafCount = 0;
                        const failures = [];
                        for (const record of snapshot.records) {
                            const document = snapshot.documents.find(item => item.path === record.document);
                            const schema = forms.schemaAtPointer(document.schema, record.pointer);
                            renderFixture({schema,rootSchema:document.schema,value:record.value,pathPrefix:record.pointer});
                            if (JSON.stringify(fixtureForm.getValue()) !== JSON.stringify(record.value)) failures.push(`${record.key}: value changed`);
                            if (!fixtureForm.validate().valid) failures.push(`${record.key}: invalid initial form`);
                            const controls = new Map([...window.document.querySelectorAll('#form-fixture [data-path]')].map(control => [control.dataset.path,control]));
                            const visit = (value,path) => {
                                if (value === null) return;
                                if (Array.isArray(value)) {
                                    const targets = ['Targets', 'AffectedTargets'].includes(path.at(-1));
                                    value.forEach((entry,index) => visit(entry,path.concat(targets ? entry : index)));
                                    return;
                                }
                                if (typeof value === 'object') { for (const [key,entry] of Object.entries(value)) visit(entry,path.concat(key)); return; }
                                leafCount++;
                                const control = controls.get(JSON.stringify(record.pointer.concat(path)));
                                if (!control) { failures.push(`${record.key}: missing ${path.join('/')}`); return; }
                                if (typeof value === 'number' && !control.readOnly && control.tagName !== 'SELECT' && control.type !== 'number') failures.push(`${record.key}: numeric input missing`);
                                if (typeof value === 'boolean' && !control.readOnly && control.tagName !== 'SELECT') failures.push(`${record.key}: boolean selector missing`);
                            };
                            visit(record.value,[]);
                            recordCount++;
                        }
                        return {recordCount,leafCount,failures};
                    }""")
                    assert not result['failures'], result['failures'][:30]

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='ship_presentations.yml');
                        const value=structuredClone(document.value.ShipPresentations.find(row=>row.ColliderType==='generated'));
                        delete value.ColliderPoints;
                        const pathPrefix=['ShipPresentations',0];
                        renderFixture({schema:forms.schemaAtPointer(document.schema,pathPrefix),rootSchema:document.schema,value,pathPrefix});
                    }""")
                    expect(field(page, ['ShipPresentations', 0, 'ColliderType'])).to_have_value('1')
                    assert page.evaluate('fixtureForm.validate().valid')
                    field(page, ['ShipPresentations', 0, 'ColliderType']).select_option(label='provided')
                    expect(page.locator('#form-fixture').get_by_text('ColliderPoints', exact=False).first).to_be_visible()
                    assert not page.evaluate('fixtureForm.validate().valid')
                    page.locator('#form-fixture').get_by_role('button', name='Set list', exact=True).click()
                    expect(field(page, ['ShipPresentations', 0, 'ColliderPoints', 0, 0])).to_be_visible()
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='effect_definitions.yml');
                        const schema=forms.schemaAtPointer(document.schema,['EffectDefinitions',0]);
                        renderFixture({schema,rootSchema:document.schema,value:forms.defaultValue(schema,document.schema),pathPrefix:['EffectDefinitions',0]});
                    }""")
                    page.locator('#form-fixture .schema-variant').first.select_option(label='Kind: RestoreResource')
                    expect(field(page, ['EffectDefinitions', 0, 'StatId'])).to_be_visible()
                    expect(field(page, ['EffectDefinitions', 0, 'Health'])).to_have_count(0)
                    page.locator('#form-fixture .schema-variant').nth(1).select_option(label='Kind: FractionOfMaximum')
                    field(page, ['EffectDefinitions', 0, 'Id']).fill('form_test_effect')
                    field(page, ['EffectDefinitions', 0, 'DisplayName']).fill('Form test')
                    field(page, ['EffectDefinitions', 0, 'Description']).fill('Schema variant test')
                    field(page, ['EffectDefinitions', 0, 'StatId']).fill('health')
                    field(page, ['EffectDefinitions', 0, 'Amount', 'Value']).fill('2')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    field(page, ['EffectDefinitions', 0, 'Amount', 'Value']).fill('0.5')
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const document=snapshot.documents.find(item=>item.path==='items/engine.yml');
                        const value=structuredClone(document.value.Items[0]);
                        delete value.Icon;
                        window.relationValues=[{value:'engine',label:'Engine'},{value:'hull',label:'Hull'}];
                        renderFixture({schema:forms.schemaAtPointer(document.schema,['Items',0]),rootSchema:document.schema,value,pathPrefix:['Items',0],
                            relationOptions:path=>path.at(-1)==='CategoryId'?relationValues:null});
                    }""")
                    expect(field(page, ['Items', 0, 'CategoryId'])).to_have_value('engine')
                    assert field(page, ['Items', 0, 'CategoryId']).get_attribute('readonly') is not None
                    page.locator('#form-fixture select[aria-label="Optional field"]').last.select_option('Icon')
                    page.locator('#form-fixture').get_by_role('button', name='Add field', exact=True).last.click()
                    expect(field(page, ['Items', 0, 'Icon'])).to_be_visible()
                    assert not page.evaluate('fixtureForm.validate().valid')
                    page.locator('#form-fixture .schema-null-toggle input').check()
                    assert page.evaluate('fixtureForm.getValue().Icon === null')
                    assert page.evaluate('fixtureForm.validate().valid')

                    page.evaluate("""() => {
                        const schema={type:'object',required:['Target'],properties:{Target:{type:'string',enum:['a','b']}}};
                        window.relationValues=[{value:'a',label:'Alpha'},{value:'x',label:'Rejected by enum'}];
                        renderFixture({schema,value:{Target:'a'},relationOptions:path=>path[0]==='Target'?relationValues:null});
                    }""")
                    expect(field(page, ['Target']).locator('option')).to_have_count(2)
                    expect(field(page, ['Target']).locator('option', has_text='Rejected')).to_have_count(0)
                    page.evaluate("""() => {
                        relationValues.push({value:'b',label:'Beta'});
                        fixtureForm.setValue(fixtureForm.getValue());
                    }""")
                    field(page, ['Target']).select_option(label='Beta')
                    assert page.evaluate('fixtureForm.getValue().Target') == 'b'
                    assert page.evaluate('fixtureForm.validate().valid')
                    page.evaluate("""async () => {
                        const {relationChoices} = await import('/static/relations.js');
                        const record = snapshot.records.find(row => row.kind === 'items' && row.key === 'laser_mk1');
                        const document = snapshot.documents.find(row => row.path === record.document);
                        renderFixture({schema:forms.schemaAtPointer(document.schema, record.pointer), rootSchema:document.schema,
                            value:record.value, pathPrefix:record.pointer,
                            relationOptions:relationChoices(snapshot, record.document, record.pointer)});
                        window.equipmentPointer = record.pointer;
                    }""")
                    equipment_pointer = page.evaluate('equipmentPointer')
                    tier_control = field(page, equipment_pointer + ['Tier'])
                    tier_control.select_option(label='2')
                    assert page.evaluate('fixtureForm.getValue().Tier === 2')
                    assert page.evaluate('fixtureForm.validate().valid')
                    delivery = field(page, equipment_pointer + ['DeliveryType'])
                    delivery.select_option(label='Projectile')
                    expect(field(page, equipment_pointer + ['Range'])).to_have_count(0)
                    expect(page.locator('#form-fixture option[value="Range"]')).to_have_count(0)
                    expect(field(page, equipment_pointer + ['ProjectileId'])).to_be_visible()
                    assert not page.evaluate('fixtureForm.validate().valid')
                    delivery.select_option(label='HitScan')
                    expect(field(page, equipment_pointer + ['ProjectileId'])).to_have_count(0)
                    expect(page.locator('#form-fixture option[value="ProjectileId"]')).to_have_count(0)
                    field(page, equipment_pointer + ['Range']).fill('800')
                    assert page.evaluate('fixtureForm.validate().valid')
                    page.evaluate("""() => {
                        const document = snapshot.documents.find(row => row.path === 'shard_quality_definitions.yml');
                        const schema = forms.schemaAtPointer(document.schema, ['ShardQualityDefinitions', 0]);
                        renderFixture({schema, rootSchema:document.schema, value:document.value.ShardQualityDefinitions[0],
                            pathPrefix:['ShardQualityDefinitions', 0]});
                    }""")
                    slots = field(page, ['ShardQualityDefinitions', 0, 'ModifierSlots', 0, 'Slots'])
                    expect(slots).to_have_attribute('type', 'number')
                    expect(slots).to_have_attribute('min', '1')
                    expect(slots).to_have_attribute('max', '2147483647')
                    for invalid in ['0', '1.5', '2147483648']:
                        slots.fill(invalid)
                        assert not page.evaluate('fixtureForm.validate().valid'), invalid
                    slots.fill('2')
                    assert page.evaluate('fixtureForm.getValue().ModifierSlots[0].Slots === 2')
                    assert page.evaluate('fixtureForm.validate().valid')
                    failures = page.evaluate("""() => {
                        const failures = [];
                        const check = (path, collection, changes) => {
                            const document = snapshot.documents.find(row => row.path === path);
                            const schema = forms.schemaAtPointer(document.schema, [collection, 0]);
                            const original = document.value[collection][0];
                            for (const [label, change] of changes) {
                                const value = structuredClone(original);
                                change(value);
                                if (forms.validateDocument(schema, value, document.schema).valid) failures.push(label);
                            }
                        };
                        check('shard_quality_definitions.yml', 'ShardQualityDefinitions', [
                            ['missing slots', value => delete value.ModifierSlots],
                            ['empty slots', value => value.ModifierSlots = []],
                            ['unknown quality field', value => value.LegacyQuality = true],
                            ['zero modifier tier', value => value.ModifierSlots[0].Tier = 0],
                            ['string modifier tier', value => value.ModifierSlots[0].Tier = '1'],
                            ['unknown slot field', value => value.ModifierSlots[0].Level = 1],
                        ]);
                        check('equipment_tier_definitions.yml', 'EquipmentTierDefinitions', [
                            ['equipment tier above five', value => value.Tier = 6],
                            ['negative shard slots', value => value.ShardSlots = -1],
                            ['missing stardust slots', value => delete value.StardustSlots],
                        ]);
                        check('modifier_definitions.yml', 'ModifierDefinitions', [
                            ['unknown operation', value => value.Operation = 'Multiply'],
                            ['missing tier values', value => delete value.TierValues],
                            ['empty tier values', value => value.TierValues = []],
                            ['string tier value', value => value.TierValues = ['1']],
                            ['nonfinite tier value', value => value.TierValues = [Infinity]],
                        ]);
                        return failures;
                    }""")
                    assert not failures, failures
                    choices = page.evaluate("""async () => {
                        const {relationChoices} = await import('/static/relations.js');
                        return ['items/shard_definitions.yml', 'items/stardust_definition.yml'].map(path => {
                            const record = snapshot.records.find(row => row.document === path);
                            const options = relationChoices(snapshot, path, record.pointer)(
                                record.pointer.concat('OfferedModifierIds', 0), record.value);
                            return options.map(option => snapshot.records.find(row =>
                                row.kind === 'modifiers' && row.key === option.value).value.Operation);
                        });
                    }""")
                    assert choices[0] and set(choices[0]) == {'Flat'}, choices
                    assert choices[1] and set(choices[1]) == {'Increased'}, choices
                    page.evaluate("""async () => {
                        const {relationChoices} = await import('/static/relations.js');
                        window.renderRecord = (record, value = record.value) => {
                            const document = snapshot.documents.find(item => item.path === record.document);
                            renderFixture({schema:forms.schemaAtPointer(document.schema, record.pointer),
                                rootSchema:document.schema, value, pathPrefix:record.pointer,
                                relationOptions:relationChoices(snapshot, record.document, record.pointer)});
                            return record.pointer;
                        };
                    }""")
                    for kind, key, prefix in (('abilities', 'delayedExplosion', []),
                                              ('items', 'rocket_launcher_mk1', []),
                                              ('items', 'repairing_laser_mk1', []),
                                              ('enemies', 'alien_fighter', ['Weapon'])):
                        pointer = page.evaluate("""([kind,key]) => renderRecord(
                            snapshot.records.find(row => row.kind === kind && row.key === key))""", [kind, key])
                        targets = pointer + prefix + ['Targets']
                        for category in ('Self', 'Allied', 'Neutral', 'Enemy'):
                            field(page, targets + [category]).check()
                        value = page.evaluate('fixtureForm.getValue()')
                        if prefix:
                            value = value['Weapon']
                        assert set(value['Targets']) == {'Self', 'Allied', 'Neutral', 'Enemy'}
                        if 'AffectedTargets' in value:
                            field(page, pointer + ['AffectedTargets', 'Neutral']).check()
                            field(page, pointer + ['AffectedTargets', 'Enemy']).uncheck()
                            assert page.evaluate('fixtureForm.getValue().AffectedTargets') == ['Neutral']
                            expect(field(page, targets + ['Enemy'])).to_be_checked()
                        assert page.evaluate('fixtureForm.validate().valid')
                    mining = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'mining_laser_mk1'))")
                    expect(field(page, mining + ['Targets', 'Neutral'])).to_be_disabled()
                    expect(field(page, mining + ['Targets', 'Enemy'])).to_have_count(0)
                    drone = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'repair_drone'))")
                    field(page, drone + ['Targets', 'Self']).uncheck()
                    assert 'Self' not in page.evaluate('fixtureForm.getValue().Targets')
                    field(page, drone + ['CategoryId']).select_option(label='Kits (kit)')
                    assert 'Targets' not in page.evaluate('fixtureForm.getValue()')
                    expect(page.locator('#form-fixture option[value="Targets"], #form-fixture option[value="AffectedTargets"]')).to_have_count(0)
                    field(page, drone + ['CategoryId']).select_option(label='Drones (drone)')
                    expect(field(page, drone + ['Targets', 'Self'])).to_be_visible()
                    assert page.evaluate('fixtureForm.validate().valid')
                    loadout = page.evaluate("""() => {
                        const record = snapshot.records.find(row => row.kind === 'loadouts' && row.key === 'starter');
                        return renderRecord(record, {...record.value, Equipment: [{Slot: 'hightech_slot_1',
                            ItemId: 'psionic_amplifier', RuntimeIds: [null, 'psionic_runtime_infection', null]}],
                            SelectedAbilities: [{Kind: 'Consumable', Key: 'repair_drone', AbilityId: 'raiseHealth'}]});
                    }""")
                    runtime = field(page, loadout + ['Equipment', 0, 'RuntimeIds', 1])
                    expect(runtime.locator('option:checked')).to_contain_text('psionic_runtime_infection')
                    expect(runtime.locator('option', has_text='Repair Drone')).to_have_count(0)
                    consumable = field(page, loadout + ['SelectedAbilities', 0, 'Key'])
                    expect(consumable.locator('option:checked')).to_contain_text('repair_drone')
                    expect(consumable.locator('option', has_text='Infection Runtime')).to_have_count(0)
                    empty_slots = page.locator('#form-fixture').get_by_label('Empty slot')
                    expect(empty_slots).to_have_count(3)
                    empty_slots.nth(1).check()
                    assert page.evaluate('fixtureForm.getValue().Equipment[0].RuntimeIds') == [None] * 3
                    empty_slots.nth(1).uncheck()
                    runtime.select_option(label='Infection Runtime (psionic_runtime_infection)')
                    assert page.evaluate('fixtureForm.getValue().Equipment[0].RuntimeIds') == [None, 'psionic_runtime_infection', None]
                    assert page.evaluate('fixtureForm.validate().valid')
                    projectile = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'empBall'))")
                    field(page, projectile + ['FlightId']).select_option(label='guided_rocket')
                    assert page.evaluate("fixtureForm.getValue().FlightId === 'guided_rocket'")
                    expect(field(page, projectile + ['Abilities', 0, 'AbilityId']).locator('option:checked')).to_contain_text('disrupted')
                    station = page.evaluate("renderRecord(snapshot.records.find(row => row.kind === 'stations'))")
                    expect(field(page, station + ['PresentationId']).locator('option:checked')).to_have_text('standard_station')
                    for kind, field_name, choice in (
                            ('space_station_presentations', 'ExplosionId', 'explosion_red'),
                            ('ship_presentations', 'ExplosionId', 'explosion_big'),
                            ('explosions', 'SoundId', 'explosion')):
                        pointer = page.evaluate("kind => renderRecord(snapshot.records.find(row => row.kind === kind))", kind)
                        field(page, pointer + [field_name]).select_option(label=choice)
                        assert page.evaluate('fixtureForm.getValue()')[field_name] == choice
                        assert page.evaluate('fixtureForm.validate().valid')
                    profile = page.evaluate("""() => {
                        const record = snapshot.records.find(row => row.kind === 'weapon_presentations' && row.key === 'smg_standard');
                        const document = snapshot.documents.find(item => item.path === record.document);
                        const schema = forms.schemaAtPointer(document.schema, record.pointer);
                        return renderRecord(record, forms.defaultValue(schema, document.schema));
                    }""")
                    expect(field(page, profile + ['Muzzle', 'TexturePath'])).to_be_visible()
                    expect(field(page, profile + ['Tracer', 'TexturePath'])).to_be_visible()
                    page.evaluate("renderRecord(snapshot.records.find(row => row.kind === 'weapon_presentations' && row.key === 'smg_standard'))")
                    sound = field(page, profile + ['FireSoundPath'])
                    sound.fill('custom.wav')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    sound.fill('res://audio/custom.wav')
                    assert page.evaluate('fixtureForm.validate().valid')
                    for role in ('Muzzle', 'Impact', 'Tracer'):
                        texture = field(page, profile + [role, 'TexturePath'])
                        texture.fill('sheet.png')
                        assert not page.evaluate('fixtureForm.validate().valid')
                        texture.fill('res://custom/sheet.png')
                        assert page.evaluate('fixtureForm.validate().valid')
                    expect(field(page, profile + ['Tracer', 'Region', 2])).to_have_value('14')
                    tracer_duration = field(page, profile + ['TracerDurationMs'])
                    for invalid in ('0', '1.5', '2147483648'):
                        tracer_duration.fill(invalid)
                        assert not page.evaluate('fixtureForm.validate().valid'), invalid
                    tracer_duration.fill('100')
                    assert page.evaluate('fixtureForm.validate().valid && fixtureForm.getValue().TracerDurationMs === 100')
                    page.locator('#form-fixture .schema-variant').select_option(label='Projectile')
                    expect(tracer_duration).to_have_count(0)
                    expect(field(page, profile + ['Muzzle', 'TexturePath'])).to_have_value('res://custom/sheet.png')
                    expect(page.locator('#form-fixture option[value="TracerShaderPath"]')).to_have_count(0)
                    expect(page.locator('#form-fixture option[value="ProjectileShaderPath"]')).to_have_count(1)
                    field(page, profile + ['Projectile', 'TexturePath']).fill('res://custom/flight.png')
                    for key, value in (('Columns', 4), ('Rows', 2), ('FrameCount', 7), ('FramesPerSecond', 24)):
                        control = field(page, profile + ['Projectile', key])
                        control.fill('0')
                        assert not page.evaluate('fixtureForm.validate().valid')
                        control.fill(str(value))
                    field(page, profile + ['Projectile', 'Offset', 0]).fill('-3')
                    assert page.evaluate('fixtureForm.getValue().Projectile.Offset[0] === -3')
                    assert page.evaluate('fixtureForm.validate().valid')
                    item = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'vulcan_mk1'))")
                    weapon_profile = field(page, item + ['PresentationId'])
                    expect(weapon_profile.locator('option', has_text='shader')).to_have_count(0)
                    weapon_profile.select_option(label='laser_standard')
                    assert page.evaluate("fixtureForm.getValue().PresentationId === 'laser_standard'")
                    tool = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'mining_laser_mk1'))")
                    tool_profile = field(page, tool + ['PresentationId'])
                    expect(tool_profile.locator('option:checked')).to_have_text('shader')
                    expect(tool_profile.locator('option', has_text='laser_standard')).to_have_count(0)
                    beam = page.evaluate("renderRecord(snapshot.records.find(row => row.kind === 'tool_presentations'))")
                    red = field(page, beam + ['MiningColor', 0])
                    red.fill('2')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    red.fill('0.5')
                    assert page.evaluate('fixtureForm.validate().valid')
                    enemy = page.evaluate("""() => {
                        const record = snapshot.records.find(row => row.kind === 'enemies' && row.key === 'alien_fighter');
                        return renderRecord(record, {...record.value, Mass: 219,
                            Abilities: [{AbilityId: 'shieldCapacityBoost', CooldownMs: 30000, Costs: []}]});
                    }""")
                    ship_profile = field(page, enemy + ['PresentationId'])
                    expect(ship_profile.locator('option:checked')).to_have_text('alien_fighter')
                    expect(ship_profile.locator('option', has_text='laser_standard')).to_have_count(0)
                    ship_profile.select_option(label='fighter')
                    assert page.evaluate("fixtureForm.getValue().PresentationId === 'fighter'")
                    mass = field(page, enemy + ['Mass'])
                    expect(mass).to_have_value('219')
                    mass.fill('-1')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    mass.fill('85.5')
                    assert page.evaluate('fixtureForm.validate().valid && fixtureForm.getValue().Mass === 85.5')
                    drop = field(page, enemy + ['Drops', 0, 'ItemId'])
                    expect(drop.locator('option:checked')).to_have_text('Iron Ore (iron_ore)')
                    expect(drop.locator('option', has_text='Ion Thruster')).to_have_count(0)
                    drop.select_option(label='Lithium Ore (lithium_ore)')
                    ability = enemy + ['Abilities', 0]
                    expect(field(page, ability + ['AbilityId']).locator('option:checked')).to_contain_text('shieldCapacityBoost')
                    cooldown = field(page, ability + ['CooldownMs'])
                    expect(cooldown).to_have_value('30000')
                    assert 'ms' in cooldown.evaluate('(input) => input.labels[0].textContent')
                    cooldown.fill('2500')
                    assert page.evaluate('fixtureForm.getValue().Abilities[0].CooldownMs === 2500')
                    weapon = enemy + ['Weapon']
                    original = page.evaluate('fixtureForm.getValue().Weapon')
                    expect(field(page, weapon + ['PresentationId']).locator('option:checked')).to_have_text(original['PresentationId'])
                    expect(field(page, weapon + ['DamageSource']).locator('option:checked')).to_contain_text(original['DamageSource'])
                    supply = field(page, weapon + ['SupplyMode'])
                    capacity = field(page, weapon + ['AmmoCapacity'])
                    duration = field(page, weapon + ['ReloadDuration'])
                    expect(supply.locator('option:checked')).to_have_text(original['SupplyMode'])
                    if original['SupplyMode'] == 'Ammunition':
                        supply.select_option(label='Energy')
                    expect(capacity).to_have_count(0)
                    expect(duration).to_have_count(0)
                    supply.select_option(label='Ammunition')
                    expect(capacity).to_have_value('60')
                    expect(duration).to_have_value('1500')
                    capacity.fill('0')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    capacity.fill('5')
                    duration.fill('0')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    duration.fill('900')
                    assert page.evaluate('fixtureForm.validate().valid')
                    supply.select_option(label='Energy')
                    expect(capacity).to_have_count(0)
                    expect(duration).to_have_count(0)
                    expect(page.locator('#form-fixture option[value="AmmoCapacity"], #form-fixture option[value="ReloadDuration"]')).to_have_count(0)
                    energy = dict(original, SupplyMode='Energy')
                    energy.pop('AmmoCapacity', None)
                    energy.pop('ReloadDuration', None)
                    assert page.evaluate('fixtureForm.getValue().Weapon') == energy
                    assert page.evaluate('fixtureForm.validate().valid')
                    assert page.evaluate("fixtureForm.getValue().Drops[0].ItemId === 'lithium_ore'")
                    page.evaluate("""() => {
                        const value = fixtureForm.getValue();
                        Object.assign(value.Weapon, {AmmoCapacity: 0, ReloadDuration: 0});
                        fixtureForm.setValue(value);
                    }""")
                    expect(capacity).to_have_count(0)
                    expect(duration).to_have_count(0)
                    supply.select_option(label='Ammunition')
                    expect(capacity).to_have_value('60')
                    expect(duration).to_have_value('1500')
                    assert page.evaluate('fixtureForm.validate().valid')
                    page.evaluate("""() => {
                        const record = snapshot.records.find(row => row.kind === 'enemies');
                        renderRecord(record, {...record.value, ShieldCapacity: 0, RechargeTime: 0, DownTime: 0});
                    }""")
                    assert page.evaluate('fixtureForm.validate().valid')
                    field(page, enemy + ['ShieldCapacity']).fill('75')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    field(page, enemy + ['RechargeTime']).fill('5000')
                    field(page, enemy + ['DownTime']).fill('3000')
                    assert page.evaluate('fixtureForm.validate().valid')
                    assert field(page, enemy + ['RechargeTime']).evaluate('(input) => input.checkValidity()')
                    station = page.evaluate("renderRecord(snapshot.records.find(row => row.key === 'armory_station'))")
                    categories = field(page, station + ['UpgradeEquipmentCategoryIds', 0])
                    expect(categories.locator('option:checked')).to_have_text('Weapons (weapon)')
                    categories.select_option(label='Engines (engine)')
                    assert page.evaluate("fixtureForm.getValue().UpgradeEquipmentCategoryIds[0] === 'engine'")
                    inventory = page.evaluate("""() => {
                        const record = snapshot.records.find(row => row.kind === 'inventories');
                        return renderRecord(record, {...record.value, Items: [
                            {ItemId: 'pale_cyan_shard', QualityId: 'pristine', Quantity: 1}]});
                    }""")
                    entry = inventory + ['Items', 0]
                    item = field(page, entry + ['ItemId'])
                    quality = field(page, entry + ['QualityId'])
                    expect(quality.locator('option:checked')).to_have_text('Pristine (pristine)')
                    expect(quality.locator('option', has_text='Radiant')).to_have_count(0)
                    item.select_option(label='Red Stardust (red_stardust)')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    quality.select_option(label='Radiant (radiant)')
                    assert page.evaluate('fixtureForm.validate().valid')
                    item.select_option(label='Laser Mk2 (laser_mk2)')
                    assert not page.evaluate('fixtureForm.validate().valid')
                    quality.locator('..').get_by_role('button', name='Remove').click()
                    expect(page.locator('#form-fixture option[value="QualityId"]')).to_have_count(0)
                    assert page.evaluate('fixtureForm.validate().valid')
                    item.select_option(label='Red Stardust (red_stardust)')
                    expect(page.locator('#form-fixture option[value="QualityId"]')).to_have_count(1)
                    assert not errors, errors
                    print(f"PASS: {result['recordCount']} real record forms, {result['leafCount']} visible scalar values, conditional fields, variants, nullable optional fields, v4 schema constraints and modifier relations")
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
