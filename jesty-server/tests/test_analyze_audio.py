import importlib.util
import json
import os
import tempfile
import unittest
from pathlib import Path

import numpy as np

SCRIPT_PATH = Path(__file__).parents[1] / "analyze-audio.py"
SPEC = importlib.util.spec_from_file_location("analyze_audio", SCRIPT_PATH)
assert SPEC is not None and SPEC.loader is not None
analyzer = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(analyzer)


class AnalyzeAudioTests(unittest.TestCase):
    def test_the_mel_filterbank_has_one_triangle_per_band(self):
        filters = analyzer.MEL_FILTERS

        self.assertEqual((analyzer.MEL_BANDS, analyzer.FRAME // 2 + 1), filters.shape)
        self.assertTrue((filters >= 0).all())
        # Every band has to cover some frequencies, otherwise it only adds noise.
        self.assertTrue((filters.sum(axis=1) > 0).all())

    def test_the_dct_is_orthonormal(self):
        matrix = analyzer.DCT_MATRIX

        np.testing.assert_allclose(
            matrix @ matrix.T,
            np.eye(analyzer.MFCC_COUNT),
            atol=1e-9,
        )

    def test_the_timbre_is_thirteen_means_and_deviations(self):
        frames = np.random.default_rng(1).normal(size=(32, analyzer.FRAME // 2 + 1)) ** 2

        means, deviations = analyzer.timbre(frames)

        self.assertEqual(analyzer.MFCC_COUNT, len(means))
        self.assertEqual(analyzer.MFCC_COUNT, len(deviations))
        self.assertTrue(all(np.isfinite(value) for value in means + deviations))
        self.assertTrue(all(value >= 0 for value in deviations))

    def test_a_checkpoint_is_always_complete_json(self):
        with tempfile.TemporaryDirectory() as directory:
            path = os.path.join(directory, "features.json")

            analyzer.write_output(path, [{"filePath": "/music/a.mp3"}], [])

            with open(path, encoding="utf-8") as handle:
                self.assertEqual(
                    json.load(handle),
                    {"songs": [{"filePath": "/music/a.mp3"}], "errors": []},
                )
            # The temporary file is renamed into place, never left behind.
            self.assertFalse(os.path.exists(path + ".tmp"))
