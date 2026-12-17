from pathlib import Path
import os
import shutil
import tempfile
import unittest

from tools.game_data_designer.store import Store


SEED = Path(os.environ.get("DESIGNER_SEED", Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/game_data"))


class DatabaseTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        root = Path(cls.enterClassContext(tempfile.TemporaryDirectory()))
        cls.template = root / "seed.sqlite3"
        # Close the only connection so SQLite checkpoints its WAL before we copy the database.
        Store(cls.template, SEED, root / "exports").close()

    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.database = self.root / "designer.sqlite3"
        self.exports = self.root / "exports"
        shutil.copyfile(self.template, self.database)


class StoreTest(DatabaseTest):
    def setUp(self):
        super().setUp()
        self.store = Store(self.database, SEED, self.exports)

    def tearDown(self):
        self.store.close()
