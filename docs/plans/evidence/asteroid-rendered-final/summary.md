# Local performance measurements

Nearest-rank percentiles; milliseconds unless stated. Matrix steady phases exclude their first 30 seconds; field-separated samples begin after field readiness and a separate warmup. Raw CSVs remain adjacent to each peer.

Process/physics work statistics poll Godot Performance monitors, which can retain the same value for about one second. Their percentiles are monitor-sample statistics, not independent frame/physics-step durations. Step timings separately measure each synchronization callback with Stopwatch.

Host results:

| Dataset / run | Phase | Step p50 / p95 / p99 / max | Steps >16.67 ms | Publication p99 / max | Publications/s | Intervals >40 / >50 ms | Allocation MB/s | GC 0/1/2; pause ms | CPU % of one core |
| --- | --- | --- | ---: | --- | ---: | --- | ---: | --- | ---: |
| 10-players-run-1 | field_firing (short) | 1.058 / 1.820 / 2.054 / 6.702 | 0 | 34.529 / 56.502 | 30.000 | 1 / 1 | 0.660 | 1/1/0; 41.574 | 68.029 |
| 5-players-run-1 | field_firing (short) | 0.633 / 1.013 / 1.214 / 20.733 | 1 | 34.135 / 42.769 | 30.000 | 1 / 0 | 0.420 | 1/1/0; 20.223 | 45.250 |

Client samples pooled within each run/phase; process rates are summed across clients:

| Dataset / run | Phase | Step p99 / max | Frame interval p99 / max | Arrival interval p99 / max | Allocation MB/s | Maximum RTT p99 |
| --- | --- | --- | --- | --- | ---: | ---: |
| 10-players-run-1 | field_firing | 0.519 / 33.147 | 17.627 / 50.624 | 49.778 / 66.910 | 6.425 | 23.610 |
| 5-players-run-1 | field_firing | 0.504 / 6.725 | 17.372 / 23.618 | 33.948 / 50.187 | 2.327 | 17.212 |

Startup and workload outcomes:

| Dataset / run | Peers complete / expected | Loading → active min / max seconds | Accepted abilities | Transfer attempts | Item rejections |
| --- | ---: | --- | ---: | ---: | ---: |
| 10-players-run-1 | 10 / 10 | 21.170 / 45.098 | 303 | 0 | 0 |
| 5-players-run-1 | 5 / 5 | 21.096 / 34.601 | 153 | 0 | 0 |

Combat counters (whole run, including warmup; shot bytes include fan-out to ready peers):

| Dataset / peer | Accepted / presented shots | Hit / shield contacts | Shot MB sent | Shot staging / pending drops | VFX queue / audio drops | Muzzle / tracer / impact / shield pool drops |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| 10-players-run-1 / client-1 | 0 / 29293 | 7379 / 0 | 0.000 | 0 / 0 | 0 / 27049 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-2 | 0 / 29313 | 7388 / 0 | 0.000 | 0 / 0 | 0 / 27078 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-3 | 0 / 29304 | 7370 / 0 | 0.000 | 0 / 0 | 0 / 27051 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-4 | 0 / 29313 | 7379 / 0 | 0.000 | 0 / 0 | 0 / 27060 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-5 | 0 / 29287 | 7370 / 0 | 0.000 | 0 / 0 | 0 / 27034 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-6 | 0 / 29284 | 7370 / 0 | 0.000 | 0 / 0 | 0 / 27040 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-7 | 0 / 29313 | 7379 / 0 | 0.000 | 0 / 0 | 0 / 27051 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-8 | 0 / 29253 | 7340 / 0 | 0.000 | 0 / 0 | 0 / 26991 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / client-9 | 0 / 29313 | 7387 / 0 | 0.000 | 0 / 0 | 0 / 27069 | 0 / 0 / 0 / 0 |
| 10-players-run-1 / host | 29727 / 29727 | 7587 / 0 | 17.900 | 0 / 0 | 0 / 27309 | 0 / 0 / 0 / 0 |
| 5-players-run-1 / client-1 | 0 / 14499 | 6196 / 0 | 0.000 | 0 / 0 | 0 / 12243 | 0 / 0 / 0 / 0 |
| 5-players-run-1 / client-2 | 0 / 14499 | 6187 / 0 | 0.000 | 0 / 0 | 0 / 12261 | 0 / 0 / 0 / 0 |
| 5-players-run-1 / client-3 | 0 / 14490 | 6187 / 0 | 0.000 | 0 / 0 | 0 / 12228 | 0 / 0 / 0 / 0 |
| 5-players-run-1 / client-4 | 0 / 14499 | 6187 / 0 | 0.000 | 0 / 0 | 0 / 12210 | 0 / 0 / 0 / 0 |
| 5-players-run-1 / host | 14751 / 14751 | 6338 / 0 | 3.945 | 0 / 0 | 0 / 12330 | 0 / 0 / 0 / 0 |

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
