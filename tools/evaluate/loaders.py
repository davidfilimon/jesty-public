"""Readers for the dataset files used by the offline experiments.

Only the standard library is used on purpose: the harness has to run on any laptop
(or on the Pi) without installing scientific packages.
"""

from dataclasses import dataclass
from pathlib import Path


@dataclass(frozen=True)
class Interaction:
    """One user listened to one item, `weight` times."""

    user: str
    item: str
    weight: float


@dataclass(frozen=True)
class Dataset:
    name: str
    interactions: list
    item_names: dict

    @property
    def users(self):
        return {interaction.user for interaction in self.interactions}

    @property
    def items(self):
        return {interaction.item for interaction in self.interactions}


HETREC_LASTFM_2K = "hetrec2011-lastfm-2k"
# Kept as an alias so existing commands and result files keep working.
LASTFM_1K = HETREC_LASTFM_2K


def load_hetrec_lastfm_2k(root):
    """Load hetrec2011-lastfm-2k: user-artist play counts.

    This is the HetRec 2011 Last.fm-2K dataset (Cantador et al.), not the older
    Last.fm-1K corpus; the two have different users and interaction counts.
    `user_artists.dat` is tab separated with a header and holds
    `userID, artistID, weight`; `artists.dat` maps the ids to readable names.
    """
    root = Path(root)
    if root.name != HETREC_LASTFM_2K and (root / HETREC_LASTFM_2K).is_dir():
        root = root / HETREC_LASTFM_2K

    interactions = []
    with (root / "user_artists.dat").open(encoding="utf-8") as handle:
        next(handle, None)  # header
        for line in handle:
            line = line.rstrip("\n")
            if not line:
                continue
            user, item, weight = line.split("\t")
            interactions.append(Interaction(user, item, float(weight)))

    names = {}
    with (root / "artists.dat").open(encoding="utf-8", errors="replace") as handle:
        next(handle, None)
        for line in handle:
            parts = line.rstrip("\n").split("\t")
            if len(parts) >= 2:
                names[parts[0]] = parts[1]

    return Dataset(HETREC_LASTFM_2K, interactions, names)


# Backwards-compatible name used by older scripts and result files.
load_lastfm_1k = load_hetrec_lastfm_2k
