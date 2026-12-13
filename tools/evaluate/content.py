"""Tag-based content features and the content/hybrid recommenders.

hetrec2011-lastfm-2k has no audio features, but it does have `user_taggedartists.dat`:
every user tagged artists with free-text tags. Aggregating those tags gives each
artist a TF-IDF vector, and the cosine between two artists is a content similarity
that works even when nobody co-listened to them (the cold-start case).

The aggregated model is built with the evaluated catalogue so IDF is computed on
the same artists the metrics can score. When the per-user tag model is used, a
listener's own tags are removed from the artist vectors used for that listener,
so the content model cannot peek at the test user's annotations.

Everything is standard library and uses an inverted tag index, so the full
artist-artist similarity matrix is never materialised.
"""

import heapq
import math
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path

import baselines
from loaders import HETREC_LASTFM_2K


@dataclass
class TagModel:
    """Global artist vectors plus the raw counts needed to remove one user."""

    vectors: dict
    idf: dict
    counts: dict
    user_counts: dict


def _build_vectors(counts, idf):
    vectors = {}
    for artist, tags in counts.items():
        vector = {tag: weight * idf[tag] for tag, weight in tags.items()}
        norm = math.sqrt(sum(value * value for value in vector.values()))
        if norm > 0:
            vectors[artist] = {tag: value / norm for tag, value in vector.items()}
    return vectors


def load_tag_model(root, catalog=None):
    """Read the tags once and return the global vectors and per-user counts.

    `catalog` limits the artists before IDF is computed, so hidden test-only
    artists cannot influence the weights or be recommended.
    """
    root = Path(root)
    if root.name != HETREC_LASTFM_2K and (root / HETREC_LASTFM_2K).is_dir():
        root = root / HETREC_LASTFM_2K

    allowed = set(catalog) if catalog is not None else None
    counts = defaultdict(lambda: defaultdict(int))
    user_counts = defaultdict(lambda: defaultdict(lambda: defaultdict(int)))
    with (root / "user_taggedartists.dat").open(encoding="utf-8") as handle:
        next(handle, None)  # header
        for line in handle:
            parts = line.rstrip("\n").split("\t")
            if len(parts) < 3:
                continue
            user, artist, tag = parts[0], parts[1], parts[2]
            if allowed is not None and artist not in allowed:
                continue
            counts[artist][tag] += 1
            user_counts[user][artist][tag] += 1

    if not counts:
        return TagModel({}, {}, {}, {})

    tag_artists = defaultdict(int)
    for tags in counts.values():
        for tag in tags:
            tag_artists[tag] += 1

    artist_count = len(counts)
    idf = {
        tag: math.log((1 + artist_count) / (1 + count)) + 1.0
        for tag, count in tag_artists.items()
    }

    return TagModel(
        _build_vectors(counts, idf),
        idf,
        {artist: dict(tags) for artist, tags in counts.items()},
        {
            user: {artist: dict(tags) for artist, tags in artists.items()}
            for user, artists in user_counts.items()
        },
    )


def load_artist_tags(root, catalog=None):
    """Return artist -> unit TF-IDF tag vector for the Last.fm benchmark.

    Kept as a plain-dictionary shortcut for callers that do not need the
    per-user counts used to avoid tag leakage.
    """
    return load_tag_model(root, catalog).vectors


def _adjusted_vector(model, user, artist):
    """The artist vector with this user's own tags removed, or None if empty."""
    base = dict(model.counts.get(artist, {}))
    if not base:
        return None
    for tag, count in model.user_counts.get(user, {}).get(artist, {}).items():
        remaining = base.get(tag, 0) - count
        if remaining > 0:
            base[tag] = remaining
        else:
            base.pop(tag, None)
    if not base:
        return None
    vector = {tag: weight * model.idf[tag] for tag, weight in base.items()}
    norm = math.sqrt(sum(value * value for value in vector.values()))
    if norm == 0:
        return None
    return {tag: value / norm for tag, value in vector.items()}


def _tag_index(artist_tags):
    """tag -> [(artist, weight)], the inverted index used for cosine scoring."""
    index = defaultdict(list)
    for artist, vector in artist_tags.items():
        for tag, weight in vector.items():
            index[tag].append((artist, weight))
    return dict(index)


def restrict_to_catalog(artist_tags, catalog):
    """Drop tagged artists that are not part of the evaluated catalogue.

    The tag file covers artists that never appear in `user_artists.dat`; leaving
    them in would let the content model recommend items the metrics cannot score
    (and push catalogue coverage above 100%).
    """
    allowed = set(catalog)
    return {
        artist: vector
        for artist, vector in artist_tags.items()
        if artist in allowed
    }


def content_score_map(user_items, artist_tags, catalog=None):
    """Content score of every candidate artist for every listener.

    The profile is turned into a tag-affinity vector, then every artist that
    shares a tag with the profile is scored by the dot product. Because the
    artist vectors are unit length, that dot product is the cosine.

    When `artist_tags` is a TagModel, each listener's own tags are removed from
    the vectors used for them, so their test annotations are not used to
    recommend their own items.
    """
    model = artist_tags if isinstance(artist_tags, TagModel) else None
    vectors = model.vectors if model is not None else artist_tags
    tag_index = _tag_index(vectors)
    allowed = set(catalog) if catalog is not None else None
    scores = {}
    for user, profile in user_items.items():
        own_tags = model.user_counts.get(user, {}) if model is not None else {}
        affinity = defaultdict(float)
        for artist, weight in profile.items():
            vector = _adjusted_vector(model, user, artist) if artist in own_tags else vectors.get(artist)
            if not vector:
                continue
            for tag, tag_weight in vector.items():
                affinity[tag] += weight * tag_weight

        if not affinity:
            scores[user] = {}
            continue

        raw = defaultdict(float)
        seen = set(profile)
        for tag, tag_affinity in affinity.items():
            for candidate, candidate_weight in tag_index.get(tag, ()):
                if candidate in seen:
                    continue
                if allowed is not None and candidate not in allowed:
                    continue
                raw[candidate] += tag_affinity * candidate_weight

        if model is not None:
            # The inverted index carried the user's own tags for artists they
            # annotated. Replace those scores with the adjusted vectors.
            for artist in own_tags:
                if artist in seen or (allowed is not None and artist not in allowed):
                    continue
                vector = _adjusted_vector(model, user, artist)
                if not vector:
                    raw.pop(artist, None)
                    continue
                raw[artist] = sum(affinity.get(tag, 0.0) * weight for tag, weight in vector.items())

        scores[user] = raw
    return scores


def rank_content(user_items, artist_tags, k, catalog=None):
    """Content-only baseline: the artists closest to the profile's tags."""
    scores = content_score_map(user_items, artist_tags, catalog)
    return {user: baselines._top(user_scores, k) for user, user_scores in scores.items()}


def blend_score_map(user_items, collaborative, content_scores, alpha):
    """Blend already-computed collaborative and content score maps.

    Each side is normalised to [0, 1] per listener before the blend, so a
    co-listening score with a large range cannot drown the cosine score. `alpha`
    is the collaborative share: 1.0 is plain item_knn, 0.0 is plain content.
    """
    blended = {}
    for user, profile in user_items.items():
        cooperative = collaborative.get(user, {})
        tagged = content_scores.get(user, {})

        collaborative_max = max(cooperative.values(), default=0.0)
        content_max = max(tagged.values(), default=0.0)

        combined = defaultdict(float)
        if collaborative_max > 0 and alpha > 0:
            for item, score in cooperative.items():
                combined[item] += alpha * (score / collaborative_max)
        if content_max > 0 and alpha < 1:
            for item, score in tagged.items():
                combined[item] += (1 - alpha) * (score / content_max)

        for item in profile:
            combined.pop(item, None)
        blended[user] = combined

    return blended


def rank_hybrid(user_items, item_users, artist_tags, k, alpha=0.5, neighbours=100, catalog=None):
    """Blend item co-listening with tag content."""
    collaborative = baselines.item_knn_scores(user_items, item_users, neighbours)
    content_scores = content_score_map(user_items, artist_tags, catalog)
    blended = blend_score_map(user_items, collaborative, content_scores, alpha)
    return {user: baselines._top(scores, k) for user, scores in blended.items()}
