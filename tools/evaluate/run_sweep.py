"""Multi-seed sweep with a validation-tuned hybrid, for the thesis tables.

For every seed the users are split three ways (train / validation / test). The
hybrid alpha is chosen on validation only, then every model is scored on the
untouched test split. Results are reported as mean ± standard deviation across
seeds, which is what the results chapter needs.

    python3 run_sweep.py --seeds 1,2,3,4,5 --k 10

Cold-start is the same protocol repeated on sampled taste profiles; use
`--no-synthetic` to skip it.
"""

import argparse
import statistics
import sys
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

MODELS = ["random", "popularity", "item_knn", "user_knn", "content", "hybrid"]
ACCURACY = ["recall", "ndcg", "map"]
EXTRAS = ["coverage", "novelty"]


def parse_values(value, cast):
    return [cast(part) for part in value.split(",") if part.strip()]


def relevant_by_user(interactions):
    relevant = defaultdict(set)
    for interaction in interactions:
        relevant[interaction.user].add(interaction.item)
    return relevant


def choose_alpha(user_items, collaborative, content_scores, popularity,
                 validation, catalog_size, k, alphas):
    """Pick the hybrid alpha on validation, never on test."""
    if not validation:
        return 0.5

    relevant = relevant_by_user(validation)
    best_key = None
    chosen = alphas[0]
    for alpha in alphas:
        blended = content.blend_score_map(user_items, collaborative, content_scores, alpha)
        rankings = {
            user: baselines._top(scores, k)
            for user, scores in blended.items()
        }
        summary = metrics.evaluate(
            rankings, relevant, k, popularity, catalog_size, len(user_items))
        key = (round(summary["ndcg"], 6), round(summary["recall"], 6))
        if best_key is None or key > best_key:
            best_key = key
            chosen = alpha
    return chosen


def _masked_top(scores, k, blocked):
    """Top-k from a score map with the blocked items removed."""
    if blocked:
        scores = {item: score for item, score in scores.items() if item not in blocked}
    return baselines._top(scores, k)


def rank_all(user_items, item_users, catalog, k, seed, args,
             collaborative, content_scores, alpha, exclude=None):
    """Rankings for every model, reusing the two expensive score maps.

    `exclude` holds items to keep out of the candidate pool, per user. The sweep
    passes the validation items here when scoring test: they were held out for
    tuning, so predicting one must not be counted as a plain miss.
    """
    blended = content.blend_score_map(user_items, collaborative, content_scores, alpha)
    exclude = exclude or {}

    def blocked(user):
        return exclude.get(user, set())

    return {
        "random": baselines.rank_random(user_items, catalog, k, seed, exclude),
        "popularity": baselines.rank_popularity(user_items, item_users, k, exclude),
        "item_knn": {
            user: _masked_top(scores, k, blocked(user))
            for user, scores in collaborative.items()
        },
        "user_knn": baselines.rank_user_knn(
            user_items, item_users, k, args.user_neighbours, exclude),
        "content": {
            user: _masked_top(scores, k, blocked(user))
            for user, scores in content_scores.items()
        },
        "hybrid": {
            user: _masked_top(scores, k, blocked(user))
            for user, scores in blended.items()
        },
    }


def evaluate_seed(interactions, tag_data, seed, args, tag_sources=None):
    train, validation, test = splits.train_validation_test(
        interactions,
        validation_fraction=args.validation_fraction,
        test_fraction=args.test_fraction,
        min_items=args.min_items,
        seed=seed,
    )
    if not train or not test:
        raise SystemExit("The split left no train/test rows; lower --min-items.")

    user_items, item_users = baselines.build_index(train)
    # Only items seen in training can be recommended; test-only artists must not
    # be scorable by content/random while CF cannot reach them.
    catalog = sorted(item_users)
    catalog_set = set(catalog)
    popularity = baselines.item_popularity(item_users)
    catalog_size = len(catalog)
    user_count = len(user_items)

    # Build the tag model on this seed's training catalogue so IDF is not
    # influenced by test-only artists. Synthetic listeners then borrow their
    # source listener's tag counts so those tags are removed for them.
    artist_tags = content.load_tag_model(tag_data, catalog)
    if tag_sources:
        for sim_user, source in tag_sources.items():
            tags = artist_tags.user_counts.get(source)
            if tags:
                artist_tags.user_counts[sim_user] = tags

    collaborative = baselines.item_knn_scores(user_items, item_users, args.item_neighbours)
    content_scores = content.content_score_map(user_items, artist_tags, catalog)

    alpha = choose_alpha(
        user_items, collaborative, content_scores, popularity,
        validation, catalog_size, args.k, args.alphas)

    # Validation items were held out for tuning; keep them out of the candidate
    # pool when scoring test so predicting them is not counted as a miss.
    validation_items = defaultdict(set)
    for interaction in validation:
        validation_items[interaction.user].add(interaction.item)

    rankings = rank_all(
        user_items, item_users, catalog, args.k, seed, args,
        collaborative, content_scores, alpha, exclude=validation_items)

    relevant = relevant_by_user(
        interaction for interaction in test if interaction.item in catalog_set
    )
    summaries = {
        model: metrics.evaluate(
            rankings[model], relevant, args.k, popularity, catalog_size, user_count)
        for model in MODELS
    }
    return summaries, alpha


def aggregate(per_seed):
    summary = {}
    for model in MODELS:
        summary[model] = {}
        for metric in ACCURACY + EXTRAS:
            values = [result[model][metric] for result in per_seed]
            summary[model][metric] = (
                statistics.mean(values),
                statistics.stdev(values) if len(values) > 1 else 0.0,
            )
    return summary


def write_output(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    print(f"Wrote {path}")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--dataset",
        choices=["hetrec-lastfm-2k", "lastfm1k"],
        default="hetrec-lastfm-2k",
    )
    parser.add_argument("--data", type=Path, default=DEFAULT_DATA)
    parser.add_argument("--seeds", default="1,2,3,4,5")
    parser.add_argument("--k", type=int, default=10)
    parser.add_argument("--validation-fraction", type=float, default=0.1)
    parser.add_argument("--test-fraction", type=float, default=0.2)
    parser.add_argument("--min-items", type=int, default=5)
    parser.add_argument("--alphas", default="0,0.25,0.5,0.75,1")
    parser.add_argument("--item-neighbours", type=int, default=100)
    parser.add_argument("--user-neighbours", type=int, default=50)
    parser.add_argument("--synthetic-users", type=int, default=500)
    parser.add_argument("--synthetic-profile-sizes", default="6,12,20")
    parser.add_argument("--no-synthetic", action="store_true")
    parser.add_argument("--out", type=Path, default=HERE / "results" / "sweep.md")
    args = parser.parse_args(argv)

    args.seeds = parse_values(args.seeds, int)
    args.alphas = sorted(set(parse_values(args.alphas, float)))
    profile_sizes = parse_values(args.synthetic_profile_sizes, int)

    dataset = loaders.load_hetrec_lastfm_2k(args.data)

    lines = []

    def emit(line=""):
        print(line)
        lines.append(line)

    real_runs = []
    real_alphas = []
    for seed in args.seeds:
        summary, alpha = evaluate_seed(
            dataset.interactions, args.data, seed, args)
        real_runs.append(summary)
        real_alphas.append(alpha)
        print(f"seed {seed}: alpha={alpha:g}", file=sys.stderr)

    real_summary = aggregate(real_runs)
    emit(f"## Sweep: {len(args.seeds)} seeds, k={args.k}, "
         f"{int(args.test_fraction * 100)}% test, {int(args.validation_fraction * 100)}% validation")
    emit()
    emit(f"Validation-tuned alpha per seed: {', '.join(f'{a:g}' for a in real_alphas)} "
         f"(mean {statistics.mean(real_alphas):.2f})")
    emit()
    emit(f"| model | recall@{args.k} | NDCG@{args.k} | MAP@{args.k} | coverage | novelty |")
    emit("| --- | ---: | ---: | ---: | ---: | ---: |")
    for model in MODELS:
        cells = []
        for metric in ACCURACY:
            mean, std = real_summary[model][metric]
            cells.append(f"{mean:.4f} ± {std:.4f}")
        for metric in EXTRAS:
            mean, std = real_summary[model][metric]
            cells.append(f"{mean:.3f} ± {std:.3f}")
        emit(f"| {model} | " + " | ".join(cells) + " |")
    emit()

    if not args.no_synthetic:
        cold_results = {}
        for size in profile_sizes:
            runs = []
            alphas = []
            for seed in args.seeds:
                source_map = {}
                synthetic = simulation.synthesize_users(
                    dataset.interactions, args.synthetic_users, size, seed,
                    source_map=source_map)
                summary, alpha = evaluate_seed(
                    synthetic, args.data, seed, args, tag_sources=source_map)
                runs.append(summary)
                alphas.append(alpha)
                print(f"sim {size} seed {seed}: alpha={alpha:g}", file=sys.stderr)
            cold_results[size] = {"summary": aggregate(runs), "alphas": alphas}

        emit(f"### Cold start — recall@{args.k} (mean ± std across seeds)")
        emit()
        emit("| profile | " + " | ".join(MODELS) + " |")
        emit("| --- | " + " | ".join("---:" for _ in MODELS) + " |")
        for size in profile_sizes:
            summary = cold_results[size]["summary"]
            cells = [
                f"{summary[model]['recall'][0]:.4f} ± {summary[model]['recall'][1]:.4f}"
                for model in MODELS
            ]
            emit(f"| {size} artists | " + " | ".join(cells) + " |")
        emit()
        emit("Tuned alpha per profile size (mean): " + ", ".join(
            f"{size} → {statistics.mean(cold_results[size]['alphas']):.2f}"
            for size in profile_sizes))
        emit()

    write_output(args.out, "\n".join(lines) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
