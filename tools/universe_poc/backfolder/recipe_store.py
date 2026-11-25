"""Independent immutable libraries; legacy format-one data is never rewritten."""

import json
import re

from preset_store import PresetStore, digest, encode
from universe_settings import GENERATOR_VERSION

DEFAULT_IDS = {
    'orb_collection': '398829fe02475f66ba9c01b3a00d8c91',
    'universe_preset': '482b4b9e123f5a6a84134657b2dc06d8',
}


class RecipeStore(PresetStore):
    def __init__(self, root, kind, validator):
        if kind not in ('orb_collection', 'universe_preset', 'orb_preset'):
            raise ValueError('Unknown recipe library kind')
        super().__init__(root)
        self.kind = kind
        self.validator = validator

    def is_read_only(self, identity):
        return identity == DEFAULT_IDS.get(self.kind)

    def require_writable(self, identity, name=None):
        if self.is_read_only(identity):
            raise ValueError('Default is read-only. Use Save As with a different name to customize it.')
        if isinstance(name, str) and name.strip().casefold() == 'default':
            raise ValueError('The name Default is reserved. Choose a different name for your copy.')

    def write(self, preset, relative, data, immutable=True):
        if self.is_read_only(preset) and self.path(preset, 'preset.json').exists():
            self.require_writable(preset)
        return super().write(preset, relative, data, immutable=immutable)

    def install_default(self, name, content, files):
        identity = DEFAULT_IDS.get(self.kind)
        if self.path(identity, 'preset.json').exists():
            return
        if name != 'Default':
            raise ValueError('Bundled default must be named Default')
        self.validator(content)
        for relative, data in files.items():
            self.write(identity, relative, data)
        self._save(identity, name, content)

    def save(self, identity, name, content):
        self.require_writable(identity, name)
        return self._save(identity, name, content)

    def _save(self, identity, name, content):
        revision = self.save_revision(identity, name, content)
        self.write(identity, 'preset.json', encode({'format_version': 2, 'kind': self.kind,
                   'id': identity, 'name': name, 'current_revision': revision}), immutable=False)
        return revision

    def save_revision(self, identity, name, content):
        """Install an immutable revision without changing an existing selection."""
        if not isinstance(name, str) or not name.strip() or len(name) > 120:
            raise ValueError('A library entry requires a name of 1..120 characters')
        self.validator(content)
        manifest = {'format_version': 2, 'kind': self.kind, 'name': name, 'content': content}
        data = encode(manifest)
        revision = digest(data)
        self.write(identity, f'revisions/{revision}.json', data)
        return revision

    def _header(self, identity):
        header = json.loads(self.path(identity, 'preset.json').read_bytes())
        if (header.get('format_version') != 2 or header.get('kind') != self.kind
                or header.get('id') != identity):
            raise ValueError('Incompatible recipe library header')
        if not isinstance(header.get('name'), str) or not header['name'].strip() or len(header['name']) > 120:
            raise ValueError('Invalid recipe library name')
        if not isinstance(header.get('current_revision'), str) or not re.fullmatch(r'[a-f0-9]{64}', header['current_revision']):
            raise ValueError('Invalid current revision ID')
        return header

    def load(self, identity, revision=None):
        header = self._header(identity)
        if revision is None:
            revision = header['current_revision']
        if not isinstance(revision, str) or not re.fullmatch(r'[a-f0-9]{64}', revision):
            raise ValueError('Invalid revision ID')
        data = self.path(identity, f'revisions/{revision}.json').read_bytes()
        if digest(data) != revision:
            raise ValueError('Altered revision manifest')
        manifest = json.loads(data)
        if manifest.get('format_version') != 2 or manifest.get('kind') != self.kind:
            raise ValueError('Incompatible recipe library format')
        if not isinstance(manifest.get('name'), str) or not manifest['name'].strip() or len(manifest['name']) > 120:
            raise ValueError('Invalid revision name')
        if revision == header['current_revision'] and manifest['name'] != header['name']:
            raise ValueError('Header name does not match the current revision')
        self.validator(manifest['content'])
        return manifest

    def copy_revision(self, identity, revision, destination, name):
        self.require_writable(destination, name)
        content = self.load(identity, revision)['content']
        attribution = self.path(identity, 'attribution/LICENSE.PixelPlanets')
        if attribution.is_file():
            self.write(destination, 'attribution/LICENSE.PixelPlanets', attribution.read_bytes())
        self.copy_previews(identity, destination)
        return self.save(destination, name, content)

    def preview_manifest(self, identity):
        path = self.path(identity, 'previews/manifest.json')
        if not path.is_file():
            return None
        manifest = json.loads(path.read_bytes())
        samples = manifest.get('samples')
        if not isinstance(samples, list):
            raise ValueError('Invalid collection preview manifest')
        seen = set()
        for sample in samples:
            seed = sample.get('preview_world_seed', manifest.get('preview_world_seed'))
            if type(seed) is not int or not 0 <= seed < 2**53:
                raise ValueError('Invalid preview world seed')
            name = sample['file']
            image = self.path(identity, 'previews/' + name)
            if image.suffix != '.png' or name in seen:
                raise ValueError('Invalid or duplicate collection preview reference')
            seen.add(name)
            checksum = sample['sha256']
            if not isinstance(checksum, str) or not re.fullmatch(r'[a-f0-9]{64}', checksum):
                raise ValueError('Invalid collection preview checksum')
            if digest(image.read_bytes()) != checksum:
                raise ValueError('Altered collection preview image')
        return manifest

    def copy_previews(self, identity, destination):
        self.require_writable(destination)
        try:
            manifest = self.preview_manifest(identity)
        except (OSError, ValueError, KeyError, TypeError):
            return
        if manifest is None:
            return
        for sample in manifest['samples']:
            relative = 'previews/' + sample['file']
            self.write(destination, relative, self.path(identity, relative).read_bytes())
        self.write(destination, 'previews/manifest.json', encode(manifest))

    def merge_previews(self, identity, samples):
        self.require_writable(identity)
        try:
            previous = self.preview_manifest(identity)
        except (OSError, ValueError, KeyError, TypeError):
            previous = None
        index = {}
        if previous is not None:
            for sample in previous['samples']:
                sample['preview_world_seed'] = sample.get('preview_world_seed', previous.get('preview_world_seed'))
                index[sample['file']] = sample
        for sample, data in samples:
            if digest(data) != sample['sha256']:
                raise ValueError('Preview checksum changed before publication')
            self.write(identity, 'previews/' + sample['file'], data)
            index[sample['file']] = sample
        self.write(identity, 'previews/manifest.json', encode({'samples': list(index.values())}), immutable=False)

    def list_entries(self):
        entries = []
        for path in sorted(self.root.glob('*/preset.json')):
            identity = path.parent.name
            header = self._header(identity)
            header['read_only'] = self.is_read_only(identity)
            if self.kind == 'universe_preset':
                raw = self.path(identity, f"revisions/{header['current_revision']}.json").read_bytes()
                content = json.loads(raw).get('content', {})
                if isinstance(content, dict) and content.get('generator_version') != GENERATOR_VERSION:
                    continue
                if digest(raw) != header['current_revision']:
                    raise ValueError('Altered revision manifest')
            self.load(identity, header['current_revision'])
            header['revisions'] = [item.stem for item in sorted(path.parent.joinpath('revisions').glob('*.json'))
                                   if re.fullmatch(r'[a-f0-9]{64}', item.stem)]
            entries.append(header)
        return entries
