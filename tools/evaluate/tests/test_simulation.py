"""Checks for the synthetic listener generator."""

import unittest

from loaders import Interaction
from simulation import synthesize_users


def interactions(user_sizes):
    rows = []
    for user, count in user_sizes.items():
        for index in range(count):
            rows.append(Interaction(user, f"{user}-item-{index}", 1.0))
    return rows


class SimulationTest(unittest.TestCase):
    def test_creates_the_requested_number_of_coherent_users(self):
        rows = interactions({user: 20 for user in "abcdef"})
        synthetic = synthesize_users(rows, count=5, profile_size=8, seed=3)

        users = {row.user for row in synthetic}
        self.assertEqual(len(users), 5)
        sources = set()
        for user in users:
            items = [row.item for row in synthetic if row.user == user]
            self.assertEqual(len(items), 8)
            # A synthetic profile borrows from one real listener, so its items stay
            # coherent instead of mixing unrelated tastes.
            profile_sources = {item.split("-item-")[0] for item in items}
            self.assertEqual(len(profile_sources), 1)
            sources.update(profile_sources)
        # No real listener feeds two synthetic users, so their test items cannot
        # leak into each other's training set.
        self.assertEqual(len(sources), 5)

    def test_is_deterministic_for_the_same_seed(self):
        rows = interactions({user: 20 for user in "abcd"})
        first = synthesize_users(rows, 4, 6, seed=11)
        second = synthesize_users(rows, 4, 6, seed=11)
        self.assertEqual(first, second)

    def test_rejects_a_profile_larger_than_every_listener(self):
        rows = interactions({"a": 4})
        with self.assertRaises(ValueError):
            synthesize_users(rows, 2, profile_size=10)

    def test_rejects_more_synthetic_users_than_eligible_listeners(self):
        rows = interactions({"a": 20, "b": 20})
        with self.assertRaises(ValueError):
            synthesize_users(rows, 3, profile_size=6)


if __name__ == "__main__":
    unittest.main()
