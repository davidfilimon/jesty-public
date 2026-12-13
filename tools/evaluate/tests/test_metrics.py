"""Checks for the metric implementations, with hand-computable examples."""

import math
import unittest

import metrics


class RecallTest(unittest.TestCase):
    def test_counts_hits_in_the_top_k(self):
        # 2 of the 3 relevant items are in the first three positions.
        ranking = ["a", "b", "c", "d"]
        self.assertAlmostEqual(metrics.recall_at_k(ranking, {"a", "c", "x"}, 3), 2 / 3)

    def test_ignores_hits_past_k(self):
        self.assertAlmostEqual(metrics.recall_at_k(["a", "b"], {"b"}, 1), 0.0)

    def test_empty_relevance_is_zero(self):
        self.assertAlmostEqual(metrics.recall_at_k(["a"], set(), 10), 0.0)


class NdcgTest(unittest.TestCase):
    def test_a_perfect_ranking_scores_one(self):
        self.assertAlmostEqual(metrics.ndcg_at_k(["a", "b"], {"a", "b"}, 2), 1.0)

    def test_discounts_lower_positions(self):
        # Only "a" is relevant and it sits second: gain 1/log2(3), ideal 1.
        self.assertAlmostEqual(metrics.ndcg_at_k(["x", "a"], {"a"}, 2), 1 / math.log2(3))

    def test_ideal_fills_k_with_relevant_items(self):
        # Two relevant items, both found, but the second is discounted.
        value = metrics.ndcg_at_k(["a", "x", "b"], {"a", "b"}, 3)
        self.assertAlmostEqual(value, (1 + 1 / math.log2(4)) / (1 + 1 / math.log2(3)))


class AveragePrecisionTest(unittest.TestCase):
    def test_rewards_relevant_items_early(self):
        # Relevant hits at positions 1 and 3: (1/1 + 2/3) / 2.
        self.assertAlmostEqual(
            metrics.average_precision_at_k(["a", "x", "b"], {"a", "b"}, 3),
            (1 + 2 / 3) / 2)

    def test_no_hits_is_zero(self):
        self.assertAlmostEqual(metrics.average_precision_at_k(["x"], {"a"}, 1), 0.0)


class CoverageTest(unittest.TestCase):
    def test_share_of_the_catalogue_recommended(self):
        self.assertAlmostEqual(metrics.coverage([["a", "b"], ["b"]], 4), 0.5)


class NoveltyTest(unittest.TestCase):
    def test_rare_items_are_more_novel_than_popular_ones(self):
        popularity = {"rare": 1, "common": 100}
        rare = metrics.novelty(["rare"], popularity, 100)
        common = metrics.novelty(["common"], popularity, 100)
        self.assertGreater(rare, common)


if __name__ == "__main__":
    unittest.main()
