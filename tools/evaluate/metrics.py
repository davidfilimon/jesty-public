"""Ranking metrics for the offline experiments.

Everything is top-k and binary-relevance, which is what the protocol in the
dissertation reports. `ndcg_at_k` uses `1/log2(position + 2)` so the first hit is
worth 1 and each following one less.
"""

import math


def recall_at_k(ranking, relevant, k):
    """Share of the relevant items that made it into the top k."""
    if not relevant:
        return 0.0
    hits = sum(1 for item in ranking[:k] if item in relevant)
    return hits / len(relevant)


def ndcg_at_k(ranking, relevant, k):
    """Normalised discounted cumulative gain with binary relevance."""
    dcg = 0.0
    for position, item in enumerate(ranking[:k]):
        if item in relevant:
            dcg += 1.0 / math.log2(position + 2)

    ideal = sum(1.0 / math.log2(position + 2) for position in range(min(len(relevant), k)))
    return dcg / ideal if ideal > 0 else 0.0


def average_precision_at_k(ranking, relevant, k):
    """Mean of the precision at each hit position, divided by the ideal count."""
    if not relevant:
        return 0.0

    hits = 0
    total = 0.0
    for position, item in enumerate(ranking[:k]):
        if item in relevant:
            hits += 1
            total += hits / (position + 1)

    return total / min(len(relevant), k)


def coverage(rankings, catalog_size):
    """Share of the catalogue that appears in at least one recommendation list."""
    if catalog_size <= 0:
        return 0.0

    recommended = set()
    for ranking in rankings:
        recommended.update(ranking)
    return len(recommended) / catalog_size


def novelty(ranking, popularity, user_count):
    """Mean self-information of the recommendations: rarer items score higher."""
    if not ranking:
        return 0.0

    total = 0.0
    for item in ranking:
        share = max(popularity.get(item, 0), 1) / max(user_count, 1)
        total += -math.log2(share)
    return total / len(ranking)


def evaluate(rankings, relevant_by_user, k, popularity, item_count, user_count):
    """Aggregate the per-user metrics over the users that have held-out items."""
    scored_users = [user for user, ranking in rankings.items() if relevant_by_user.get(user)]
    if not scored_users:
        return {
            "users": 0,
            "recall": 0.0,
            "ndcg": 0.0,
            "map": 0.0,
            "coverage": 0.0,
            "novelty": 0.0,
        }

    return {
        "users": len(scored_users),
        "recall": sum(
            recall_at_k(rankings[user], relevant_by_user[user], k) for user in scored_users
        ) / len(scored_users),
        "ndcg": sum(
            ndcg_at_k(rankings[user], relevant_by_user[user], k) for user in scored_users
        ) / len(scored_users),
        "map": sum(
            average_precision_at_k(rankings[user], relevant_by_user[user], k)
            for user in scored_users
        ) / len(scored_users),
        "coverage": coverage((rankings[user] for user in scored_users), item_count),
        "novelty": sum(
            novelty(rankings[user], popularity, user_count) for user in scored_users
        ) / len(scored_users),
    }
