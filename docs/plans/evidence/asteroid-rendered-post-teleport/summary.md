# Local performance measurements

Nearest-rank percentiles; milliseconds unless stated. Matrix steady phases exclude their first 30 seconds; field-separated samples begin after field readiness and a separate warmup. Raw CSVs remain adjacent to each peer.

Process/physics work statistics poll Godot Performance monitors, which can retain the same value for about one second. Their percentiles are monitor-sample statistics, not independent frame/physics-step durations. Step timings separately measure each synchronization callback with Stopwatch.

Host results:

| Dataset / run | Phase | Step p50 / p95 / p99 / max | Steps >16.67 ms | Publication p99 / max | Publications/s | Intervals >40 / >50 ms | Allocation MB/s | GC 0/1/2; pause ms | CPU % of one core |
| --- | --- | --- | ---: | --- | ---: | --- | ---: | --- | ---: |
| 10-players-run-1 | field_firing (short) | 1.186 / 1.921 / 2.169 / 52.298 | 1 | 34.402 / 84.109 | 30.000 | 1 / 1 | 0.757 | 1/1/0; 43.361 | 64.520 |

Client samples pooled within each run/phase; process rates are summed across clients:

| Dataset / run | Phase | Step p99 / max | Frame interval p99 / max | Arrival interval p99 / max | Allocation MB/s | Maximum RTT p99 |
| --- | --- | --- | --- | --- | ---: | ---: |
| 10-players-run-1 | field_firing | 0.497 / 29.274 | 17.610 / 45.912 | 34.179 / 83.633 | 6.467 | 20.185 |

Startup and workload outcomes:

| Dataset / run | Peers complete / expected | Loading → active min / max seconds | Accepted abilities | Transfer attempts | Item rejections |
| --- | ---: | --- | ---: | ---: | ---: |
| 10-players-run-1 | 10 / 10 | 21.295 / 45.998 | 303 | 0 | 0 |

Combat counters (whole run, including warmup; shot bytes include fan-out to ready peers):

| Dataset / peer | Accepted / presented shots | Hit / shield contacts | Shot MB sent | Shot staging / pending drops | VFX queue / audio drops | Muzzle / tracer / impact / shield pool drops |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| 10-players-run-1 / client-1 | 0 / 28890 | 8020 / 0 | 0.000 | 0 / 0 | 0 / 26595 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-2 | 0 / 28899 | 8026 / 0 | 0.000 | 0 / 0 | 0 / 26622 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-3 | 0 / 28899 | 8026 / 0 | 0.000 | 0 / 0 | 0 / 26622 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-4 | 0 / 28899 | 8026 / 0 | 0.000 | 0 / 0 | 0 / 26622 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-5 | 0 / 28899 | 8026 / 0 | 0.000 | 0 / 0 | 0 / 26622 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-6 | 0 / 28890 | 8017 / 0 | 0.000 | 0 / 0 | 0 / 26595 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-7 | 0 / 28733 | 7987 / 0 | 0.000 | 0 / 0 | 0 / 26447 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-8 | 0 / 28890 | 8017 / 0 | 0.000 | 0 / 0 | 0 / 26589 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-9 | 0 / 28890 | 8026 / 0 | 0.000 | 0 / 0 | 0 / 26622 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / host | 29304 / 29304 | 8228 / 0 | 17.660 | 0 / 0 | 0 / 26877 | 0 / 0 / 0 / 0 |

Interpretation limits:

- Combat scenario uses stationary shooters and durable hostile shield targets. It excludes equipment swaps and movement; firing scenario measures moving shooters without guaranteed impacts. SMG magazines/reloads reduce sustained accepted shots below the configured cadence.
- Shot byte counters count application event bytes after peer fan-out, not total transport bandwidth. Movement payload sizes are recorded separately; ENet framing, reliable gameplay traffic and retransmissions are not included.
- Engine frame/physics monitors are cached sampled values, not independent per-frame CPU observations; direct coordinator work timings are separate. Headless intervals do not measure rendered FPS or GPU work.
- Publication timing is host emission; client arrival records accepted application snapshots after validation, not UDP arrivals. Nominal-budget counts include ordinary timer jitter; >40/>50 ms counts show larger deviations.
- Process rates use the first/last 1 Hz samples inside each phase; their actual sample duration is retained in JSON. GC pauses are cumulative runtime pause time; no individual pause-event trace was collected.
- Client process rates are summed, while latency percentiles pool raw observations. CPU percentages use one logical core as 100%. Heap size updates at GC.
- Short/control runs are labeled and never establish the full 180-second steady workload. Endpoint recorder totals exclude CSV output but include startup; recorder-off controls have no raw hot-path samples.
- Approximate shared phase time adds the requested peer launch offset to its local recorder clock; process startup scheduling introduces small alignment differences.
- Frame interval tables use differences between recorder wall timestamps; JSON also retains Godot delta separately, which may be smoothed or clamped.
- Raw process.csv rtt_ms/jitter_ms columns contain SECONDS from NetworkClock despite their headers; summaries multiply by 1000. RTT is a smoothed probe estimate; jitter is smoothed absolute RTT deviation, not packet-arrival jitter.

Full per-peer distributions, over-budget counts/time/excess, process samples, lifecycle markers, endpoint totals, configuration arguments and workload outcomes are in summary.json.
