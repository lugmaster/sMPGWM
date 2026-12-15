"""Local REST service for authoring and explicitly exporting game data."""

from contextlib import asynccontextmanager
import math
import os
from pathlib import Path
from typing import Any

from fastapi import Body, FastAPI, Request, Response
from fastapi.responses import FileResponse, JSONResponse
from fastapi.staticfiles import StaticFiles

from .errors import DesignerError
from .store import Store


def movement_factors(path):
    # Godot config files also contain multiline variants. Only read the two
    # numeric settings used by the ship controller in the general section.
    factors = {}
    general = False
    try:
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            line = line.partition(";")[0].strip()
            if line.startswith("["):
                general = line == "[general]"
            if general:
                key, _, value = line.partition("=")
                key = key.strip()
                if key in ("rotation_mass_factor", "friction_mass_factor"):
                    factor = float(value)
                    if not math.isfinite(factor) or factor < 0:
                        return None
                    factors[key] = factor
    except (OSError, ValueError):
        return None
    return factors if len(factors) == 2 else None


def create_app(database_path=None, seed_path=None, export_path=None):
    database_path = Path(database_path or os.environ.get("DESIGNER_DATABASE", "/data/designer.sqlite3"))
    seed_path = Path(seed_path or os.environ.get("DESIGNER_SEED", "/seed"))
    config_path = Path(os.environ.get("DESIGNER_CONFIG", seed_path.parent.parent / "config/config.cfg"))
    export_path = Path(export_path or os.environ.get("DESIGNER_EXPORTS", "/exports"))

    @asynccontextmanager
    async def lifespan(app):
        app.state.store = Store(database_path, seed_path, export_path)
        try:
            yield
        finally:
            app.state.store.close()

    app = FastAPI(title="sMPGWM Game Data Designer", version="3.0", lifespan=lifespan)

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
            raise DesignerError("The export body must be empty; version 3 exports increment the minor revision.", 422)
        return app.state.store.export()

    @app.get("/designer/snapshot")
    def designer_snapshot():
        return {**app.state.store.snapshot(), "movement_factors": movement_factors(config_path)}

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

    frontend = Path(__file__).with_name("frontend")
    app.mount("/static", StaticFiles(directory=frontend, check_dir=False), name="frontend")

    @app.get("/", include_in_schema=False)
    def index():
        return FileResponse(frontend / "index.html", headers={"Cache-Control": "no-cache"})

    return app
