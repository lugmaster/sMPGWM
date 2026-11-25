"""Shared local server lifecycle for generation and preset authoring."""

from http.server import ThreadingHTTPServer
from pathlib import Path
import threading


class WorkshopServer(ThreadingHTTPServer):
    def __init__(self, address, handler, root):
        self.root = Path(root).resolve()
        self._editor = None
        self._editor_lock = threading.Lock()
        super().__init__(address, handler)

    @property
    def editor(self):
        with self._editor_lock:
            if self._editor is None:
                from orb_editor.application import EditorApplication
                self._editor = EditorApplication(self.root)
            return self._editor

    def server_close(self):
        if self._editor is not None:
            self._editor.close()
        super().server_close()
