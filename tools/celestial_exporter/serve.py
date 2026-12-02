"""Local celestial exporter: python serve.py --open."""

import argparse
import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import webbrowser
from urllib.parse import urlsplit

from definition_store import DefinitionStore, MAX_BYTES, ROLES, SIZES, validate_celestial

ROOT = Path(__file__).resolve().parent
WEB_FILES = {"/": ("index.html", "text/html; charset=utf-8"),
             "/index.html": ("index.html", "text/html; charset=utf-8"),
             "/app.js": ("app.js", "text/javascript; charset=utf-8"),
             "/styles.css": ("styles.css", "text/css; charset=utf-8")}


def encode(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode("utf-8")


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON field: " + key)
        result[key] = value
    return result


def invalid_number(value):
    raise ValueError("Nonfinite JSON numbers are not supported: " + value)


class ExporterServer(ThreadingHTTPServer):
    def __init__(self, address, root=ROOT, previews=None):
        self.root = Path(root).resolve()
        self.definitions = DefinitionStore(self.root)
        if previews is None:
            from preview_renderer import PreviewService
            previews = PreviewService(self.root)
        self.previews = previews
        super().__init__(address, Handler)

    def server_close(self):
        self.previews.close()
        super().server_close()


class Handler(BaseHTTPRequestHandler):
    def reply(self, status, value, mime="application/json; charset=utf-8"):
        content = value if isinstance(value, bytes) else encode(value)
        self.send_response(status)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.end_headers()
        self.wfile.write(content)

    def local_request(self):
        port = self.server.server_port
        hosts = {f"127.0.0.1:{port}", f"localhost:{port}"}
        host = self.headers.get("Host", "").lower()
        if host not in hosts:
            self.reply(403, {"error": "Open the exporter through its local address."})
            return False
        origin = self.headers.get("Origin")
        if origin is not None and origin != "http://" + host:
            self.reply(403, {"error": "Cross-origin requests are not supported."})
            return False
        return True

    def do_GET(self):
        if not self.local_request():
            return
        self.dispatch(self.read)

    def do_POST(self):
        if not self.local_request():
            return
        if self.headers.get("X-Celestial-Request") != "1":
            self.reply(403, {"error": "Use the local celestial exporter for this request."})
            return
        if self.headers.get_content_type() != "application/json":
            self.reply(415, {"error": "Expected application/json."})
            return
        self.dispatch(self.write)

    def dispatch(self, action):
        try:
            action(urlsplit(self.path).path)
        except FileNotFoundError as error:
            self.reply(404, {"error": str(error)})
        except (ValueError, KeyError, TypeError, OverflowError) as error:
            self.reply(400, {"error": str(error)})
        except RuntimeError as error:
            self.reply(409, {"error": str(error)})
        except OSError as error:
            self.reply(500, {"error": str(error)})

    def read(self, path):
        if path in WEB_FILES:
            filename, mime = WEB_FILES[path]
            self.reply(200, (self.server.root / "web" / filename).read_bytes(), mime)
        elif path == "/api/bootstrap":
            self.reply(200, {"definitions": self.server.definitions.list(), "types": self.server.previews.types(),
                             "roles": ROLES, "sizes": SIZES})
        elif path.startswith("/api/definitions/"):
            self.reply(200, self.server.definitions.load(path[len("/api/definitions/"):]))
        elif path.startswith("/api/previews/"):
            self.reply(200, self.server.previews.status(path[len("/api/previews/"):]))
        elif path.startswith("/previews/") and path.endswith(".png"):
            asset = self.server.previews.asset(path[len("/previews/"):-4])
            self.reply(200, asset.read_bytes(), "image/png")
        else:
            raise FileNotFoundError("Unknown celestial exporter endpoint")

    def write(self, path):
        length = int(self.headers.get("Content-Length", "0"))
        if not 0 < length <= MAX_BYTES:
            raise ValueError("Requests must contain at most 2 MiB of JSON")
        self.connection.settimeout(15)
        payload = json.loads(self.rfile.read(length), object_pairs_hook=unique_object, parse_constant=invalid_number)
        if not isinstance(payload, dict):
            raise ValueError("Expected a JSON object")
        if path == "/api/definitions/save":
            result = self.server.definitions.save(payload)
        elif path == "/api/definitions/delete":
            result = self.server.definitions.delete(payload["key"])
        elif path == "/api/export":
            result = self.server.definitions.export(payload["key"])
        elif path == "/api/preview":
            validate_celestial(payload["celestial"])
            result = self.server.previews.start(payload["celestial"])
        elif path == "/api/preview/cancel":
            self.server.previews.cancel(payload["id"])
            result = self.server.previews.status(payload["id"])
        else:
            raise FileNotFoundError("Unknown celestial exporter endpoint")
        self.reply(200, result)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--open", action="store_true", help="Open the exporter in the default browser")
    args = parser.parse_args()
    server = ExporterServer(("127.0.0.1", args.port))
    url = f"http://127.0.0.1:{server.server_port}/"
    print(f"Celestial exporter: {url}", flush=True)
    if args.open:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()


if __name__ == "__main__":
    main()
