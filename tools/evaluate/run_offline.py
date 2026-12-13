"""Compare recommendation baselines on a dataset and write the numbers.

    python3 run_offline.py --dataset hetrec-lastfm-2k --k 10

The output is a table on stdout and a CSV (recall, ndcg, map, coverage, novelty)
next to the dataset, so results can be pasted into the dissertation and the run
can be repeated with the same seed.
"""

import argparse
import csv
import sys
import time
from collections import defaultdict
from pathlib import Path

import baselines
import content
import loaders
import metrics
import simulation
import splits

HERE = Path(__file__).resolve().parent
DEFAULT_DATA = HERE / "datasets"

DATASETS = {
    "hetrec-lastfm-2k": loaders.load_hetrec_lastfm_2k,
    # Alias kept so old commands and result files still work.
    "lastfm1k": loaders.load_hetrec_lastfm_2k,
}

FIELDS = ["model", "users", "k", "recall", "ndcg", "map", "coverage", "novelty", "seconds"]


def run(name, user_items, item_users, catalog, k, args, artist_tags):
    if name == "random":
        return baselines.rank_random(user_items, catalog, k, args.seed)
    if name == "popularity":
        return baselines.rank_popularity(user_items, item_users, k)
    if name == "item_knn":
        return baselines.rank_item_knn(user_items, item_users, k, args.item_neighbours)
    if name == "user_knn":
        return baselines.rank_user_knn(user_items, item_users, k, args.user_neighbours)
    if name == "content":
        return content.rank_content(user_items, artist_tags, k, catalog)
    if name == "hybrid":
        return content.rank_hybrid(
            user_items,
            item_users,
            artist_tags,
            k,
            args.content_alpha,
            args.item_neighbours,
            catalog,
        )
    raise SystemExit(f"Unknown baseline: {name}")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset", choices=sorted(DATASETS), default="hetrec-lastfm-2k")
    parser.add_argument("--data", type=Path, default=DEFAULT_DATA)
    parser.add_argument("--fraction", type=float, default=0.2,
                        help="share of each user's items held out for testing")
    parser.add_argument("--min-items", type=int, default=5,
                        help="users with fewer interactions are skipped")
    parser.add_argument("--k", type=int, default=10)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--item-neighbours", type=int, default=100)
    parser.add_argument("--user-neighbours", type=int, default=50)
    parser.add_argument(
        "--content-alpha",
        type=float,
        default=0.5,
        help="collaborative share of the hybrid (1 = item_knn, 0 = content)",
    )
    parser.add_argument("--baselines", default="random,popularity,item_knn,user_knn")
    parser.add_argument(
        "--synthetic-users",
        type=int,
        default=0,
        help="replace the real users with N sampled taste profiles (cold-start simulation)",
    )
    parser.add_argument(
        "--synthetic-profile-size",
        type=int,
        default=12,
        help="items per synthetic listener; keep it at least --min-items",
    )
    parser.add_argument("--out", type=Path, default=None,
                        help="CSV path; defaults to results/<dataset>.csv")
    args = parser.parse_args(argv)

    dataset = DATASETS[args.dataset](args.data)
    source_map = {}
    if args.synthetic_users:
        dataset = loaders.Dataset(
            f"{dataset.name}-sim",
            simulation.synthesize_users(
                dataset.interactions,
                args.synthetic_users,
                args.synthetic_profile_size,
                args.seed,
                source_map=source_map,
            ),
            dataset.item_names,
        )
    train, test = splits.holdout_per_user(
        dataset.interactions, args.fraction, args.min_items, args.seed)
    if not train:
        raise SystemExit("The split left no training interactions; lower --min-items.")

    user_items, item_users = baselines.build_index(train)
    # Only items seen in training are reachable recommendations. Keeping test-only
    # artists in the catalogue let content/random score items that CF could never
    # return, which made the comparison unfair.
    catalog = sorted(item_users)
    catalog_set = set(catalog)
    popularity = baselines.item_popularity(item_users)
    relevant = defaultdict(set)
    for interaction in test:
        if interaction.item in catalog_set:
            relevant[interaction.user].add(interaction.item)

    if args.synthetic_users:
        print(f"synthetic users {args.synthetic_users} | profile {args.synthetic_profile_size} items each")
    print(f"dataset {dataset.name} | users {len(user_items)} | items {len(catalog)} | "
          f"train {len(train)} | test {len(test)} | k {args.k} | seed {args.seed}")

    names = [value.strip() for value in args.baselines.split(",") if value.strip()]
    needs_tags = any(name in ("content", "hybrid") for name in names)
    artist_tags = None
    if needs_tags:
        # The model is built on the training catalogue and knows each user's own
        # tags so they can be removed when scoring that user.
        artist_tags = content.load_tag_model(args.data, catalog)
        # A synthetic listener borrows a real listener's items, so that listener's
        # own tags must be removed when scoring the synthetic profile too.
        for sim_user, source in source_map.items():
            tags = artist_tags.user_counts.get(source)
            if tags:
                artist_tags.user_counts[sim_user] = tags

    rows = []
    for name in names:
        started = time.perf_counter()
        rankings = run(name, user_items, item_users, catalog, args.k, args, artist_tags)
        elapsed = time.perf_counter() - started
        summary = metrics.evaluate(
            rankings, relevant, args.k, popularity, len(catalog), len(user_items))
        rows.append({
            "model": name,
            "users": summary["users"],
            "k": args.k,
            "recall": round(summary["recall"], 4),
            "ndcg": round(summary["ndcg"], 4),
            "map": round(summary["map"], 4),
            "coverage": round(summary["coverage"], 4),
            "novelty": round(summary["novelty"], 3),
            "seconds": round(elapsed, 1),
        })

    print()
    print(f"{'model':<12}{'recall@k':>10}{'ndcg@k':>9}{'map@k':>8}{'coverage':>10}{'novelty':>9}")
    for row in rows:
        print(f"{row['model']:<12}{row['recall']:>10}{row['ndcg']:>9}{row['map']:>8}"
              f"{row['coverage']:>10}{row['novelty']:>9}")

    out = args.out or HERE / "results" / f"{args.dataset}.csv"
    out.parent.mkdir(parents=True, exist_ok=True)
    with out.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(handle, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(rows)
    print(f"\nWrote {out}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
