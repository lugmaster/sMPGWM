"""Create the same designer export for Python reference tests and the game loader."""

import json
from pathlib import Path
from tempfile import TemporaryDirectory

from tools.game_data_designer.catalog import bundle_path
from tools.game_data_designer.store import Store


def export_ability_mod(store):
    def record_for(snapshot, kind, key):
        return next(row for row in snapshot['records'] if row['kind'] == kind and row['key'] == key)

    def commit(snapshot, records):
        return store.commit_drafts(snapshot['database_id'], snapshot['revision'],
                                   [dict(id=row['id'], value=row['value']) for row in records])

    skill = dict(AbilityId='raiseHealth', CooldownMs=1500, Costs=[dict(StatId='energy_storage', Amount=10)])
    runtime = dict(Id='medic_program', CategoryId='psionic_runtime', DisplayName='Medic',
                   Description='Reusable field medicine', Mass=1, Abilities=[skill])
    drone = dict(runtime, Id='medic_widget', CategoryId='drone', StackLimit=20, Targets=['Allied', 'Neutral'],
                 EffectColor=[0.1, 0.9, 0.5])
    store.create_record('items/psionic_runtime.yml', runtime)
    store.create_record('items/consumable.yml', drone)
    snapshot = store.snapshot()
    loadout = record_for(snapshot, 'loadouts', 'starter')
    loadout['value']['Equipment'].append(dict(Slot='hightech_slot_1', ItemId='psionic_amplifier',
                                             RuntimeIds=[None, runtime['Id'], None]))
    loadout['value']['SelectedAbilities'] = [dict(Kind='Equipment', Key='hightech_slot_1', AbilityId='raiseHealth'),
                                            dict(Kind='Consumable', Key=drone['Id'], AbilityId='raiseHealth')]
    cargo = record_for(snapshot, 'inventories', 'empty')
    cargo['value']['Items'].append(dict(ItemId=drone['Id'], Quantity=7))
    commit(snapshot, [loadout, cargo])
    snapshot = store.snapshot()
    records = [record_for(snapshot, 'items', entry['Id']) for entry in (runtime, drone)]
    records.append(record_for(snapshot, 'abilities', 'raiseHealth'))
    for record in records:
        record['value']['Id'] = 'custom_' + record['key']
    result = commit(snapshot, records)
    return store.export_path / result['export']['directory']


if __name__ == '__main__':
    with TemporaryDirectory() as temp:
        seed = Path(__file__).resolve().parents[3] / 'sMPGWM.Game/assets/game_data'
        designer = Store(Path(temp) / 'data.sqlite3', seed, Path(temp) / 'exports')
        try:
            folder = export_ability_mod(designer)
            print(json.dumps({record['path']: (folder / bundle_path(record['path'])).read_text(encoding='utf-8-sig')
                              for record in designer.list_documents() if not record['is_schema']}))
        finally:
            designer.close()
