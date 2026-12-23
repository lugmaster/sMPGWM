"""Local REST service for authoring and explicitly exporting game data."""

from contextlib import asynccontextmanager
from hashlib import sha256
import os
from pathlib import Path
from typing import Any

from fastapi import Body, FastAPI, HTTPException, Request, Response
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import HTMLResponse, JSONResponse

from .drop_textures import MAX_BYTES
from .errors import DesignerError
from .store import Store


def mount_frontend(app: FastAPI, directory: Path):
    # A shared URL prefix keeps relative module imports on the same build.
    media_types = {".js": "text/javascript", ".css": "text/css"}
    assets = {}
    for path in directory.rglob("*"):
        if path.suffix in media_types and path.is_file() and not path.is_symlink():
            assets[path.relative_to(directory).as_posix()] = (path.read_bytes(), media_types[path.suffix])

    digest = sha256()
    for name in sorted(assets):
        digest.update(name.encode("utf-8") + b"\0" + sha256(assets[name][0]).digest())
    prefix = f"/static/{digest.hexdigest()}/"
    html = (directory / "index.html").read_text(encoding="utf-8").replace("/static/", prefix)

    @app.get("/", include_in_schema=False)
    async def index():
        return HTMLResponse(html, headers={"Cache-Control": "no-store"})

    @app.api_route(prefix + "{name:path}", methods=["GET", "HEAD"], include_in_schema=False)
    async def asset(name: str):
        if name not in assets:
            raise HTTPException(status_code=404)
        content, media_type = assets[name]
        return Response(content, media_type=media_type, headers={"Cache-Control": "public, max-age=31536000, immutable"})


def create_app(database_path=None, seed_path=None, export_path=None):
    database_path = Path(database_path or os.environ.get("DESIGNER_DATABASE", "/data/designer.sqlite3"))
    seed_path = Path(seed_path or os.environ.get("DESIGNER_SEED", "/seed"))
    export_path = Path(export_path or os.environ.get("DESIGNER_EXPORTS", "/exports"))

    @asynccontextmanager
    async def lifespan(app):
        app.state.store = Store(database_path, seed_path, export_path)
        try:
            yield
        finally:
            app.state.store.close()

    app = FastAPI(title="sMPGWM Game Data Designer", version="6.0", lifespan=lifespan)

    @app.exception_handler(DesignerError)
    async def designer_error(_request: Request, error: DesignerError):
        return JSONResponse(status_code=error.status_code, content={"detail": str(error)})

    @app.get("/health")
    def health():
        return {"status": "ok", "database": app.state.store.status()}

    @app.get("/documents")
    def list_documents():
        return app.state.store.list_documents()

    @app.get("/document")
    def get_document(path: str):
        return app.state.store.get_document(path)

    @app.put("/document")
    def put_document(path: str, value: dict[str, Any] = Body()):
        return app.state.store.put_document(path, value)

    @app.get("/records")
    def list_records(document: str | None = None):
        return app.state.store.list_records(document)

    @app.post("/records", status_code=201)
    def create_record(body: dict[str, Any] = Body()):
        if set(body) - {"document", "value", "collection"}:
            raise DesignerError("Allowed fields: document, value, collection.", 422)
        document = body.get("document")
        value = body.get("value")
        collection = body.get("collection")
        if not isinstance(document, str) or not document or not isinstance(value, dict):
            raise DesignerError("document must be a nonempty string and value must be an object.", 422)
        if collection is not None and not isinstance(collection, str):
            raise DesignerError("collection must be a string when provided.", 422)
        return app.state.store.create_record(document, value, collection)

    @app.put("/records/{record_id}")
    def update_record(record_id: int, value: dict[str, Any] = Body()):
        return app.state.store.update_record(record_id, value)

    @app.delete("/records/{record_id}", status_code=204)
    def delete_record(record_id: int):
        app.state.store.delete_record(record_id)
        return Response(status_code=204)

    @app.get("/exports")
    def list_exports():
        return app.state.store.list_exports()

    @app.post("/exports", status_code=201)
    def export(body: dict[str, Any] = Body(default={})):
        if body:
            raise DesignerError("Leave the export body empty. Exports increment the minor revision.", 422)
        return app.state.store.export()

    @app.get("/designer/snapshot")
    def designer_snapshot():
        return app.state.store.snapshot()

    @app.get("/designer/drop-texture")
    def drop_texture(path: str):
        return Response(app.state.store.drop_texture(path), media_type="image/png",
                        headers={"X-Content-Type-Options": "nosniff", "Cache-Control": "no-store"})

    @app.post("/designer/drop-texture", status_code=201)
    async def upload_drop_texture(request: Request, filename: str, pack: str = 'designer'):
        content = bytearray()
        async for chunk in request.stream():
            if len(content) + len(chunk) > MAX_BYTES:
                raise DesignerError("Pickup PNG exceeds 4 MiB", 413)
            content.extend(chunk)
        path = await run_in_threadpool(app.state.store.upload_drop_texture, pack, filename, bytes(content))
        return {"path": path}

    @app.post("/designer/validate")
    def designer_validate(body: dict[str, Any] = Body()):
        if set(body) != {"document", "value"} or not isinstance(body["document"], str) or not isinstance(body["value"], dict):
            raise DesignerError("Validation requires document and an object value", 422)
        return app.state.store.validate_document(body["document"], body["value"])

    @app.post("/designer/commit", status_code=201)
    def designer_commit(body: dict[str, Any] = Body()):
        if set(body) != {"database_id", "revision", "drafts"}:
            raise DesignerError("Commit requires database_id, revision, and drafts", 422)
        return app.state.store.commit_drafts(body["database_id"], body["revision"], body["drafts"])

    @app.get("/designer/restore-options")
    def designer_restore_options():
        return app.state.store.restore_options()

    @app.post("/designer/restore")
    def designer_restore(body: dict[str, Any] = Body()):
        if set(body) != {"database_id", "revision", "directory"}:
            raise DesignerError("Restore requires database_id, revision, and directory", 422)
        return app.state.store.restore(body["directory"], body["database_id"], body["revision"])

    mount_frontend(app, Path(__file__).with_name("frontend"))
    return app
