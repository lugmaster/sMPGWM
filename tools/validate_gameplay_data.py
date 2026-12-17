"""Validate all authored game data, including domain rules beyond schema/reference checks.

Install tools/gameplay-validation-requirements.txt, then run this file from any directory.
"""
from pathlib import Path
import sys
import math

if __package__ in (None, ''):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tools.game_data_designer.catalog import describe_entities, value_at
from tools.game_data_designer.validation import validate_documents
from tools.game_data_designer.yaml_io import parse_yaml


ROOT = Path(__file__).resolve().parents[1] / 'sMPGWM.Game/assets/game_data'


def read_documents(directory):
    return {path.relative_to(directory).as_posix(): parse_yaml(path.read_bytes())
            for path in sorted(directory.rglob('*.yml'))}


def validate(documents, schemas):
    errors = validate_documents(documents, schemas)
    if 'mass_classes.yml' not in documents:
        errors.append('Missing mass_classes.yml')
    if errors:
        return errors
    indices = {}
    for entity in describe_entities(documents):
        indices.setdefault(entity.kind, {})[entity.key] = value_at(documents[entity.document], entity.pointer)

    for name, ship in indices['ships'].items():
        if not math.isfinite(ship['Health']) or ship['Health'] <= 0:
            errors.append(f'ships:{name}: health must be positive and finite')
        for field, value in {'Mass': ship['Mass'], **ship['StatModifiers']}.items():
            if not math.isfinite(value) or abs(value) > 3.4028234663852886e38:
                errors.append(f'ships:{name}: {field} must be a finite float-representable value')

    for id, recipe in indices['recipes'].items():
        owner = f'recipes:{id}'
        output_id = recipe['Output']['ItemId']
        output = indices['items'].get(output_id)
        if output is not None:
            if output['CategoryId'] == 'resource':
                errors.append(f'{owner}: resources cannot be crafted')
            if output['CategoryId'] != recipe['CategoryId']:
                errors.append(f'{owner}: CategoryId must match the output item category')
        ingredients = set()
        for component in recipe['RequiredComponents']:
            item_id = component['ItemId']
            ingredient = indices['items'].get(item_id)
            if ingredient is not None and ingredient['CategoryId'] not in {'resource', 'material', 'product'}:
                errors.append(f'{owner}: required component {item_id} must be a resource, material, or product')
            if item_id in ingredients:
                errors.append(f'{owner}: duplicate required component {item_id}')
            ingredients.add(item_id)
            if item_id == output_id:
                errors.append(f'{owner}: output item cannot be a required component')

    return errors


def main():
    documents = read_documents(ROOT / 'entities')
    schemas = read_documents(ROOT / 'schemas')
    errors = validate(documents, schemas)
    if errors:
        print('\n'.join(errors))
        return 1
    count = len(describe_entities(documents))
    print(f'Validated {count} definitions across {len(documents)} documents, references, and graph cycles.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
