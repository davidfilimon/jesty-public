"""Checks for the holdout split."""

import unittest

from loaders import Interaction
from splits import holdout_per_user, train_validation_test


def interactions(user_sizes):
    rows = []
    for user, count in user_sizes.items():
        for index in range(count):
            rows.append(Interaction(user, f"{user}-item-{index}", 1.0))
    return rows


class HoldoutTest(unittest.TestCase):
    def test_every_kept_user_has_a_train_and_a_test_row(self):
        rows = interactions({"a": 10, "b": 6})
        train, test = holdout_per_user(rows, fraction=0.2, min_items=5, seed=1)

        self.assertEqual({row.user for row in test}, {"a", "b"})
        self.assertEqual({row.user for row in train}, {"a", "b"})
        # No interaction may appear on both sides.
        pairs = {(row.user, row.item) for row in train} & {(row.user, row.item) for row in test}
        self.assertEqual(pairs, set())

    def test_small_users_are_dropped(self):
        rows = interactions({"a": 10, "b": 3})
        train, test = holdout_per_user(rows, min_items=5)
        self.assertEqual({row.user for row in test}, {"a"})
        self.assertEqual({row.user for row in train}, {"a"})

    def test_a_user_never_loses_everything_to_the_test_set(self):
        rows = interactions({"a": 5})
        train, test = holdout_per_user(rows, fraction=0.5, min_items=5)
        self.assertEqual(len(train) + len(test), 5)
        self.assertGreaterEqual(len(train), 1)
        self.assertGreaterEqual(len(test), 1)

    def test_the_split_is_stable_for_the_same_seed(self):
        rows = interactions({"a": 10})
        first = [row.item for row in holdout_per_user(rows, seed=7)[1]]
        second = [row.item for row in holdout_per_user(rows, seed=7)[1]]
        self.assertEqual(first, second)

    def test_three_way_split_has_no_overlap_and_keeps_a_train_row(self):
        rows = interactions({"a": 10, "b": 6})
        train, validation, test = train_validation_test(
            rows, validation_fraction=0.1, test_fraction=0.2, min_items=5, seed=1)

        self.assertEqual({row.user for row in test}, {"a", "b"})
        self.assertEqual({row.user for row in validation}, {"a", "b"})
        self.assertEqual({row.user for row in train}, {"a", "b"})
        self.assertEqual(len(train) + len(validation) + len(test), len(rows))

        train_pairs = {(row.user, row.item) for row in train}
        validation_pairs = {(row.user, row.item) for row in validation}
        test_pairs = {(row.user, row.item) for row in test}
        self.assertEqual(train_pairs & test_pairs, set())
        self.assertEqual(validation_pairs & test_pairs, set())
        self.assertEqual(train_pairs & validation_pairs, set())


if __name__ == "__main__":
    unittest.main()
