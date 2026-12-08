"""Local REST service for authoring and explicitly exporting game data."""

from contextlib import asynccontextmanager
import os
from pathlib import Path
from typing import Any

from fastapi import Body, FastAPI, Request, Response
from fastapi.responses import JSONResponse

from .errors import DesignerError
from .store import Store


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

    app = FastAPI(title="sMPGWM Game Data Designer", version="1.0", lifespan=lifespan)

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
    def export(body: dict[str, Any] = Body(default={"major": False})):
        if set(body) - {"major"} or not isinstance(body.get("major", False), bool):
            raise DesignerError("The export body accepts only a boolean major field.", 422)
        return app.state.store.export(major=body.get("major", False))

    return app
