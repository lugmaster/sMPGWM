import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.ability_mod import export_ability_mod
from tools.game_data_designer.yaml_io import at_pointer, parse_yaml


SEED = Path(os.environ.get("DESIGNER_SEED", Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/game_data"))


class DesignerBackendTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.database = self.root / "designer.sqlite3"
        self.exports = self.root / "exports"
        self.store = Store(self.database, SEED, self.exports)

    def tearDown(self):
        self.store.close()
        self.temporary.cleanup()

    def commit(self, snapshot, records):
        return self.store.commit_drafts(snapshot["database_id"], snapshot["revision"],
                                       [{"id": record["id"], "value": record["value"]} for record in records])

    @staticmethod
    def record(snapshot, kind, key):
        return next(record for record in snapshot["records"] if record["kind"] == kind and record["key"] == key)

    def test_snapshot_contains_schemas_singletons_and_resolvable_relations(self):
        snapshot = self.store.snapshot()
        self.assertEqual(len(snapshot["documents"]), 56)
        self.assertTrue(all(document["schema"] for document in snapshot["documents"]))
        records = {record["id"]: record for record in snapshot["records"]}
        self.assertIn("document:worlds/universe.yml", records)
        self.assertIn("document:trading_policy.yml", records)
        for relation in snapshot["references"]:
            self.assertEqual(at_pointer(records[relation["source_id"]]["value"], relation["pointer"]),
                             records[relation["target_id"]]["key"])

    def test_create_makes_old_commit_stale_without_losing_drafts(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        new_ship = dict(ship["value"], Name="new_ship")
        self.store.create_record("ship_definitions.yml", new_ship)
        ship["value"]["Health"] = 999
        with self.assertRaises(DesignerError) as error:
            self.commit(snapshot, [ship])
        self.assertEqual(error.exception.status_code, 409)
        self.assertIn("Stale data found", str(error.exception))
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_enemy_creation_edit_and_resource_rename_export_together(self):
        snapshot = self.store.snapshot()
        alien = self.record(snapshot, 'enemies', 'alien_fighter')
        self.assertEqual(alien['document'], 'enemies.yml')
        bundled = parse_yaml((SEED / 'entities/enemies.yml').read_bytes())['Enemies']
        self.assertEqual(alien['value']['Mass'], next(row['Mass'] for row in bundled if row['Name'] == 'alien_fighter'))
        self.assertFalse(any(row['kind'] in ('ships', 'loadouts') and row['key'] == 'alien_fighter'
                             for row in snapshot['records']))
        self.store.create_record('enemies.yml', dict(alien['value'], Name='scout',
                                 Abilities=[{'Costs': [], 'AbilityId': 'shieldCapacityBoost', 'CooldownMs': 10000}]))
        snapshot = self.store.snapshot()
        scout = self.record(snapshot, 'enemies', 'scout')
        scout['value']['Mass'] = 85.5
        scout['value']['Weapon'].update(SupplyMode='Ammunition', AmmoCapacity=7, ReloadDuration=900)
        scout['value']['Abilities'][0]['CooldownMs'] = 2500
        ability = self.record(snapshot, 'abilities', scout['value']['Abilities'][0]['AbilityId'])
        ability['value']['Id'] = 'renamedBoost'
        resource = self.record(snapshot, 'items', scout['value']['Drops'][0]['ItemId'])
        resource['value']['Id'] = 'renamed_resource'
        result = self.commit(snapshot, [scout, resource, ability])
        exported = parse_yaml((self.exports / result['export']['directory'] / 'enemies.yml').read_bytes())
        self.assertEqual(exported['Enemies'], self.store.get_document('enemies.yml')['Enemies'])
        original = next(row for row in exported['Enemies'] if row['Name'] == 'alien_fighter')
        self.assertEqual(original['Weapon'], alien['value']['Weapon'])
        saved = next(row for row in exported['Enemies'] if row['Name'] == 'scout')
        self.assertEqual(saved['Mass'], 85.5)
        self.assertEqual(saved['Weapon'], scout['value']['Weapon'])
        self.assertEqual(saved['Abilities'][0], {'Costs': [], 'AbilityId': 'renamedBoost', 'CooldownMs': 2500})
        self.assertEqual(saved['Drops'][0]['ItemId'], 'renamed_resource')

    def test_shared_ship_presentation_rename_updates_ships_and_enemies_only(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, 'ships', 'fighter')
        enemy = self.record(snapshot, 'enemies', 'alien_fighter')
        profile = self.record(snapshot, 'ship_presentations', ship['value']['PresentationId'])
        enemy['value']['PresentationId'] = profile['key']
        profile['value']['Id'] = 'shared_fighter'
        result = self.commit(snapshot, [enemy, profile])
        folder = self.exports / result['export']['directory']
        profiles = parse_yaml((folder / 'ship_presentations.yml').read_bytes())['ShipPresentations']
        self.assertIn(profile['value'], profiles)
        for record in (ship, enemy):
            exported = parse_yaml((folder / record['document']).read_bytes())
            self.assertEqual(dict(record['value'], PresentationId='shared_fighter'), at_pointer(exported, record['pointer']))

    def test_renaming_station_presentation_shared_explosion_and_sound_updates_exports(self):
        snapshot = self.store.snapshot()
        station = self.record(snapshot, 'stations', 'trading_station')
        profile = self.record(snapshot, 'space_station_presentations', station['value']['PresentationId'])
        ship = self.record(snapshot, 'ship_presentations', 'fighter')
        explosion = self.record(snapshot, 'explosions', profile['value']['ExplosionId'])
        sound = self.record(snapshot, 'sound_effects', explosion['value']['SoundId'])
        ship['value']['ExplosionId'] = explosion['key']
        profile['value']['Id'] = 'updated_station'
        explosion['value']['Id'] = 'shared_blast'
        sound['value']['Id'] = 'loud_blast'
        result = self.commit(snapshot, [ship, profile, explosion, sound])
        folder = self.exports / result['export']['directory']
        stations = parse_yaml((folder / station['document']).read_bytes())['SpaceStations']
        self.assertTrue(all(row['PresentationId'] == 'updated_station' for row in stations))
        for record in (profile, ship):
            exported = parse_yaml((folder / record['document']).read_bytes())
            self.assertEqual('shared_blast', at_pointer(exported, record['pointer'])['ExplosionId'])
        explosions = parse_yaml((folder / explosion['document']).read_bytes())
        self.assertEqual('loud_blast', at_pointer(explosions, explosion['pointer'])['SoundId'])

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
        profiles = parse_yaml((folder / 'weapon_presentations.yml').read_bytes())['WeaponPresentations']
        self.assertIn(renamed['value'], profiles)
        for record, path in ((item, ['PresentationId']), (enemy, ['Weapon', 'PresentationId'])):
            document = parse_yaml((folder / record['document']).read_bytes())
            self.assertEqual('blue_smg', at_pointer(document, record['pointer'] + path))

    def test_projectile_sprite_edits_survive_export(self):
        snapshot = self.store.snapshot()
        heavy = self.record(snapshot, 'weapon_presentations', 'heavy_canon_standard')
        heavy['value']['Projectile'].update(TexturePath='res://custom/flight.png', Region=[4, 8, 128, 64],
                                            Columns=4, Rows=2, FrameCount=7, FramesPerSecond=24, Offset=[-3, 1])
        heavy['value']['ProjectileShaderPath'] = 'res://custom/glow.gdshader'
        result = self.commit(snapshot, [heavy])
        path = self.exports / result['export']['directory'] / 'weapon_presentations.yml'
        self.assertIn(heavy['value'], parse_yaml(path.read_bytes())['WeaponPresentations'])

    def test_modded_runtime_and_drone_references_survive_rename_and_export(self):
        folder = export_ability_mod(self.store)
        snapshot = self.store.snapshot()

        def exported(kind, key):
            record = self.record(snapshot, kind, key)
            return at_pointer(parse_yaml((folder / record['document']).read_bytes()), record['pointer'])

        loadout = exported('loadouts', 'starter')
        self.assertEqual(loadout['Equipment'][-1]['RuntimeIds'], [None, 'custom_medic_program', None])
        self.assertEqual(loadout['SelectedAbilities'][1]['Key'], 'custom_medic_widget')
        self.assertEqual(exported('inventories', 'empty')['Items'][0]['ItemId'], 'custom_medic_widget')
        self.assertEqual(exported('items', 'custom_medic_widget')['Targets'], ['Allied', 'Neutral'])
        for key in ('custom_medic_program', 'custom_medic_widget'):
            skill = dict(AbilityId='custom_raiseHealth', CooldownMs=1500, Costs=[dict(StatId='energy_storage', Amount=10)])
            self.assertEqual(exported('items', key)['Abilities'], [skill])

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
            document = parse_yaml((folder / record['document']).read_bytes())
            self.assertEqual(at_pointer(document, record['pointer']), record['value'])

    def test_flight_projectile_and_launch_presentation_renames(self):
        snapshot = self.store.snapshot()
        records = [self.record(snapshot, 'flights', 'unguided'), self.record(snapshot, 'projectiles', 'empBall'),
                   self.record(snapshot, 'weapon_presentations', 'emp_ball')]
        for record in records:
            record['value']['Id'] = 'custom_' + record['key']
        self.commit(snapshot, records)
        snapshot = self.store.snapshot()
        effect = self.record(snapshot, 'effects', 'disruptiveExplosion')['value']
        self.assertEqual(effect['ProjectileId'], 'custom_empBall')
        self.assertEqual(effect['PresentationId'], 'custom_emp_ball')
        for key in ('custom_empBall', 'heavy_canon_standard'):
            self.assertEqual(self.record(snapshot, 'projectiles', key)['value']['FlightId'], 'custom_unguided')

    def test_tool_presentation_renames_do_not_change_weapon_references(self):
        snapshot = self.store.snapshot()
        base = self.record(snapshot, 'tool_presentations', 'shader')
        profile = dict(base['value'], Id='custom_beam', PulseSoundPath='res://audio/pulse.wav',
                       MiningColor=[0.6, 0.3, 0.8])
        self.store.create_record('weapon_presentations.yml', profile, 'ToolPresentations')
        snapshot = self.store.snapshot()
        beam = self.record(snapshot, 'tool_presentations', 'custom_beam')
        self.assertEqual(profile, beam['value'])
        tool = self.record(snapshot, 'tool_presentations', 'shader')
        tool['value']['Id'] = 'blue_beam'
        self.commit(snapshot, [tool])
        current = self.store.snapshot()
        for key in ('mining_laser_mk1', 'repairing_laser_mk1'):
            self.assertEqual('blue_beam', self.record(current, 'items', key)['value']['PresentationId'])
        self.assertEqual('smg_standard', self.record(current, 'items', 'vulcan_mk1')['value']['PresentationId'])

    def test_commit_saves_all_drafts_in_one_minor_export(self):
        self.store.export()
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "ships", "fighter")
        second = self.record(snapshot, "ships", "fighter_m")
        first["value"]["Health"] = 180
        second["value"]["Health"] = 190
        result = self.commit(snapshot, [first, second])
        self.assertEqual(result["export"]["version"], "4.2")
        self.assertEqual(result["revision"], snapshot["revision"] + 1)
        self.assertEqual([ship["Health"] for ship in self.store.get_document("ship_definitions.yml")["Ships"][:2]], [180, 190])

    def test_invalid_draft_rolls_back_every_record_and_version(self):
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
        self.assertEqual(self.store.status()["last_export"], "4.1")
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"] + 1)

    def test_restore_keeps_history_and_next_export_advances(self):
        self.store.export()
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        self.commit(snapshot, [ship])
        current = self.store.snapshot()
        restored = self.store.restore("game_data_v4.1", current["database_id"], current["revision"])
        self.assertEqual(restored["revision"], current["revision"] + 1)
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(len(self.store.list_exports()), 2)
        result = self.store.export()
        self.assertEqual(result["version"], "4.3")
        for source in (self.exports / "game_data_v4.1").rglob('*.yml'):
            self.assertEqual(source.read_bytes().replace(b'Version: "4.1"', b'Version: "4.3"'), (self.exports / "game_data_v4.3" / source.relative_to(self.exports / "game_data_v4.1")).read_bytes())
        with self.assertRaises(DesignerError):
            self.commit(current, [ship])

    def test_restore_copied_export_sets_version_floor(self):
        self.store.export()
        shutil.copytree(self.exports / "game_data_v4.1", self.exports / "game_data_v4.20")
        snapshot = self.store.snapshot()
        options = self.store.restore_options()
        self.assertEqual(options[0]["version"], "4.20")
        self.assertFalse(options[0]["verified_history"])
        self.store.restore("game_data_v4.20", snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.export()["version"], "4.21")

    def test_invalid_restore_does_not_change_data(self):
        self.store.export()
        snapshot = self.store.snapshot()
        path = self.exports / "game_data_v4.1" / "ship_definitions.yml"
        path.write_text("Ships: []", encoding="utf-8")
        with self.assertRaises(DesignerError):
            self.store.restore("game_data_v4.1", snapshot["database_id"], snapshot["revision"])
        with self.assertRaises(DesignerError):
            self.store.restore("../game_data_v4.1", snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])

    def test_singleton_settings_can_be_drafted_and_validation_is_read_only(self):
        snapshot = self.store.snapshot()
        record = next(record for record in snapshot["records"] if record["id"] == "document:worlds/universe.yml")
        record["value"]["Seed"] = 321
        result = self.store.validate_document(record["document"], record["value"])
        self.assertTrue(result["valid"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.commit(snapshot, [record])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["Seed"], 321)

    def test_database_identity_survives_restart(self):
        identity = self.store.snapshot()["database_id"]
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.snapshot()["database_id"], identity)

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

    def test_old_authoring_database_is_rejected_without_migration(self):
        for marker in ('1', '3', '3-upgrades', '3-enemies', '3-enemy-mass', '3-enemy-supply', '3-weapon-presentations',
                       '3-station-presentations', '4'):
            self.store._db.execute("UPDATE metadata SET value = ? WHERE key = 'initialized'", (marker,))
            with self.assertRaisesRegex(DesignerError, 'Unsupported authoring database format'):
                Store(self.database, SEED, self.exports)

    def test_old_export_folders_are_not_offered_or_restored(self):
        self.store.export()
        shutil.copytree(self.exports / 'game_data_v4.1', self.exports / 'game_data_v3.9')
        snapshot = self.store.snapshot()
        self.assertEqual([o['version'] for o in self.store.restore_options()], ['4.1'])
        with self.assertRaises(DesignerError):
            self.store.restore('game_data_v3.9', snapshot['database_id'], snapshot['revision'])


if __name__ == "__main__":
    unittest.main()
