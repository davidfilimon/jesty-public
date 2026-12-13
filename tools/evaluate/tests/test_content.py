"""Checks for the tag-content model and the hybrid blend."""

import unittest

import content


def unit(vector):
    total = sum(value * value for value in vector.values()) ** 0.5
    return {key: value / total for key, value in vector.items()}


class ContentTest(unittest.TestCase):
    def setUp(self):
        # `a` and `b` are both tagged rock, `c` is jazz, so a listener of `a`
        # should be pointed at `b`, never at `c` or back at `a`.
        self.tags = {
            "a": unit({"rock": 1.0}),
            "b": unit({"rock": 1.0}),
            "c": unit({"jazz": 1.0}),
        }

    def test_rank_content_follows_shared_tags_and_skips_seen_artists(self):
        rankings = content.rank_content({"u": {"a": 1.0}}, self.tags, k=3)
        ranking = rankings["u"]
        self.assertEqual(ranking[0], "b")
        self.assertNotIn("a", ranking)
        self.assertNotIn("c", ranking)

    def test_hybrid_alpha_bounds_pick_each_side(self):
        user_items = {"u": {"a": 1.0}, "v": {"a": 1.0, "cf": 1.0}}
        item_users = {"a": {"u", "v"}, "cf": {"v"}}

        content_only = content.rank_hybrid(
            user_items, item_users, self.tags, k=1, alpha=0.0)
        collaborative_only = content.rank_hybrid(
            user_items, item_users, self.tags, k=1, alpha=1.0)

        self.assertEqual(content_only["u"], ["b"])
        self.assertEqual(collaborative_only["u"], ["cf"])

    def test_missing_tags_leave_the_content_side_empty(self):
        scores = content.content_score_map({"u": {"untagged": 1.0}}, self.tags)
        self.assertEqual(scores["u"], {})

    def test_restrict_to_catalog_drops_untracked_artists(self):
        restricted = content.restrict_to_catalog(self.tags, ["a", "b"])
        self.assertEqual(set(restricted), {"a", "b"})

    def test_blend_alpha_bounds_pick_one_side(self):
        user_items = {"u": {"a": 1.0}}
        collaborative = {"u": {"cf": 0.7}}
        content_scores = {"u": {"b": 0.9}}

        content_only = content.blend_score_map(user_items, collaborative, content_scores, 0.0)
        collaborative_only = content.blend_score_map(
            user_items, collaborative, content_scores, 1.0)

        self.assertEqual(set(content_only["u"]), {"b"})
        self.assertEqual(set(collaborative_only["u"]), {"cf"})


if __name__ == "__main__":
    unittest.main()
