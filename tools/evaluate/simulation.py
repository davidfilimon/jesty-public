"""Synthetic listeners for the offline experiments.

The Last.fm benchmark already contains 1,892 real users, and the harness evaluates
every one of them independently, so the numbers are already averaged over many
"simulated" listeners. This module adds a second, controlled kind of simulation:
it samples subsets of real taste profiles to create listeners with a known profile
size, which is how the cold-start comparison is run.

Nothing here is used by the server; it only feeds `run_offline.py`.
"""

import random
from collections import defaultdict

from loaders import Interaction


def synthesize_users(interactions, count, profile_size=12, seed=42, source_map=None):
    """Create `count` synthetic listeners with `profile_size` items each.

    Each synthetic listener borrows a random subset of one real listener's items,
    so the taste is coherent (the items actually belong together) while the
    profile can be made as small as a cold-start user. The synthetic ids never
    collide with the real ones, and the same seed always produces the same users.

    `source_map`, when given, is filled with synthetic id -> real source id, so the
    content model can remove the source listener's tags from that synthetic user.
    """
    if count <= 0:
        raise ValueError("count must be positive")
    if profile_size <= 0:
        raise ValueError("profile_size must be positive")

    by_user = defaultdict(list)
    for interaction in interactions:
        by_user[interaction.user].append(interaction)

    eligible = sorted(
        user for user, items in by_user.items() if len(items) >= profile_size
    )
    if not eligible:
        raise ValueError(
            f"No listener has {profile_size} items; lower the profile size."
        )

    generator = random.Random(f"simulate:{seed}")
    if count > len(eligible):
        raise ValueError(
            f"Only {len(eligible)} listeners have {profile_size} items; "
            "lower --synthetic-users or --synthetic-profile-size."
        )

    # Sample without replacement: two synthetic listeners must not borrow the
    # same real profile, otherwise their test items leak into each other's train
    # set and the cold-start comparison flatters itself.
    sources = generator.sample(eligible, count)
    synthetic = []
    for index, source in enumerate(sources):
        items = generator.sample(by_user[source], profile_size)
        user = f"sim-{index:05d}"
        if source_map is not None:
            source_map[user] = source
        for interaction in items:
            synthetic.append(Interaction(user, interaction.item, 1.0))

    return synthetic
