"""Author reusable orb presets and pinned collections for universe generation."""

from copy import deepcopy
import json
from pathlib import Path
import subprocess
import uuid

from .collection_catalogue import BODY_ROLES, SIZES, read_types
from .collection_renderer import source_fingerprint, subprocess_options
from .orb_model import SEED_POLICY, color_identity, coverage, orb_revision, validate_collection, validate_orb
from .preset_store import digest, encode
from .recipe_store import DEFAULT_IDS, RecipeStore

ROOT = Path(__file__).resolve().parent
DEFAULT_COLLECTION_ID = DEFAULT_IDS['orb_collection']


def renderer_provenance(defaults):
    source = Path(defaults.get('source_project', ''))
    engine = Path(defaults.get('godot_executable', ''))
    if not engine.is_file() or not (source / 'Planets/Planet.gd').is_file():
        raise ValueError('Configure godot_executable and source_project to author new renderer recipes')
    upstream = source_fingerprint(source)
    adapter = digest(encode({name: digest((ROOT / 'godot_adapter' / name).read_bytes())
                             for name in ('render_sprites.gd', 'project.godot')}))
    version = subprocess.check_output([str(engine), '--version'], text=True, timeout=30,
                                      **subprocess_options()).strip()
    return {'engine_version': version, 'upstream_fingerprint': upstream, 'adapter_fingerprint': adapter,
            'renderer_fingerprint': digest(encode([upstream, adapter, version]))}


class RecipeService:
    def __init__(self, root, defaults):
        self.root = Path(root).resolve()
        self.defaults = deepcopy(defaults)
        self.types = json.loads((ROOT / 'collection_types.json').read_bytes())
        source = Path(defaults.get('source_project', ''))
        if (source / 'Planets/Planet.gd').is_file():
            self.types = read_types(source)
        for scene in self.types:
            scene['roles'] = list(BODY_ROLES)
        self.catalogue = {item['id']: item for item in self.types}
        self.collections = RecipeStore(self.root / 'orb_collections', 'orb_collection', self.validate_collection)
        self.orbs = RecipeStore(self.root / 'orb_presets', 'orb_preset', self.validate_individual)
        self._provenance = None
        self.install_defaults()

    def validate_collection(self, content):
        validate_collection(content, self.catalogue)

    def install_defaults(self):
        store = self.collections
        if store.path(DEFAULT_COLLECTION_ID, 'preset.json').exists():
            return
        bundled = json.loads((ROOT / 'defaults/orb_collection.json').read_bytes())
        files = {'attribution/LICENSE.PixelPlanets': (ROOT / 'defaults/LICENSE.PixelPlanets').read_bytes()}
        previews = ROOT / 'defaults/previews'
        for path in sorted(previews.rglob('*')):
            if path.is_file():
                files['previews/' + path.relative_to(previews).as_posix()] = path.read_bytes()
        store.install_default(bundled['name'], bundled['content'], files)

    def bootstrap(self):
        collections = self.collections.list_entries()
        for entry in collections:
            entry['readiness'] = self.load_collection(entry['id'], entry['current_revision'])['readiness']
        renderer = self.renderer_status()
        return {'orbs': self.orbs.list_entries(), 'types': deepcopy(self.types), 'collections': collections,
                'suggested_seed': self.defaults.get('seed', 1), 'default_collection_id': DEFAULT_COLLECTION_ID,
                'seed_policy': SEED_POLICY, 'renderer': renderer, 'renderer_identity': renderer.get('provenance')}


    def renderer_status(self):
        try:
            if self._provenance is None:
                self._provenance = renderer_provenance(self.defaults)
            return {'ready': True, 'error': None, 'provenance': deepcopy(self._provenance)}
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            return {'ready': False, 'error': str(error)}

    def _load(self, store, identity, revision):
        if revision is None:
            revision = json.loads(store.path(identity, 'preset.json').read_bytes())['current_revision']
        manifest = store.load(identity, revision)
        return {'id': identity, 'revision': revision, 'name': manifest['name'], 'content': manifest['content'],
                'read_only': store.is_read_only(identity)}

    def load_collection(self, identity, revision=None):
        result = self._load(self.collections, identity, revision)
        result['readiness'] = coverage(result['content'], self.catalogue)
        from .recipe_previews import attach_previews
        return attach_previews(self.collections, result, '/editor/recipe-collection-assets')

    def retain_previews(self, saved, jobs):
        from .recipe_previews import retain_job_previews
        try:
            retain_job_previews(self.root, self.collections, saved, jobs)
        except (OSError, ValueError, KeyError, TypeError) as error:
            result = self.load_collection(saved['id'], saved['revision'])
            result['preview_error'] = str(error)
            return result
        return self.load_collection(saved['id'], saved['revision'])

    def collection_asset(self, identity, relative):
        manifest = self.collections.preview_manifest(identity)
        if manifest is not None:
            for sample in manifest['samples']:
                if relative == 'previews/' + sample['file']:
                    return self.collections.path(identity, relative)
        raise FileNotFoundError('Unknown collection preview asset')


    def normalize_collection(self, content):
        if not isinstance(content, dict):
            raise ValueError('Recipe content must be an object')
        result = deepcopy(content)
        result.setdefault('model_version', 2)
        result.setdefault('seed_policy', SEED_POLICY)
        colors, aliases = {}, {}
        incoming = result.get('colors', {})
        if not isinstance(incoming, (dict, list)) or not isinstance(result.get('orb_presets'), list):
            raise ValueError('Invalid recipe colors or members')
        iterable = incoming.items() if isinstance(incoming, dict) else enumerate(incoming)
        for key, color in iterable:
            if not isinstance(color, dict):
                raise ValueError('Color definitions must be objects')
            scene = self.catalogue[color['scene_type']]
            color.setdefault('format_version', 1)
            color.setdefault('slots', deepcopy(scene['slots']))
            color.setdefault('palette_groups', deepcopy(scene['palette_groups']))
            if not isinstance(color.get('rgba'), list) or any(not isinstance(value, str) for value in color['rgba']):
                raise ValueError('Colors must contain RGBA strings')
            color['rgba'] = [value.lower() + ('ff' if len(value) == 7 else '') for value in color['rgba']]
            identity = color_identity(color)
            aliases[str(key)] = identity
            if 'color_preset_id' in color:
                aliases[color['color_preset_id']] = identity
            color['color_preset_id'] = identity
            if identity not in colors:
                colors[identity] = color
        result['colors'] = colors
        for orb in result['orb_presets']:
            if not isinstance(orb, dict) or not isinstance(orb.get('construction'), dict):
                raise ValueError('Invalid orb recipe')
            orb.setdefault('orb_preset_id', uuid.uuid4().hex)
            orb.setdefault('model_version', 4)
            scene = self.catalogue[orb['scene_type']]
            orb['construction'].setdefault('palette_groups', deepcopy(scene['palette_groups']))
            if 'provenance' not in orb:
                if self._provenance is None:
                    self._provenance = renderer_provenance(self.defaults)
                orb['provenance'] = deepcopy(self._provenance)
            color_id = orb.get('color_preset_id')
            orb['color_preset_id'] = aliases.get(color_id, color_id)
            orb['revision'] = orb_revision(orb)
        self.validate_collection(result)
        return result

    def validate_individual(self, content):
        if not isinstance(content, dict) or content.get('model_version') != 2:
            raise ValueError('Individual presets require the version-two recipe schema')
        self.validate_collection(content)
        if len(content['orb_presets']) != 1:
            raise ValueError('An individual preset requires exactly one orb')
        validate_orb(content['orb_presets'][0], content['colors'], self.catalogue)

    def load_orb(self, identity, revision=None):
        result = self._load(self.orbs, identity, revision)
        if result['content']['orb_presets'][0]['orb_preset_id'] != identity:
            raise ValueError('Orb identity mismatch')
        from .recipe_previews import attach_previews
        return attach_previews(self.orbs, result, '/editor/recipe-orb-assets')

    def retain_orb_previews(self, saved, jobs):
        from .recipe_previews import retain_job_previews
        try:
            retain_job_previews(self.root, self.orbs, saved, jobs)
        except (OSError, ValueError, KeyError, TypeError) as error:
            result = self.load_orb(saved['id'], saved['revision'])
            result['preview_error'] = str(error)
            return result
        return self.load_orb(saved['id'], saved['revision'])

    def save_orb(self, name, content, identity=None, save_as=False):
        if type(save_as) is not bool:
            raise ValueError('save_as must be boolean')
        if not isinstance(content, dict):
            raise ValueError('Recipe content must be an object')
        content = deepcopy(content)
        if len(content['orb_presets']) != 1:
            raise ValueError('An individual preset requires exactly one orb')
        orb = content['orb_presets'][0]
        identity = uuid.uuid4().hex if save_as else (identity or orb['orb_preset_id'])
        if not save_as and orb['orb_preset_id'] != identity:
            raise ValueError('Orb identity mismatch')
        orb['orb_preset_id'] = identity
        orb['name'] = name
        color_id = orb.get('color_preset_id')
        if not isinstance(color_id, str) or color_id not in content['colors']:
            raise ValueError('Orb preset requires one saved color scheme')
        content['colors'] = {color_id: content['colors'][color_id]}
        content = self.normalize_collection(content)
        self.validate_individual(content)
        self.orbs.require_writable(identity, name)
        self.orbs.write(identity, 'attribution/LICENSE.PixelPlanets', (ROOT / 'defaults/LICENSE.PixelPlanets').read_bytes())
        revision = self.orbs.save(identity, name, content)
        return self.load_orb(identity, revision)

    def delete_orb(self, identity, revision):
        self.orbs.require_writable(identity)
        header = self.orbs._header(identity)
        if revision != header['current_revision']:
            raise ValueError('Orb preset changed. Refresh the library before deleting it.')
        source = self.orbs.path(identity, 'preset.json').parent
        archive = self.root / 'backfolder' / 'deleted_orb_presets'
        destination = archive / (identity + '-' + uuid.uuid4().hex)
        for path in (source, archive, destination):
            if path.resolve() != path or not path.is_relative_to(self.root) or path == self.root:
                raise ValueError('Orb deletion paths must stay inside the workshop without symbolic links')
        archive.mkdir(parents=True, exist_ok=True)
        if destination.exists():
            raise ValueError('Deleted preset archive already exists')
        source.rename(destination)
        return {'id': identity, 'name': header['name'], 'deleted': True}

    def pin_collection(self, content):
        """Own each immutable orb pin and assign collection-specific size flags."""
        result = self.normalize_collection(content)
        if result['model_version'] == 4:
            return result
        pins = []
        for orb in result['orb_presets']:
            validate_orb(orb, result['colors'], self.catalogue)
            owned = {'model_version': 2, 'seed_policy': SEED_POLICY,
                     'orb_presets': [deepcopy(orb)],
                     'colors': {orb['color_preset_id']: deepcopy(result['colors'][orb['color_preset_id']])}}
            manifest = {'format_version': 2, 'kind': 'orb_preset', 'name': orb['name'], 'content': owned}
            pins.append({'orb_preset_id': orb['orb_preset_id'], 'revision': digest(encode(manifest)),
                         'manifest': manifest})
        result['model_version'] = 4
        result['member_pins'] = pins
        result['member_sizes'] = {orb['orb_preset_id']: list(SIZES) for orb in result['orb_presets']}
        self.validate_collection(result)
        return result

    def validate_collection_submission(self, content, source_id=None, source_revision=None):
        """Admit reviewed source pins or saved library revisions at the HTTP boundary."""
        if not isinstance(content, dict):
            raise ValueError('Collection content must be an object')
        if source_id is None and source_revision is not None:
            raise ValueError('Choose an exact source collection ID and revision')
        source = None
        if source_id is not None:
            source = self.load_collection(source_id, source_revision)['content']
        if content.get('model_version', 2) == 2:
            normalized = self.normalize_collection(content)
            if not normalized['orb_presets']:
                return normalized
            if source is None:
                raise ValueError('Save individual orbs and explicitly add their saved revisions before saving a collection')
            original_orbs = {orb['orb_preset_id']: orb for orb in source['orb_presets']}
            for orb in normalized['orb_presets']:
                if original_orbs.get(orb['orb_preset_id']) != orb:
                    raise ValueError('Save individual orbs and explicitly add their saved revisions before saving a collection')
                color_id = orb['color_preset_id']
                if normalized['colors'][color_id] != source['colors'].get(color_id):
                    raise ValueError('A collection member must retain its saved color definitions')
            self.pin_collection(normalized)
            return normalized
        content = deepcopy(content)
        original_pins = {}
        if source is not None:
            recoverable = deepcopy(source)
            for pin in self.pin_collection(recoverable)['member_pins']:
                original_pins[pin['orb_preset_id']] = pin
        trusted_orbs = {}
        for index, pin in enumerate(content['member_pins']):
            trusted = original_pins.get(pin['orb_preset_id'])
            if trusted != pin:
                try:
                    manifest = self.orbs.load(pin['orb_preset_id'], pin['revision'])
                except FileNotFoundError as error:
                    raise ValueError('Collection member must pin an existing saved individual orb revision') from error
                trusted = {'orb_preset_id': pin['orb_preset_id'], 'revision': pin['revision'], 'manifest': manifest}
            if trusted != pin:
                raise ValueError('Collection member differs from its saved individual orb revision')
            # Browser JSON erases integral floats; restore the exact hashed server snapshot.
            content['member_pins'][index] = deepcopy(trusted)
            trusted_orbs[pin['orb_preset_id']] = trusted['manifest']['content']['orb_presets'][0]
        for index, orb in enumerate(content['orb_presets']):
            trusted = trusted_orbs.get(orb['orb_preset_id'])
            if trusted != orb:
                raise ValueError('Collection member differs from its saved individual orb revision')
            content['orb_presets'][index] = deepcopy(trusted)
        self.validate_collection(content)
        return content

    def add_collection_member(self, content, orb_id, revision, replace=False, collection_id=None, collection_revision=None):
        if type(replace) is not bool:
            raise ValueError('replace must be boolean')
        if revision is None:
            raise ValueError('Choose an exact saved orb revision')
        saved = self.load_orb(orb_id, revision)
        content = self.validate_collection_submission(content, collection_id, collection_revision)
        result = self.pin_collection(content)
        index = next((index for index, orb in enumerate(result['orb_presets'])
                      if orb['orb_preset_id'] == orb_id), None)
        if index is not None and not replace:
            raise ValueError('Orb already belongs to the collection; explicitly replace its pin')
        if index is None and replace:
            raise ValueError('Replace requires an existing member with the same semantic ID')
        orb = deepcopy(saved['content']['orb_presets'][0])
        manifest = self.orbs.load(orb_id, revision)
        pin = {'orb_preset_id': orb_id, 'revision': revision, 'manifest': manifest}
        if index is None:
            result['orb_presets'].append(orb)
            result['member_pins'].append(pin)
            result['member_sizes'][orb_id] = list(SIZES)
        else:
            result['orb_presets'][index] = orb
            result['member_pins'] = [pin if item['orb_preset_id'] == orb_id else item
                                     for item in result['member_pins']]
        result['colors'].update(deepcopy(saved['content']['colors']))
        self.validate_collection(result)
        return result

    def extract_orb(self, collection_id, collection_revision, orb_id, select_revision=False):
        if type(select_revision) is not bool:
            raise ValueError('select_revision must be boolean')
        if collection_revision is None:
            raise ValueError('Choose an exact source collection revision')
        source = self.load_collection(collection_id, collection_revision)
        orb = next((item for item in source['content']['orb_presets'] if item['orb_preset_id'] == orb_id), None)
        if orb is None:
            raise ValueError('Orb is not a member of this collection revision')
        content = {'model_version': 2, 'seed_policy': SEED_POLICY, 'orb_presets': [deepcopy(orb)],
                   'colors': {orb['color_preset_id']: deepcopy(source['content']['colors'][orb['color_preset_id']])}}
        for pin in source['content'].get('member_pins', []):
            if pin['orb_preset_id'] == orb_id:
                content = deepcopy(pin['manifest']['content'])
                break
        self.validate_individual(content)
        name = content['orb_presets'][0]['name']
        self.orbs.require_writable(orb_id, name)
        exists = self.orbs.path(orb_id, 'preset.json').exists()
        previous = self.orbs._header(orb_id)['current_revision'] if exists else None
        self.orbs.write(orb_id, 'attribution/LICENSE.PixelPlanets', (ROOT / 'defaults/LICENSE.PixelPlanets').read_bytes())
        if not exists or select_revision:
            revision = self.orbs.save(orb_id, name, content)
        else:
            revision = self.orbs.save_revision(orb_id, name, content)
        result = self.load_orb(orb_id, revision)
        from .recipe_previews import copy_matching_previews
        try:
            copy_matching_previews(self.collections, collection_id, self.orbs, result)
            result = self.load_orb(orb_id, revision)
        except (OSError, ValueError, KeyError, TypeError) as error:
            result['preview_error'] = str(error)
        result['imported'] = True
        result['current_changed'] = (not exists or select_revision) and revision != previous
        result['requires_selection'] = exists and not select_revision and revision != previous
        return result

    def save_collection(self, name, content, identity=None, save_as=False):
        if type(save_as) is not bool:
            raise ValueError('save_as must be boolean')
        if not isinstance(name, str) or not name.strip() or len(name) > 120:
            raise ValueError('A library entry requires a name of 1..120 characters')
        source_identity = identity
        identity = uuid.uuid4().hex if save_as or identity is None else identity
        self.collections.require_writable(identity, name)
        content = self.pin_collection(content)
        self.collections.write(identity, 'attribution/LICENSE.PixelPlanets', (ROOT / 'defaults/LICENSE.PixelPlanets').read_bytes())
        if save_as and source_identity is not None:
            self.collections.copy_previews(source_identity, identity)
        revision = self.collections.save(identity, name, content)
        result = self.load_collection(identity, revision)
        from .recipe_previews import copy_matching_previews
        for pin in content['member_pins']:
            try:
                copy_matching_previews(self.orbs, pin['orb_preset_id'], self.collections, result)
            except (OSError, ValueError, KeyError, TypeError):
                continue
        return self.load_collection(identity, revision)
