"""Run with: python -m unittest tools.test_summarize_performance."""

import json
from pathlib import Path
import tempfile
import unittest

from tools.summarize_performance import phase_windows, summarize_peer


class FieldPerformanceSummaryTests(unittest.TestCase):
    def summarize(self, measured, requested=180, gate=True):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            peer = root / "host"
            peer.mkdir()
            (peer / "workload.json").write_text(json.dumps({"offset": 0}))
            (peer / "recorder.json").write_text(json.dumps({"enabled": True}))
            if measured is not None:
                (peer / "asteroid-workload.json").write_text(json.dumps({"sampleSeconds": measured}))
            (peer / "markers.csv").write_text("time_s,name\n" + ("50,field_sample_start\n" if gate else ""))
            (peer / "frames.csv").write_text(
                "time_s,delta_ms,process_work_ms,physics_work_ms\n"
                "10,100,50,50\n50,16,1,1\n100,16,1,1\n229,16,1,1\n230,100,50,50\n")
            manifest = {"arguments": {"seconds": requested, "field_separated": True}}
            result, _ = summarize_peer(peer, manifest, root, 5)
            return result

    def test_completed_sample_excludes_startup_and_post_window_capture(self):
        result = self.summarize(183)
        phase = result["phases"][0]
        self.assertTrue(phase["nominalComplete180Seconds"])
        self.assertEqual((phase["startSeconds"], phase["endSeconds"]), (0, 180))
        self.assertEqual(result["offsetSeconds"], -50)
        self.assertEqual(phase["statistics"]["frameIntervalMs"]["count"], 3)
        self.assertEqual(phase["statistics"]["frameIntervalMs"]["maximum"], 16)

    def test_exact_180_second_sample_is_complete(self):
        self.assertTrue(self.summarize(180)["phases"][0]["nominalComplete180Seconds"])

    def test_requested_duration_cannot_hide_early_end(self):
        phase = self.summarize(90)["phases"][0]
        self.assertFalse(phase["nominalComplete180Seconds"])
        self.assertEqual(phase["endSeconds"], 90)
        self.assertEqual(phase["statistics"]["frameIntervalMs"]["count"], 2)

    def test_extra_peer_teardown_time_cannot_extend_requested_short_sample(self):
        phase = self.summarize(183, requested=120)["phases"][0]
        self.assertFalse(phase["nominalComplete180Seconds"])
        self.assertEqual(phase["endSeconds"], 120)

    def test_missing_measured_duration_does_not_claim_complete_sample(self):
        self.assertFalse(self.summarize(None)["phases"][0]["nominalComplete180Seconds"])

    def test_missing_gate_does_not_treat_startup_as_ready_sample(self):
        self.assertEqual(self.summarize(183, gate=False)["phases"], [])

    def test_invalid_or_empty_duration_produces_no_measured_phase(self):
        for duration in (0, -1, float("nan"), float("inf"), "180"):
            with self.subTest(duration=duration):
                self.assertEqual(self.summarize(duration)["phases"], [])

    def test_general_matrix_warmup_windows_remain_unchanged(self):
        self.assertEqual(phase_windows({"scenario": "matrix", "seconds": 630}),
                         [("idle", 30, 210, True), ("active", 240, 420, True), ("burst", 450, 630, True)])


class ReadyPerformanceSummaryTests(unittest.TestCase):
    def summarize(self, gate):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            peer = root / "client-1"
            peer.mkdir()
            (peer / "workload.json").write_text(json.dumps({"offset": 25}))
            (peer / "recorder.json").write_text(json.dumps({"enabled": True}))
            (peer / "markers.csv").write_text("time_s,name\n" + ("50,sample_start\n" if gate else ""))
            (peer / "frames.csv").write_text(
                "time_s,delta_ms,process_work_ms,physics_work_ms\n"
                "10,100,50,50\n60,100,50,50\n80,16,1,1\n169,16,1,1\n170,100,50,50\n")
            manifest = {"arguments": {"seconds": 120, "ready_sample": True, "scenario": "combat"}}
            result, _ = summarize_peer(peer, manifest, root, 5)
            return result

    def test_ready_gate_excludes_startup_warmup_and_teardown(self):
        result = self.summarize(True)
        phase = result["phases"][0]
        self.assertEqual(result["offsetSeconds"], -50)
        self.assertEqual((phase["startSeconds"], phase["endSeconds"]), (30, 120))
        self.assertEqual(phase["statistics"]["frameIntervalMs"]["count"], 2)
        self.assertEqual(phase["statistics"]["frameIntervalMs"]["maximum"], 16)

    def test_missing_gate_cannot_be_reported_as_ready_measurement(self):
        self.assertEqual(self.summarize(False)["phases"], [])


if __name__ == "__main__":
    unittest.main()
