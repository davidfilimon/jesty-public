# Offline evaluation

Experiments for the recommender in `jesty-server/Services/RecommendationService.cs`.
The offline scripts use only the Python standard library. The online runner
(`runner/`) is a small C# project that reuses the server's `RecommendationCore`,
so it needs the .NET SDK. Nothing here is part of the server build.

The data files are not committed: `datasets/` and `results/` are ignored.

## How to run

```sh
cd tools/evaluate
./download-datasets.sh
python3 run_offline.py --k 10
python3 -m unittest discover -s tests -t .
```

The download script fetches 2.5 MB once. The evaluation prints the table and writes
`results/hetrec-lastfm-2k.csv`; the unittest command checks the metrics, splits and the
synthetic listener generator. Keep comments off the command lines when pasting
into an interactive `zsh`: without `setopt interactive_comments`, `#` is passed as
an argument.

Useful flags: `--fraction` (holdout share), `--min-items`, `--seed`,
`--item-neighbours`, `--user-neighbours`, `--baselines`, `--out`,
`--content-alpha`, `--synthetic-users` and `--synthetic-profile-size`.

## Datasets

### HetRec Last.fm-2K (hetrec2011-lastfm-2k) — primary

This is the HetRec 2011 Last.fm-2K dataset (Cantador et al., 2011), **not** the
older Last.fm-1K corpus (Celma, 2010): 1,892 users, 17,632 artists and 92,834
user-artist pairs with play counts. The CLI accepts `hetrec-lastfm-2k`; the old
`lastfm1k` name is kept as an alias so previous commands and result files still
work. Use the correct name in the dissertation text.

| File | Shape | Used for |
| --- | --- | --- |
| `user_artists.dat` | `userID \t artistID \t weight` | taste profile, held-out evaluation |
| `artists.dat` | `id \t name \t url \t pictureURL` | readable names in the report |
| `user_taggedartists.dat` | `userID \t artistID \t tagID \t ...` | content features, next step |

### Million Playlist Dataset (MPD) — secondary

Track-level playlists, needed to evaluate the co-occurrence component at song level
(the Last.fm set is artist-level). It has to be requested from the challenge page
because the terms have to be accepted there, which is why the script cannot fetch it:
<https://www.aicrowd.com/challenges/spotify-million-playlist-dataset-challenge>

Start with a 1,000-playlist slice; the full archive is 5+ GB and not needed for a
first set of numbers.

## Protocol

- **Split**: a seeded per-user holdout — a seeded random 20% of each user's items goes
  to the test set, users with fewer than five interactions are dropped. The Last.fm set
  has no timestamps, so a temporal split is not possible here; this is the honest
  alternative and it is stated as a limitation. The server's own listening log does
  carry timestamps, so the online evaluation uses a temporal split.
- **Metrics**: recall@k, NDCG@k, MAP@k, catalogue coverage, and novelty (mean
  self-information of the recommendations). A method that wins recall while
  recommending the same ten artists to everyone is visible in coverage and novelty.
- **Baselines**:
  - `random` — seeded, the floor;
  - `popularity` — global play counts minus what the user already has;
  - `item_knn` — items co-listened with the user's items, cosine over listeners;
  - `user_knn` — what listeners with overlapping taste also liked, which is one of
    the signals the server already uses.
- **Efficiency**: co-occurrence is counted by walking each item's listeners, so peak
  memory is one item's neighbourhood instead of a full item x item matrix. No
  numerical package is required.

## Simulating listeners (cold start)

The benchmark already evaluates 1,892 real users independently, so the reported
numbers are already averaged over many listeners. For controlled cold-start
scenarios, sample synthetic listeners from real taste profiles:

```sh
python3 run_offline.py --synthetic-users 500 --synthetic-profile-size 12 --k 10
```

Each synthetic listener borrows a random subset of one real listener's items, so
the taste stays coherent while the profile can be made as short as a new user.
Run it with `--synthetic-profile-size` 6, 10, 20 and 40 to see how the models
behave as profiles get shorter. Keep the profile size at least `--min-items`
(default 5), otherwise the split drops every synthetic user.

## Reference run (seed 42, fraction 0.2, k 10)

```
dataset hetrec2011-lastfm-2k | users 1877 | items 15413 | train 74239 | test 18562

model         recall@k   ndcg@k   map@k  coverage  novelty
random          0.0007   0.0006  0.0002    0.7017    9.984
popularity      0.0732   0.0827  0.0374    0.0017    2.422
item_knn        0.1695   0.2012  0.1058     0.222    5.246
user_knn        0.1793   0.2118  0.1107    0.0359     3.53
```

Read it as: `popularity` recommends almost the same artists to everyone (coverage
0.0017); `item_knn` nearly doubles users' recall and covers a fifth of the catalogue
while staying novel; `user_knn` is slightly better on recall but collapses coverage,
which is exactly the trade-off the hybrid has to balance.

## Content and hybrid

`content.py` builds an artist tag vector from `user_taggedartists.dat`, weights the
tags by inverse document frequency, and scores candidates by cosine similarity to
the listener's profile. `hybrid` blends the normalised item_knn score with the
content score (`--content-alpha`, default 0.5). Tagged artists outside the
evaluated catalogue are dropped first, otherwise the content model could recommend
items the metrics cannot score.

```sh
python3 run_offline.py --k 10 --baselines popularity,item_knn,user_knn,content,hybrid
```

Same protocol (seed 42, fraction 0.2, k 10):

```
model         recall@k   ndcg@k   map@k  coverage  novelty
popularity      0.0732   0.0827  0.0374    0.0017    2.422
item_knn        0.1695   0.2012  0.1058     0.222    5.246
user_knn        0.1793   0.2118  0.1107    0.0359    3.528
content          0.115   0.1241   0.056     0.151    6.517
hybrid          0.1921   0.2214  0.1156    0.1599    4.944
```

`hybrid` has the best recall, NDCG and MAP while covering 4.5x more of the
catalogue than `user_knn`. `content` alone is weaker on rich profiles but is the
model that works when there is little co-listening history.

### Cold start

500 synthetic listeners per profile size, recall@10 (mean ± std across 5 seeds):

| profile | popularity | item_knn | user_knn | content | hybrid |
| --- | --- | --- | --- | --- | --- |
| 6 items | 0.0806 ± 0.0237 | 0.0180 ± 0.0126 | 0.0347 ± 0.0106 | 0.1329 ± 0.0255 | 0.1314 ± 0.0247 |
| 12 items | 0.0758 ± 0.0183 | 0.0348 ± 0.0059 | 0.0958 ± 0.0168 | 0.1314 ± 0.0173 | 0.1268 ± 0.0203 |
| 20 items | 0.0752 ± 0.0092 | 0.0513 ± 0.0047 | 0.1183 ± 0.0101 | 0.1280 ± 0.0094 | 0.1404 ± 0.0077 |

The crossover is the result to report: with six items only tags know enough to
beat popularity; with twenty, co-listening catches up and the hybrid is close to
the best recall with the best NDCG/MAP. `--content-alpha` is fixed at 0.5 here;
tune it on a validation split rather than the test set.

## Online evaluation (the server's log)

`run-online.sh` produces the tables for the deployed recommender from the
server's `play_events` (PostgreSQL), using `runner/`, which calls the same
`RecommendationCore` the API runs:

```sh
./run-online.sh                  # export results/snapshot.json, then every ablation
./run-online.sh --refresh        # export a new snapshot first
./run-online.sh --measure both   # discovery + "all" sensitivity
```

It reads the database password from `POSTGRES_PASSWORD` in `/opt/jesty/.env`
(asking `sudo` for just that value when the file is not readable; override the
file with `$JESTY_ENV_FILE`, or pass `--connection` / set `$JESTY_DB`), writes
`results/online.md` and `results/online.csv`, and reuses the
snapshot on later runs so the numbers do not drift as more music is played. The
CSV has one row per variant and user:

```
variant,user,sessions,recall_mean,recall_std,ndcg_mean,ndcg_std,map_mean,map_std,k,min_history,target,measure,content_mode
```

`variant` is `none` (full model), `content`, `recency`, `diversity` or `popularity` — the named
part is the one switched off. The baselines are `baseline-popularity`,
`baseline-recency` and `baseline-random`, so they never share a name with the
ablation that switches the same signal off. `user` is `all` for the aggregate row when more
than one listener is scored. Extra options (`--k`, `--min-history`,
`--target any`, `--content-mode discovery`, `--user`) are forwarded to the
runner.

The snapshot now exports `ListenedSeconds`, `DurationSeconds`, `Completed` and
`Skipped`, and the runner feeds all of them to `RecommendationCore`, so plays
weigh by engagement instead of counting as flat positives. Skips are no longer
filtered out before ranking: the scorer penalises them itself. Numbers produced
before this change are not directly comparable with a fresh run.

Run it as the normal user, not with `sudo`: the build would leave root-owned
files under `runner/obj`. Only the online evaluation describes the deployed
system; the offline numbers above use artist-level tags and have no timestamps,
playlists or audio.

## Next steps

- Tune `--content-alpha` on a validation split and report the sensitivity.
- Session-based evaluation on the MPD slice or on the server's own `play_events`
  (the Last.fm set has no timestamps).
- Repeat the final runs with several seeds and report mean ± standard deviation.
- `run_offline.py --baselines ...` already compares any subset, so new models plug in
  as another `rank_*` function.
