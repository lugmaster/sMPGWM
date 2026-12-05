"""Run with: python -m unittest tools.test_run_asteroid_performance."""

from pathlib import Path
import json
import tempfile
import unittest
import zipfile

from tools.run_asteroid_performance import instrument_pool, main, snapshot_source


class AsteroidPerformanceInstrumentationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.pool = (Path(__file__).resolve().parents[1] /
                    "sMPGWM.Game/Scripts/AsteroidSystem/AsteroidPool.cs").read_text()

    def test_current_pool_instruments_every_required_phase(self):
        result = instrument_pool(self.pool)
        self.assertEqual(result.count("using var nativeTiming ="), 5)
        for phase in range(5):
            self.assertIn(f"AsteroidNativeTimingScope({phase})", result)
        self.assertIn("Bind(record, generation, slot, false, lease);", result)

    def test_missing_phase_fails_instead_of_silently_skipping_it(self):
        with self.assertRaisesRegex(ValueError, "expected one match, found 0"):
            instrument_pool(self.pool.replace("public void PublishField(int fieldId)", "public void Publish(int fieldId)"))

    def test_ambiguous_phase_fails_before_building(self):
        with self.assertRaisesRegex(ValueError, "expected one match, found 2"):
            instrument_pool(self.pool + "\npublic void PublishField(int fieldId)\n    {\n")

    def test_snapshot_preserves_untracked_source_and_configuration(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            project = root / "project"
            output = root / "output"
            project.mkdir()
            output.mkdir()
            (project / "new.cs").write_text("untracked source")
            (project / "config.cfg").write_text("[asteroids]\nmax_bodies=100")
            (project / "obj").mkdir()
            (project / "obj/generated.cs").write_text("excluded")
            first = snapshot_source(project, output)
            with zipfile.ZipFile(output / "source.zip") as archive:
                self.assertEqual(set(archive.namelist()), {"new.cs", "config.cfg"})
                self.assertEqual(archive.read("new.cs"), b"untracked source")
            self.assertEqual(json.loads((output / "source-hashes.json").read_text())["sha256"], first)
            self.assertEqual(snapshot_source(project, output), first)
            (project / "config.cfg").write_text("changed")
            self.assertNotEqual(snapshot_source(project, output), first)

    def test_existing_evidence_is_not_overwritten_or_reused(self):
        with tempfile.TemporaryDirectory() as directory:
            report = Path(directory) / "report.json"
            report.write_text("previous report")
            with self.assertRaisesRegex(FileExistsError, "choose a fresh directory"):
                main(["--output", directory, "--stage-only"])
            self.assertEqual(report.read_text(), "previous report")


if __name__ == "__main__":
    unittest.main()
