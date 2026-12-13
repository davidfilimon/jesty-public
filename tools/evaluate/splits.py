"""Train/test splits for the offline experiments."""

import random
from collections import defaultdict


def holdout_per_user(interactions, fraction=0.2, min_items=5, seed=42):
    """Split every user's interactions into a training and a test part.

    The Last.fm set carries no timestamps, so a temporal split is not possible;
    this is a seeded per-user holdout instead. Users with fewer than `min_items`
    interactions are dropped (nothing to learn from), and every kept user loses at
    least one interaction to the test set while keeping at least one for training.
    """
    by_user = defaultdict(list)
    for interaction in interactions:
        by_user[interaction.user].append(interaction)

    train = []
    test = []
    for user in sorted(by_user):
        items = by_user[user]
        if len(items) < min_items:
            continue

        shuffled = list(items)
        # A per-user generator keeps a user's split stable when others change.
        random.Random(f"{seed}:{user}").shuffle(shuffled)
        holdout = max(1, round(fraction * len(shuffled)))
        holdout = min(holdout, len(shuffled) - 1)
        test.extend(shuffled[:holdout])
        train.extend(shuffled[holdout:])

    return train, test


def train_validation_test(
    interactions,
    validation_fraction=0.1,
    test_fraction=0.2,
    min_items=5,
    seed=42,
):
    """Three-way per-user split: train, validation (for tuning) and test.

    The test set is never touched while choosing a hyper-parameter such as the
    hybrid alpha. Every kept user contributes at least one row to train and test;
    a user only gets validation rows when there is something left after both.
    """
    by_user = defaultdict(list)
    for interaction in interactions:
        by_user[interaction.user].append(interaction)

    train = []
    validation = []
    test = []
    for user in sorted(by_user):
        items = by_user[user]
        if len(items) < min_items:
            continue

        shuffled = list(items)
        random.Random(f"{seed}:{user}").shuffle(shuffled)
        size = len(shuffled)
        test_count = max(1, round(test_fraction * size))
        test_count = min(test_count, size - 1)
        remaining = size - test_count

        validation_count = max(1, round(validation_fraction * size))
        validation_count = min(validation_count, remaining - 1)
        validation_count = max(validation_count, 0)

        test.extend(shuffled[:test_count])
        validation.extend(shuffled[test_count:test_count + validation_count])
        train.extend(shuffled[test_count + validation_count:])

    return train, validation, test
