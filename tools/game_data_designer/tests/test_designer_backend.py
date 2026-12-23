from pathlib import Path
import shutil
import unittest
from unittest.mock import patch

from tools.game_data_designer.catalog import bundle_path
from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.ability_mod import export_ability_mod
from tools.game_data_designer.tests.database import SEED, StoreTest
from tools.game_data_designer.yaml_io import at_pointer, parse_yaml


class DesignerBackendTests(StoreTest):
    def commit(self, snapshot, records):
        return self.store.commit_drafts(snapshot["database_id"], snapshot["revision"],
                                       [{"id": record["id"], "value": record["value"]} for record in records])

    @staticmethod
    def record(snapshot, kind, key):
        return next(record for record in snapshot["records"] if record["kind"] == kind and record["key"] == key)

    def test_snapshot_contains_schemas_singletons_and_resolvable_relations(self):
        snapshot = self.store.snapshot()
        self.assertTrue(snapshot["documents"])
        self.assertTrue(all(document["schema"] for document in snapshot["documents"]))
        records = {record["id"]: record for record in snapshot["records"]}
        self.assertIn("document:worlds/universe.yml", records)
        self.assertIn("document:trading_policy.yml", records)
        for relation in snapshot["references"]:
            target = records[relation["target_id"]]
            key = target["value"][relation["target_field"]] if "target_field" in relation else target["key"]
            self.assertEqual(at_pointer(records[relation["source_id"]]["value"], relation["pointer"]),
                             key)

    def test_snapshot_covers_bundled_data_and_exports_only_energy_and_shield_edits(self):
        snapshot = self.store.snapshot()
        source = SEED / 'entities'
        bundled = {path.relative_to(source).as_posix(): parse_yaml(path.read_bytes())
                   for path in source.rglob('*') if path.suffix in ('.yml', '.yaml')}
        documents = {document['path']: document for document in snapshot['documents']}
        self.assertEqual(bundled.keys(), documents.keys())
        records = {(record['document'], tuple(record['pointer'])): record['value']
                   for record in snapshot['records']}
        for path, data in bundled.items():
            with self.subTest(path=path):
                self.assertEqual(data, documents[path]['value'])
                if (path, ()) in records:
                    self.assertEqual(data, records[path, ()])
                    continue
                properties = documents[path]['schema']['properties']
                collections = [entry['pointer'] for entry in documents[path]['collections']]
                for key, value in data.items():
                    if key == 'Version' or (key in ('SchemaVersion', 'Format') and 'const' in properties[key]):
                        continue
                    if [key] in collections:
                        for index, row in enumerate(value):
                            self.assertEqual(row, records[path, (key, index)])
                    else:
                        self.assertEqual(value, records[path, (key,)])

        changes = []
        for kind, key in (('enemies', 'alien_fighter'), ('stations', 'pirate_station_t2'),
                          ('items', 'electromagnetic_deflector')):
            record = self.record(snapshot, kind, key)
            expected = at_pointer(bundled[record['document']], record['pointer'])
            fields = ['ShieldRecoveryPerSecond']
            if kind != 'items':
                fields.extend(['EnergyRegenerationPerSecond', 'EnergyStorage'])
            for field in fields:
                expected[field] += 0.25
                record['value'][field] = expected[field]
            changes.append(record)
        export = self.commit(snapshot, changes)['export']
        folder = self.exports / export['directory']
        self.assertEqual(len(bundled), export['file_count'])
        for path, data in bundled.items():
            with self.subTest(export=path):
                self.assertEqual(dict(data, Version=export['version']), parse_yaml((folder / bundle_path(path)).read_bytes()))

    def test_asteroid_generation_and_field_edits_export_together(self):
        snapshot = self.store.snapshot()
        generation = self.record(snapshot, 'settings', 'Generation')
        field = self.record(snapshot, 'asteroid_fields', 'in_system')
        self.assertEqual(generation['pointer'], ['Generation'])
        self.assertEqual(generation['document'], field['document'])
        generation['value']['Layers'] = 1
        field['value']['Coverage'] = 0.05
        result = self.commit(snapshot, [generation, field])
        path = self.exports / result['export']['directory'] / bundle_path(field['document'])
        exported = parse_yaml(path.read_bytes())
        self.assertEqual(exported['Generation'], generation['value'])
        self.assertEqual(exported['Fields'], self.store.get_document(field['document'])['Fields'])
        self.assertEqual(at_pointer(exported, field['pointer']), field['value'])

    def test_enemy_creation_rejects_stale_drafts_and_exports_new_references(self):
        snapshot = self.store.snapshot()
        alien = self.record(snapshot, 'enemies', 'alien_fighter')
        self.assertEqual(alien['document'], 'enemies.yml')
        bundled = parse_yaml((SEED / 'entities/enemies.yml').read_bytes())['Enemies']
        self.assertEqual(alien['value']['Mass'], next(row['Mass'] for row in bundled if row['Name'] == 'alien_fighter'))
        self.assertFalse(any(row['kind'] in ('ships', 'loadouts') and row['key'] == 'alien_fighter'
                             for row in snapshot['records']))
        self.store.create_record('enemies.yml', dict(alien['value'], Name='scout',
                                 Abilities=[{'Costs': [], 'AbilityId': 'shieldCapacityBoost', 'CooldownMs': 10000}]))
        with self.assertRaises(DesignerError) as error:
            self.commit(snapshot, [alien])
        self.assertEqual(error.exception.status_code, 409)
        self.assertIn('Stale data found', str(error.exception))
        self.assertEqual(list(self.exports.iterdir()), [])

        snapshot = self.store.snapshot()
        scout = self.record(snapshot, 'enemies', 'scout')
        scout['value'].update(Mass=85.5, engage_range=560.5, retreat_range=910)
        scout['value']['Weapon'].update(SupplyMode='Ammunition', AmmoCapacity=7, ReloadDuration=900)
        scout['value']['Abilities'][0]['CooldownMs'] = 2500
        ability = self.record(snapshot, 'abilities', scout['value']['Abilities'][0]['AbilityId'])
        ability['value']['Id'] = 'renamedBoost'
        resource = self.record(snapshot, 'items', scout['value']['Drops'][0]['ItemId'])
        resource['value']['Id'] = 'renamed_resource'
        result = self.commit(snapshot, [scout, resource, ability])
        exported = parse_yaml((self.exports / result['export']['directory'] / 'config/ships/enemies.yml').read_bytes())
        self.assertEqual(exported['Enemies'], self.store.get_document('enemies.yml')['Enemies'])
        original = next(row for row in exported['Enemies'] if row['Name'] == 'alien_fighter')
        self.assertEqual(original['Weapon'], alien['value']['Weapon'])
        saved = next(row for row in exported['Enemies'] if row['Name'] == 'scout')
        self.assertEqual(saved['Mass'], 85.5)
        self.assertEqual(saved['engage_range'], 560.5)
        self.assertEqual(saved['retreat_range'], 910)
        self.assertEqual(saved['Weapon'], scout['value']['Weapon'])
        self.assertEqual(saved['Abilities'][0], {'Costs': [], 'AbilityId': 'renamedBoost', 'CooldownMs': 2500})
        self.assertEqual(saved['Drops'][0]['ItemId'], 'renamed_resource')

    def test_shared_ship_station_and_explosion_renames_propagate_to_export(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, 'ships', 'fighter')
        enemy = self.record(snapshot, 'enemies', 'alien_fighter')
        ship_profile = self.record(snapshot, 'ship_presentations', ship['value']['PresentationId'])
        enemy['value']['PresentationId'] = ship_profile['key']
        ship_profile['value']['Id'] = 'shared_fighter'
        station = self.record(snapshot, 'stations', 'trading_station')
        profile = self.record(snapshot, 'space_station_presentations', station['value']['PresentationId'])
        explosion = self.record(snapshot, 'explosions', profile['value']['ExplosionId'])
        sound = self.record(snapshot, 'sound_effects', explosion['value']['SoundId'])
        ship_profile['value']['ExplosionId'] = explosion['key']
        profile['value']['Id'] = 'updated_station'
        explosion['value']['Id'] = 'shared_blast'
        sound['value']['Id'] = 'loud_blast'
        result = self.commit(snapshot, [enemy, ship_profile, profile, explosion, sound])
        folder = self.exports / result['export']['directory']
        for record in (ship, enemy):
            exported = parse_yaml((folder / bundle_path(record['document'])).read_bytes())
            self.assertEqual(dict(record['value'], PresentationId='shared_fighter'), at_pointer(exported, record['pointer']))
        stations = parse_yaml((folder / bundle_path(station['document'])).read_bytes())['SpaceStations']
        for row in stations:
            expected = 'pirate_station' if row['Id'] in ('pirate_station_t1', 'pirate_station_t2') else 'updated_station'
            self.assertEqual(expected, row['PresentationId'])
        for record in (profile, ship_profile):
            exported = parse_yaml((folder / bundle_path(record['document'])).read_bytes())
            self.assertEqual('shared_blast', at_pointer(exported, record['pointer'])['ExplosionId'])
        explosions = parse_yaml((folder / bundle_path(explosion['document'])).read_bytes())
        self.assertEqual('loud_blast', at_pointer(explosions, explosion['pointer'])['SoundId'])

    def test_ship_sound_settings_and_sound_group_renames_export_together(self):
        snapshot = self.store.snapshot()
        settings = self.record(snapshot, 'settings', 'ShipSounds')
        rocket = self.record(snapshot, 'weapon_presentations', 'rocket_standard')
        blast = self.record(snapshot, 'sound_effects', rocket['value']['MetalImpactSoundId'])
        fields = ('WeaponSystemToggleId', 'ItemPickupId', 'MiningBreakLooseId')
        for field in fields:
            settings['value'][field] = blast['key']
        blast['value']['Id'] = 'custom_blast'
        result = self.commit(snapshot, [settings, blast])
        folder = self.exports / result['export']['directory']
        sounds = parse_yaml((folder / 'config/gameplay/sound_effects.yml').read_bytes())
        for field in fields:
            self.assertEqual('custom_blast', sounds['ShipSounds'][field])
        self.assertEqual(blast['value'], at_pointer(sounds, blast['pointer']))
        profile = at_pointer(parse_yaml((folder / bundle_path(rocket['document'])).read_bytes()), rocket['pointer'])
        for field in ('MetalImpactSoundId', 'ShieldImpactSoundId'):
            self.assertEqual('custom_blast', profile[field])

    def test_pirate_station_preserves_ordered_turrets_and_spawning_references_on_rename(self):
        snapshot = self.store.snapshot()
        station = self.record(snapshot, 'stations', 'pirate_station_t2')
        turret = self.record(snapshot, 'items', station['value']['TurretIds'][0])
        presentation = self.record(snapshot, 'turret_presentations', turret['value']['TurretPresentationId'])
        definition = self.record(snapshot, 'spawning_definitions', station['value']['SpawningDefinitionId'])
        enemy = self.record(snapshot, 'enemies', definition['value']['Spawnings'][0]['ShipId'])
        turret['value']['Id'] = 'defense_laser'
        presentation['value']['Id'] = 'twin_barrel'
        definition['value']['Id'] = 'defenders'
        enemy['value']['Name'] = 'pirate_fighter'
        result = self.commit(snapshot, [turret, presentation, definition, enemy])
        folder = self.exports / result['export']['directory']

        def exported(record):
            return at_pointer(parse_yaml((folder / bundle_path(record['document'])).read_bytes()), record['pointer'])

        self.assertEqual(['defense_laser'] * 4, exported(station)['TurretIds'])
        self.assertEqual('defenders', exported(station)['SpawningDefinitionId'])
        self.assertEqual('pirate_fighter', exported(definition)['Spawnings'][0]['ShipId'])
        self.assertEqual('twin_barrel', exported(turret)['TurretPresentationId'])

    def test_enemy_turret_edits_and_presentation_renames_export_without_equipment(self):
        snapshot = self.store.snapshot()
        enemy = self.record(snapshot, 'enemies', 'alien_destroyer')
        first, second = enemy['value']['Turrets']
        first['EnergyPerShot'] = second['EnergyPerShot'] + 1
        sprite = self.record(snapshot, 'turret_presentations', first['TurretPresentationId'])
        shot = self.record(snapshot, 'weapon_presentations', first['PresentationId'])
        sprite['value']['Id'] = 'custom_turret'
        shot['value']['Id'] = 'custom_beam'
        result = self.commit(snapshot, [enemy, sprite, shot])
        path = self.exports / result['export']['directory'] / bundle_path(enemy['document'])
        saved = at_pointer(parse_yaml(path.read_bytes()), enemy['pointer'])
        self.assertEqual([dict(turret, TurretPresentationId='custom_turret', PresentationId='custom_beam')
                          for turret in (first, second)], saved['Turrets'])

    def test_shared_spawning_definition_rename_updates_every_station(self):
        station = self.record(self.store.snapshot(), 'stations', 'pirate_station_t1')
        station['value']['SpawningDefinitionId'] = 'pirate_t2'
        self.store.update_record(station['id'], station['value'])
        snapshot = self.store.snapshot()
        definition = self.record(snapshot, 'spawning_definitions', 'pirate_t2')
        definition['value']['Id'] = 'defenders'
        result = self.commit(snapshot, [definition])
        path = self.exports / result['export']['directory'] / bundle_path(station['document'])
        stations = parse_yaml(path.read_bytes())['SpaceStations']
        self.assertEqual({'pirate_station_t1': 'defenders', 'pirate_station_t2': 'defenders'},
                         {row['Id']: row['SpawningDefinitionId'] for row in stations if 'SpawningDefinitionId' in row})

    def test_custom_weapon_presentation_creation_rename_and_export(self):
        base = self.record(self.store.snapshot(), 'weapon_presentations', 'smg_standard')
        profile = dict(base['value'], Id='custom_smg', TracerShaderPath='res://assets/shaders/custom.gdshader')
        created = self.store.create_record('weapon_presentations.yml', profile, 'WeaponPresentations')
        snapshot = self.store.snapshot()
        item = self.record(snapshot, 'items', 'vulcan_mk1')
        enemy = self.record(snapshot, 'enemies', 'alien_fighter')
        item['value']['PresentationId'] = enemy['value']['Weapon']['PresentationId'] = profile['Id']
        self.commit(snapshot, [item, enemy])
        with self.assertRaises(DesignerError):
            self.store.delete_record(created['id'])
        snapshot = self.store.snapshot()
        renamed = self.record(snapshot, 'weapon_presentations', 'custom_smg')
        renamed['value']['Id'] = 'blue_smg'
        result = self.commit(snapshot, [renamed])
        folder = self.exports / result['export']['directory']
        profiles = parse_yaml((folder / 'config/gameplay/weapon_presentations.yml').read_bytes())['WeaponPresentations']
        self.assertIn(renamed['value'], profiles)
        for record, path in ((item, ['PresentationId']), (enemy, ['Weapon', 'PresentationId'])):
            document = parse_yaml((folder / bundle_path(record['document'])).read_bytes())
            self.assertEqual('blue_smg', at_pointer(document, record['pointer'] + path))

    def test_archetype_rename_updates_only_groupable_weapons_in_export(self):
        snapshot = self.store.snapshot()
        laser = self.record(snapshot, 'weapon_archetypes', 'Laser')
        laser['value'].update(Id='PulseLaser', SetBonusPercent=12.5)
        folder = self.exports / self.commit(snapshot, [laser])['export']['directory']
        self.assertIn(laser['value'], parse_yaml((folder / bundle_path(laser['document'])).read_bytes())['WeaponArchetypes'])
        for path, key, expected in [('items/light_weapon.yml', 'laser_mk1', 'PulseLaser'),
                                    ('items/turrets.yml', 'laser_turret_mk1', 'Laser')]:
            items = parse_yaml((folder / bundle_path(path)).read_bytes())['Items']
            self.assertEqual(expected, next(item['Archetype'] for item in items if item['Id'] == key))

    def test_damage_source_rename_updates_weapons_and_effects_in_export(self):
        snapshot = self.store.snapshot()
        source = self.record(snapshot, 'damage', 'explosive')
        source['value'].update(Id='custom_explosive', ArmorPenetrationPercent=12,
                               ShieldDamageMultiplier=0.7, HullDamageMultiplier=1.1,
                               AllowArmorPenetrationModifiers=True)
        result = self.commit(snapshot, [source])
        folder = self.exports / result['export']['directory']

        def exported(kind, key):
            record = self.record(snapshot, kind, key)
            return at_pointer(parse_yaml((folder / bundle_path(record['document'])).read_bytes()), record['pointer'])

        self.assertEqual(source['value'], exported('damage', 'explosive'))
        self.assertEqual('custom_explosive', exported('items', 'rocket_launcher_mk1')['DamageSource'])
        self.assertEqual('custom_explosive', exported('enemies', 'alien_destroyer')['Weapon']['DamageSource'])
        effect = exported('effects', 'detonate')['EffectId']
        self.assertEqual('custom_explosive', exported('effects', effect)['DamageSourceId'])

    def test_projectile_edits_and_presentation_renames_survive_export(self):
        self.store.create_record('effect_definitions.yml', dict(
            Id='launchRocket', DisplayName='Launch Rocket', Description='Launch a rocket.',
            Kind='LaunchProjectile', ProjectileId='hazardous_rocket', PresentationId='rocket_standard'))
        snapshot = self.store.snapshot()
        heavy = self.record(snapshot, 'weapon_presentations', 'heavy_canon_standard')
        heavy['value']['Projectile'].update(TexturePath='res://custom/flight.png', Region=[4, 8, 128, 64],
                                            Columns=4, Rows=2, FrameCount=7, FramesPerSecond=24, Offset=[-3, 1])
        heavy['value']['ProjectileShaderPath'] = 'res://custom/glow.gdshader'
        standard = self.record(snapshot, 'projectiles', 'standard_rocket')
        hazardous = self.record(snapshot, 'projectiles', 'hazardous_rocket')
        hazardous['value'].update(Speed=650, MaxLifetimeMs=4000)
        hazardous['value']['Guidance']['TurnRateDegreesPerSecond'] = 75
        records = [standard, hazardous, self.record(snapshot, 'weapon_presentations', 'rocket_standard')]
        for record in records:
            record['value']['Id'] = 'custom_' + record['key']
        result = self.commit(snapshot, [heavy, *records])
        folder = self.exports / result['export']['directory']
        self.assertIn(heavy['value'], parse_yaml((folder / bundle_path(heavy['document'])).read_bytes())['WeaponPresentations'])
        projectiles = parse_yaml((folder / bundle_path(standard['document'])).read_bytes())['ProjectileDefinitions']
        self.assertIn(standard['value'], projectiles)
        self.assertIn(hazardous['value'], projectiles)

        snapshot = self.store.snapshot()
        effect = self.record(snapshot, 'effects', 'launchRocket')['value']
        self.assertEqual(effect['ProjectileId'], 'custom_hazardous_rocket')
        self.assertEqual(effect['PresentationId'], 'custom_rocket_standard')
        destroyer = self.record(snapshot, 'enemies', 'alien_destroyer')['value']
        self.assertEqual(destroyer['Weapon']['ProjectileId'], 'custom_standard_rocket')

    def test_orb_area_and_behaviour_references_survive_rename_and_export(self):
        snapshot = self.store.snapshot()
        effect = self.record(snapshot, 'effects', 'disruptiveExplosion')
        area = self.record(snapshot, 'targeting', effect['value']['TargetingId'])
        behaviour = self.record(snapshot, 'behaviours', effect['value']['BehaviourId'])
        area['value']['Id'] = 'custom_blast'
        behaviour['value']['Id'] = 'custom_disruption'
        result = self.commit(snapshot, [area, behaviour])
        path = self.exports / result['export']['directory'] / bundle_path(effect['document'])
        exported = at_pointer(parse_yaml(path.read_bytes()), effect['pointer'])
        self.assertEqual(dict(effect['value'], TargetingId='custom_blast', BehaviourId='custom_disruption'), exported)

    def test_modded_runtime_and_drone_references_survive_rename_and_export(self):
        folder = export_ability_mod(self.store)
        snapshot = self.store.snapshot()

        def exported(kind, key):
            record = self.record(snapshot, kind, key)
            return at_pointer(parse_yaml((folder / bundle_path(record['document'])).read_bytes()), record['pointer'])

        loadout = exported('loadouts', 'starter')
        self.assertEqual(loadout['Equipment'][-1]['RuntimeIds'], [None, 'custom_medic_program', None])
        self.assertEqual(loadout['SelectedAbilities'][1]['Key'], 'custom_medic_widget')
        self.assertEqual(exported('inventories', 'empty')['Items'][0]['ItemId'], 'custom_medic_widget')
        self.assertEqual(exported('items', 'custom_medic_widget')['Targets'], ['Allied', 'Neutral'])
        for key in ('custom_medic_program', 'custom_medic_widget'):
            skill = dict(AbilityId='custom_raiseHealth', CooldownMs=1500, Costs=[dict(StatId='energy_storage', Amount=10)])
            self.assertEqual(exported('items', key)['Abilities'], [skill])

    def test_toggle_ability_validates_and_exports_active_icon(self):
        snapshot = self.store.snapshot()
        cloak = self.record(snapshot, 'abilities', 'cloak')
        cloak['value']['ActiveIcon'] = 'invalid'
        with self.assertRaisesRegex(DesignerError, 'ActiveIcon'):
            self.commit(snapshot, [cloak])

        cloak['value']['ActiveIcon'] = 'IconsTwo.Lorc.Teleport'
        result = self.commit(snapshot, [cloak])
        path = self.exports / result['export']['directory'] / bundle_path(cloak['document'])
        self.assertEqual(at_pointer(parse_yaml(path.read_bytes()), cloak['pointer']), cloak['value'])

    def test_direct_and_collateral_categories_export_independently_per_source(self):
        snapshot = self.store.snapshot()
        ability = self.record(snapshot, 'abilities', 'delayedExplosion')
        ability['value'].update(Targets=['Neutral'], AffectedTargets=['Allied', 'Enemy'])
        drone = self.record(snapshot, 'items', 'repair_drone')
        drone['value']['Abilities'][0]['AbilityId'] = 'delayedExplosion'
        drone['value'].update(Targets=['Enemy'], AffectedTargets=[])
        weapon = self.record(snapshot, 'items', 'rocket_launcher_mk1')
        weapon['value'].update(Targets=['Neutral', 'Enemy'], AffectedTargets=['Self', 'Allied'])
        tool = self.record(snapshot, 'items', 'repairing_laser_mk1')
        tool['value']['Targets'] = ['Self', 'Neutral']
        enemy = self.record(snapshot, 'enemies', 'alien_fighter')
        enemy['value']['Weapon']['Targets'] = ['Neutral', 'Allied']
        records = [ability, drone, weapon, tool, enemy]
        result = self.commit(snapshot, records)
        folder = self.exports / result['export']['directory']
        for record in records:
            document = parse_yaml((folder / bundle_path(record['document'])).read_bytes())
            self.assertEqual(at_pointer(document, record['pointer']), record['value'])

    def test_tool_presentation_renames_preserve_weapon_references(self):
        snapshot = self.store.snapshot()
        tool = self.record(snapshot, 'tool_presentations', 'shader')
        tool['value']['Id'] = 'blue_beam'
        self.commit(snapshot, [tool])
        current = self.store.snapshot()
        for key in ('mining_laser_mk1', 'repairing_laser_mk1'):
            self.assertEqual('blue_beam', self.record(current, 'items', key)['value']['PresentationId'])
        self.assertEqual('smg_standard', self.record(current, 'items', 'vulcan_mk1')['value']['PresentationId'])

    def test_invalid_multi_record_draft_rolls_back_and_can_be_corrected(self):
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "ships", "fighter")
        second = self.record(snapshot, "ships", "fighter_m")
        first["value"]["Health"] = 180
        second["value"]["Health"] = -1
        with self.assertRaises(DesignerError):
            self.commit(snapshot, [first, second])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(self.store.list_exports(), [])

        second["value"]["Health"] = 190
        result = self.commit(snapshot, [first, second])
        self.assertEqual(result["export"]["version"], "6.1")
        self.assertEqual(result["revision"], snapshot["revision"] + 1)
        ships = self.store.get_document("ship_definitions.yml")["Ships"]
        self.assertEqual([ship["Health"] for ship in ships[:2]], [180, 190])

    def test_simultaneous_renames_preserve_ids_and_update_references_once(self):
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "items", "ion_thruster")
        second = self.record(snapshot, "items", "impuls_thruster")
        first["value"]["Id"] = "impuls_thruster"
        second["value"]["Id"] = "ion_thruster"
        self.commit(snapshot, [first, second])
        current = self.store.snapshot()
        self.assertEqual(self.record(current, "items", "impuls_thruster")["id"], first["id"])
        self.assertEqual(self.record(current, "items", "ion_thruster")["id"], second["id"])
        loadouts = self.store.get_document("loadouts/loadouts.yml")["Loadouts"]
        self.assertEqual(loadouts[0]["Equipment"][0]["ItemId"], "impuls_thruster")

    def test_export_failure_leaves_authored_data_and_revision_unchanged(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        with patch.object(Path, "write_bytes", side_effect=OSError("disk full")):
            with self.assertRaises(DesignerError) as error:
                self.commit(snapshot, [ship])
        self.assertEqual(error.exception.status_code, 500)
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(self.store.list_exports(), [])
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_interrupted_commit_after_publication_recovers_data_and_version(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        original_rename = Path.rename

        def interrupted_rename(source, target):
            original_rename(source, target)
            raise OSError("interrupted")

        with patch.object(Path, "rename", interrupted_rename):
            with self.assertRaises(DesignerError):
                self.commit(snapshot, [ship])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 180)
        self.assertEqual(self.store.status()["last_export"], "6.1")
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"] + 1)

    def test_restore_keeps_history_and_next_export_advances(self):
        self.store.export()
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        self.commit(snapshot, [ship])
        current = self.store.snapshot()
        restored = self.store.restore("game_data_v6.1", current["database_id"], current["revision"])
        self.assertEqual(restored["revision"], current["revision"] + 1)
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(len(self.store.list_exports()), 2)
        result = self.store.export()
        self.assertEqual(result["version"], "6.3")
        for source in (self.exports / "game_data_v6.1").rglob('*.yml'):
            self.assertEqual(source.read_bytes().replace(b'Version: "6.1"', b'Version: "6.3"'), (self.exports / "game_data_v6.3" / source.relative_to(self.exports / "game_data_v6.1")).read_bytes())
        with self.assertRaises(DesignerError):
            self.commit(current, [ship])

    def test_restore_unverified_export_validates_data_and_advances_version_floor(self):
        self.store.export()
        shutil.copytree(self.exports / "game_data_v6.1", self.exports / "game_data_v6.20")
        snapshot = self.store.snapshot()
        options = self.store.restore_options()
        self.assertEqual(options[0]["version"], "6.20")
        self.assertFalse(options[0]["verified_history"])
        path = self.exports / "game_data_v6.20" / "config/ships/ship_definitions.yml"
        original = path.read_bytes()
        path.write_text("Ships: []", encoding="utf-8")
        for directory in ("game_data_v6.20", "../game_data_v6.1"):
            with self.subTest(directory=directory), self.assertRaises(DesignerError):
                self.store.restore(directory, snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        path.write_bytes(original)
        self.store.restore("game_data_v6.20", snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.export()["version"], "6.21")

    def test_singleton_settings_can_be_drafted_and_validation_is_read_only(self):
        snapshot = self.store.snapshot()
        record = next(record for record in snapshot["records"] if record["id"] == "document:worlds/universe.yml")
        record["value"]["Seed"] = 321
        result = self.store.validate_document(record["document"], record["value"])
        self.assertTrue(result["valid"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.commit(snapshot, [record])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["Seed"], 321)

    def test_quality_validation_checks_catalogue_constraints_without_writes(self):
        path = "shard_quality_definitions.yml"
        original = self.store.get_document(path)
        identity = self.store.status()
        for slots, message in (([{"Tier": 1, "Slots": 1}, {"Tier": 1, "Slots": 2}], "duplicate"),
                               ([{"Tier": 2147483647, "Slots": 1}], "TierValues"),
                               ([{"Tier": 1, "Slots": 2147483647}, {"Tier": 2, "Slots": 1}], "capacity")):
            with self.subTest(slots=slots):
                value = self.store.get_document(path)
                value["ShardQualityDefinitions"][0]["ModifierSlots"] = slots
                result = self.store.validate_document(path, value)
                self.assertFalse(result["valid"])
                self.assertTrue(any(message in error for error in result["errors"]), result)
        self.assertEqual(self.store.get_document(path), original)
        self.assertEqual(self.store.status(), identity)
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_integer_tier_identity_and_draft_rename_preserve_reference_types(self):
        snapshot = self.store.snapshot()
        first = self.record(snapshot, 'equipment_tiers', 1)
        second = self.record(snapshot, 'equipment_tiers', 2)
        quality_before = self.store.get_document('shard_quality_definitions.yml')
        first['value']['Tier'] = 2
        second['value']['Tier'] = 1
        self.commit(snapshot, [first, second])
        current = self.store.snapshot()
        self.assertEqual(self.record(current, 'equipment_tiers', 2)['id'], first['id'])
        self.assertEqual(self.record(current, 'equipment_tiers', 1)['id'], second['id'])
        engine = self.store.get_document('items/engine.yml')['Items'][0]
        self.assertIs(type(engine['Tier']), int)
        self.assertEqual(engine['Tier'], 2)
        self.assertEqual(quality_before, self.store.get_document('shard_quality_definitions.yml'))
        tier = self.record(current, 'equipment_tiers', 2)
        tier['value']['ShardSlots'] = 1
        updated = self.store.update_record(tier['id'], tier['value'])
        self.assertIs(type(updated['key']), int)
        with self.assertRaises(DesignerError):
            self.store.delete_record(tier['id'])
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.record(self.store.snapshot(), 'equipment_tiers', 2)['id'], first['id'])


if __name__ == "__main__":
    unittest.main()
