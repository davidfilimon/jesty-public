"""Score-based baselines for the offline experiments.

The recommenders the server ships today (artist/album affinity, playlist
co-occurrence, similar listeners) are all variations of the two kNN models below,
so those are the baselines that matter. Everything works on the bipartite
user-item graph and needs no numerical package:

    user --listens--> item

Co-occurrence is counted by walking each item's listeners and each listener's
items, which keeps memory proportional to one item's neighbourhood instead of the
whole (item x item) similarity matrix.
"""

import heapq
import math
import random
from collections import defaultdict


def build_index(interactions):
    """Return (user_items, item_users) from the training interactions.

    `user_items` keeps a dampened weight per item so a single heavily replayed
    artist does not dominate the profile; `item_users` is the binary reverse index.
    """
    user_items = defaultdict(dict)
    item_users = defaultdict(set)
    for interaction in interactions:
        user_items[interaction.user][interaction.item] = 1.0 + math.log(interaction.weight)
        item_users[interaction.item].add(interaction.user)

    return dict(user_items), dict(item_users)


def item_popularity(item_users):
    """How many listeners each item has, which both the popularity baseline and
    the novelty metric use."""
    return {item: len(users) for item, users in item_users.items()}


def _top(scores, k):
    """The k highest scoring items, deterministic on ties."""
    return [item for _, item in heapq.nlargest(k, ((score, item) for item, score in scores.items()))]


def _cosine_neighbours(groups, reverse_index, limit):
    """Top-N cosine neighbours for every key of `groups`.

    `groups` maps a key to the set of its members, `reverse_index` maps a member to
    the keys it belongs to. The similarity is the cosine of the binary member sets.
    """
    sizes = {key: len(members) for key, members in groups.items()}
    neighbours = {}
    for key, members in groups.items():
        counts = defaultdict(int)
        for member in members:
            for other in reverse_index[member]:
                if other != key:
                    counts[other] += 1

        scored = [
            (count / math.sqrt(sizes[key] * sizes[other]), other)
            for other, count in counts.items()
        ]
        neighbours[key] = heapq.nlargest(limit, scored)
    return neighbours


def rank_random(user_items, catalog, k, seed=42, exclude=None):
    """A seeded random list, the floor every other model has to beat."""
    generator = random.Random(seed)
    exclude = exclude or {}
    rankings = {}
    for user, profile in user_items.items():
        seen = set(profile) | exclude.get(user, set())
        available = [item for item in catalog if item not in seen]
        take = min(k, len(available))
        rankings[user] = generator.sample(available, take) if take > 0 else []
    return rankings


def rank_popularity(user_items, item_users, k, exclude=None):
    """The most listened items overall, minus what the user already has."""
    popularity = item_popularity(item_users)
    ordered = sorted(popularity, key=lambda item: (-popularity[item], item))
    exclude = exclude or {}
    rankings = {}
    for user, profile in user_items.items():
        blocked = exclude.get(user, set())
        rankings[user] = [
            item for item in ordered
            if item not in profile and item not in blocked
        ][:k]
    return rankings


def item_knn_scores(user_items, item_users, neighbours=100):
    """Raw item_knn scores per user, shared with the content hybrid.

    similarity(i, j) = |listeners(i) & listeners(j)| / sqrt(|listeners(i)| * |listeners(j)|)
    and the score of j for a user is sum over the user's items i of
    similarity(i, j) * weight(i).
    """
    similar = _cosine_neighbours(item_users, user_items, neighbours)
    scores = {}
    for user, profile in user_items.items():
        user_scores = defaultdict(float)
        for item, weight in profile.items():
            for similarity, other in similar.get(item, ()):
                user_scores[other] += similarity * weight

        for item in profile:
            user_scores.pop(item, None)
        scores[user] = user_scores
    return scores


def rank_item_knn(user_items, item_users, k, neighbours=100):
    """Items that are co-listened with the user's items."""
    scores = item_knn_scores(user_items, item_users, neighbours)
    return {user: _top(user_scores, k) for user, user_scores in scores.items()}


def rank_user_knn(user_items, item_users, k, neighbours=50, exclude=None):
    """What listeners with overlapping taste liked, the server's oldest signal."""
    similar = _cosine_neighbours(user_items, item_users, neighbours)
    exclude = exclude or {}
    rankings = {}
    for user, profile in user_items.items():
        blocked = exclude.get(user, set())
        scores = defaultdict(float)
        for similarity, neighbour in similar.get(user, ()):
            for item, weight in user_items[neighbour].items():
                if item in profile or item in blocked:
                    continue
                scores[item] += similarity * weight

        rankings[user] = _top(scores, k)
    return rankings
