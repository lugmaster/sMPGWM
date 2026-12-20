"""Validate all authored game data, including domain rules beyond schema/reference checks.

Install tools/gameplay-validation-requirements.txt, then run this file from any directory.
"""
from pathlib import Path
import sys
import math

if __package__ in (None, ''):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tools.game_data_designer.catalog import describe_entities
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
    for ship in documents['ship_definitions.yml']['Ships']:
        name = ship['Name']
        if not math.isfinite(ship['Health']) or ship['Health'] <= 0:
            errors.append(f'ships:{name}: health must be positive and finite')
        for field, value in {'Mass': ship['Mass'], **ship['StatModifiers']}.items():
            if not math.isfinite(value) or abs(value) > 3.4028234663852886e38:
                errors.append(f'ships:{name}: {field} must be a finite float-representable value')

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
