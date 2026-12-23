"""Bundled pickup artwork and immutable, separately staged user uploads."""

from io import BytesIO
import re
import uuid

from PIL import Image

from .catalog import CATEGORY_DOCUMENT
from .errors import DesignerError


BUNDLED = 'res://assets/world/item_drops/'
LOOSE = 'user://item_drops/'
MAX_BYTES = 4 * 1024 * 1024
MAX_DIMENSION = 1024
_BASENAME = re.compile(r'[^/\\:*?"<>|\x00-\x1f\x7f-\x9f]+\.[pP][nN][gG]')
_PACK = re.compile(r'[a-zA-Z0-9_-]+')


def _validate_path(path):
    if path.startswith(BUNDLED) and _BASENAME.fullmatch(path[len(BUNDLED):]):
        return
    if path.startswith(LOOSE):
        pack, _, filename = path[len(LOOSE):].partition('/')
        if _PACK.fullmatch(pack) and _BASENAME.fullmatch(filename):
            return
    raise DesignerError(f'Invalid pickup PNG path: {path}', 422)


def _validate_png(raw):
    if len(raw) > MAX_BYTES:
        raise DesignerError('Pickup PNG exceeds 4 MiB', 413)
    # Pillow's verify() stops before reading the IEND checksum.
    if not raw.endswith(b'\x00\x00\x00\x00IEND\xaeB\x60\x82'):
        raise DesignerError('Invalid pickup PNG', 422)
    try:
        with Image.open(BytesIO(raw), formats=['PNG']) as image:
            if max(image.size) > MAX_DIMENSION:
                raise DesignerError('Pickup PNG exceeds 1024 pixels per axis', 422)
            image.verify()
        with Image.open(BytesIO(raw), formats=['PNG']) as image:
            image.load()
    except (OSError, ValueError, SyntaxError, Image.DecompressionBombError) as error:
        raise DesignerError('Invalid pickup PNG', 422) from error


def _paths(categories):
    yield 'DefaultDropTexturePath', categories['DefaultDropTexturePath']
    for category in categories['Categories']:
        if 'DropTexturePath' in category:
            yield category['Id'], category['DropTexturePath']
        for group in category.get('DropGroups', []):
            if 'DropTexturePath' in group:
                yield category['Id'], group['DropTexturePath']


def _read_file(root, relative):
    asset = root / relative
    try:
        if not asset.is_file() or root.is_symlink() or asset.resolve().as_posix() != (root.resolve() / relative).as_posix():
            return None
        with asset.open('rb') as stream:
            raw = stream.read(MAX_BYTES + 1)
    except OSError as error:
        raise DesignerError(f'Cannot read pickup PNG: {relative}', 422) from error
    _validate_png(raw)
    return raw


class DropTextures:
    def __init__(self, database, bundled, loose=None):
        self._db = database
        self._bundled = bundled
        self._loose = loose

    def paths(self):
        names = [BUNDLED + path.name for path in self._bundled.glob('*')
                 if _BASENAME.fullmatch(path.name) and not path.is_symlink() and path.is_file()]
        if self._db is not None:
            names.extend(row[0] for row in self._db.execute('SELECT path FROM drop_textures'))
        return sorted(names)

    def read(self, path):
        _validate_path(path)
        raw = None
        if path.startswith(BUNDLED):
            raw = _read_file(self._bundled, path[len(BUNDLED):])
        elif self._db is not None:
            row = self._db.execute('SELECT png FROM drop_textures WHERE path = ?', (path,)).fetchone()
            if row:
                raw = row[0]
        elif self._loose is not None:
            raw = _read_file(self._loose, path[len(LOOSE):])
        if raw is not None:
            return raw
        raise DesignerError(f'Missing pickup PNG: {path}', 404)

    def stage(self, path, raw, *, upload=False):
        _validate_path(path)
        if not path.startswith(LOOSE):
            raise DesignerError('Only user pickup PNGs can be staged', 422)
        _validate_png(raw)
        existing = self._db.execute('SELECT path, png FROM drop_textures WHERE folded_path = ?',
                                    (path.casefold(),)).fetchone()
        if existing:
            if existing[0] == path and existing[1] == raw:
                return path
            if not upload:
                raise DesignerError(f'Bundle conflicts with a staged pickup PNG: {path}', 409)
            path = f'{path[:-4]}-{uuid.uuid4().hex[:12]}.png'
        self._db.execute('INSERT INTO drop_textures VALUES (?, ?, ?)', (path, path.casefold(), raw))
        return path

    def referenced_files(self, documents):
        files = {}
        seen = set()
        if CATEGORY_DOCUMENT in documents:
            for owner, path in _paths(documents[CATEGORY_DOCUMENT]):
                if path in seen:
                    continue
                seen.add(path)
                try:
                    raw = self.read(path)
                except DesignerError as error:
                    raise DesignerError(f'{CATEGORY_DOCUMENT}: {owner}: {error}', 422) from error
                if path.startswith(LOOSE):
                    files[path.removeprefix('user://')] = raw
        return files
