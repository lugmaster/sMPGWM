"""Import a Designer bundle into the development project without touching user data."""

import argparse
from pathlib import Path
import sys

import yaml

if __package__ in (None, ''):
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from tools.game_data_designer.catalog import bundle_path
from tools.game_data_designer.yaml_io import parse_yaml
from tools.validate_gameplay_data import ROOT, read_documents, validate


def import_bundle(bundle):
    entities = ROOT / 'entities'
    files = {}
    for target in entities.rglob('*.yml'):
        if target.resolve() != target:
            raise SystemExit(f'Linked entity file: {target}')
        document = target.relative_to(entities).as_posix()
        source = bundle / bundle_path(document)
        if not source.is_file() or source.resolve() != source:
            raise SystemExit(f'Missing or linked bundle file: {source}')
        files[document] = source.read_bytes()

    documents = {}
    for name, raw in files.items():
        try:
            documents[name] = parse_yaml(raw)
        except (ValueError, yaml.YAMLError) as error:
            raise SystemExit(f'{name}: {error}') from error
    drops = bundle / 'item_drops'
    errors = validate(documents, read_documents(ROOT / 'schemas'), drops)
    if errors:
        raise SystemExit('\n'.join(errors))
    for name, raw in files.items():
        (entities / name).write_bytes(raw)
    print(f'Imported {len(files)} documents from {bundle.name} into {entities}.')
    if drops.is_dir():
        print(f'Copy {drops} to user://item_drops/ for each installation, then restart the game.')
        print(f'Validate these files with python -B tools/validate_gameplay_data.py --item-drops "{drops}"')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bundle', type=Path)
    import_bundle(parser.parse_args().bundle.absolute())
