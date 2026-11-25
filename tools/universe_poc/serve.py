"""Local single-cluster editor: python serve.py --port 8765."""
import argparse
import json
import re
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import generation_settings
from generate import DEFAULTS, FUNCTIONS, SIZES, SYSTEM_SIZES, encode, generate
from texture_renderer import prepare_textures, texture_path
from workshop_server import WorkshopServer

ROOT = Path(__file__).resolve().parent


def collection(identity, revision=None):
    if not isinstance(identity, str) or not re.fullmatch('[a-f0-9]{32}', identity):
        raise ValueError('Invalid collection ID')
    folder = ROOT / 'orb_collections' / identity
    header = json.loads((folder / 'preset.json').read_bytes())
    if revision is None:
        revision = header['current_revision']
    if not isinstance(revision, str) or not re.fullmatch('[a-f0-9]{64}', revision):
        raise ValueError('Invalid revision')
    return json.loads((folder / 'revisions' / (revision + '.json')).read_bytes())['content']


class Handler(BaseHTTPRequestHandler):
    def reply(self, status, content, mime='application/json'):
        self.send_response(status)
        self.send_header('Content-Type', mime)
        self.send_header('Content-Length', str(len(content)))
        if mime == 'image/png':
            self.send_header('Cache-Control', 'public, max-age=31536000, immutable')
        self.end_headers()
        self.wfile.write(content)

    def do_GET(self):
        if self.path == '/editor':
            self.send_response(302)
            self.send_header('Location', '/editor/')
            self.send_header('Content-Length', '0')
            self.end_headers()
            return
        if self.path.startswith('/editor/'):
            self.editor_request()
            return
        if self.path == '/':
            self.reply(200, (ROOT / 'index.html').read_bytes(), 'text/html; charset=utf-8')
        elif self.path == '/LICENSE.PixelPlanets':
            self.reply(200, (ROOT / 'godot_adapter' / 'LICENSE.PixelPlanets').read_bytes(), 'text/plain; charset=utf-8')
        elif self.path == '/api/config':
            entries = [json.loads(p.read_bytes()) for p in sorted((ROOT / 'orb_collections').glob('*/preset.json'))]
            for entry in entries:
                folder = ROOT / 'orb_collections' / entry['id'] / 'revisions'
                entry['revisions'] = [path.stem for path in sorted(folder.glob('*.json'))
                                      if re.fullmatch('[a-f0-9]{64}', path.stem)]
            self.reply(200, encode({'collections': entries, 'defaults': DEFAULTS, 'sizes': SIZES,
                                   'system_sizes': SYSTEM_SIZES, 'functions': FUNCTIONS}))
        elif self.path == '/api/generation-settings':
            try:
                self.reply(200, encode({'presets': generation_settings.list_presets(ROOT)}))
            except (ValueError, OSError) as error:
                self.reply(500, encode({'error': str(error)}))
        elif re.fullmatch(r'/textures/[a-f0-9]{64}\.png', self.path):
            try:
                path = texture_path(ROOT, self.path.split('/')[-1][:-4])
                self.reply(200, path.read_bytes(), 'image/png')
            except (OSError, ValueError, KeyError):
                self.reply(404, encode({'error': 'Texture is missing or invalid. Generate the universe again.'}))
        else:
            self.reply(404, b'{}')

    def do_POST(self):
        if self.path == '/api/generation-settings':
            self.save_generation_settings()
            return
        if self.path.startswith('/editor/'):
            self.editor_request(write=True)
            return
        if self.path != '/api/generate':
            self.reply(404, b'{}')
            return
        try:
            length = int(self.headers.get('Content-Length', 0))
            if not 0 < length <= 16384:
                raise ValueError('Invalid request size')
            request = json.loads(self.rfile.read(length))
            result = generate(collection(request['collection'], request.get('collection_revision')),
                              request['settings'], request['seed'])
            prepare_textures(ROOT, result)
            self.reply(200, encode(result))
        except (ValueError, KeyError, TypeError, OSError) as error:
            self.reply(400, encode({'error': str(error)}))
        except (RuntimeError, TimeoutError) as error:
            self.reply(503, encode({'error': 'Preset texture rendering failed: ' + str(error)}))

    def save_generation_settings(self):
        try:
            if self.headers.get('X-Universe-Request') != '1':
                self.reply(403, encode({'error': 'Use the local universe generator for this request.'}))
                return
            if self.headers.get_content_type() != 'application/json':
                self.reply(415, encode({'error': 'Expected application/json.'}))
                return
            length = int(self.headers.get('Content-Length', '0'))
            if not 0 < length <= generation_settings.MAX_BYTES:
                raise ValueError('Settings requests must contain at most 16 KiB of JSON')
            self.connection.settimeout(15)
            preset = generation_settings.validate_preset(json.loads(self.rfile.read(length)))
            collection(preset['collection'], preset['collection_revision'])
            self.reply(200, encode(generation_settings.save(ROOT, preset)))
        except FileNotFoundError:
            self.reply(400, encode({'error': 'The selected collection revision no longer exists.'}))
        except (ValueError, KeyError, TypeError, OverflowError) as error:
            self.reply(400, encode({'error': str(error)}))
        except OSError as error:
            self.reply(500, encode({'error': str(error)}))

    def editor_request(self, write=False):
        try:
            path = self.path[len('/editor'):]
            if write:
                if self.headers.get('X-Universe-Request') != '1':
                    self.reply(403, encode({'error': 'Use the local preset editor for this request.'}))
                    return
                if self.headers.get_content_type() != 'application/json':
                    self.reply(415, encode({'error': 'Expected application/json.'}))
                    return
                length = int(self.headers.get('Content-Length', '0'))
                if not 0 < length <= 2 * 1024 * 1024:
                    raise ValueError('Editor requests must contain at most 2 MiB of JSON')
                self.connection.settimeout(15)
                payload = json.loads(self.rfile.read(length))
                if not isinstance(payload, dict):
                    raise ValueError('Expected a JSON object')
                response = self.server.editor.handle_post(path, payload)
            else:
                response = self.server.editor.handle_get(path)
            self.reply(*response)
        except FileNotFoundError as error:
            self.reply(404, encode({'error': str(error)}))
        except (ValueError, KeyError, TypeError, OverflowError) as error:
            self.reply(400, encode({'error': str(error)}))
        except RuntimeError as error:
            self.reply(409, encode({'error': str(error)}))
        except OSError as error:
            self.reply(500, encode({'error': str(error)}))


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--port', type=int, default=8765)
    parser.add_argument('--editor', action='store_true', help='Open the orb preset/collection editor in the browser')
    parser.add_argument('--no-open', action='store_true', help='Suppress browser opening with --editor')
    args = parser.parse_args()
    server = WorkshopServer(('127.0.0.1', args.port), Handler, ROOT)
    url = f'http://127.0.0.1:{server.server_port}'
    print(f'Universe generator: {url}', flush=True)
    print(f'Orb preset/collection editor: {url}/editor/', flush=True)
    if args.editor and not args.no_open:
        webbrowser.open(url + '/editor/')
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
