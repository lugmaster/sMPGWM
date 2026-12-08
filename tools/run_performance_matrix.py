"""Isolated normal-startup local performance matrix; opt-in test driver.""" # TEST-SUPPORT: PERF-RUN-001 | Tests: sMPGWM.Tests.PerformanceProcessTests
from pathlib import Path # TEST-SUPPORT: PERF-RUN-002 | Tests: sMPGWM.Tests.PerformanceProcessTests
import argparse, hashlib, json, os, re, shutil, socket, subprocess, tempfile, time, zipfile, platform # TEST-SUPPORT: PERF-RUN-003 | Tests: sMPGWM.Tests.PerformanceProcessTests
ROOT = Path(__file__).resolve().parents[1] # TEST-SUPPORT: PERF-RUN-004 | Tests: sMPGWM.Tests.PerformanceProcessTests
from performance_sources import import_project_if_needed, select_source_root, source_identity, stage_project
import heapq, random, selectors, threading # TEST-SUPPORT: PERF-PROXY-001 | Tests: sMPGWM.Tests.PerformanceProcessTests

class DatagramProxy: # TEST-SUPPORT: PERF-PROXY-002 | Tests: sMPGWM.Tests.PerformanceProcessTests
    def __init__(self, host_port, profile): # TEST-SUPPORT: PERF-PROXY-003 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.profile = profile # TEST-SUPPORT: PERF-PROXY-004 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.minimum, self.maximum, self.loss = (0.02, 0.06, 0.01) if profile == "moderate" else (0.06, 0.14, 0.05) # TEST-SUPPORT: PERF-PROXY-005 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.random = random.Random(1042) # TEST-SUPPORT: PERF-PROXY-006 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.stop = threading.Event() # TEST-SUPPORT: PERF-PROXY-007 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.listener = socket.socket(socket.AF_INET, socket.SOCK_DGRAM) # TEST-SUPPORT: PERF-PROXY-008 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.listener.bind(("127.0.0.1", 0)) # TEST-SUPPORT: PERF-PROXY-009 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.listener.setblocking(False) # TEST-SUPPORT: PERF-PROXY-010 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.port = self.listener.getsockname()[1] # TEST-SUPPORT: PERF-PROXY-011 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.host = ("127.0.0.1", host_port) # TEST-SUPPORT: PERF-PROXY-012 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.selector = selectors.DefaultSelector() # TEST-SUPPORT: PERF-PROXY-013 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.selector.register(self.listener, selectors.EVENT_READ, None) # TEST-SUPPORT: PERF-PROXY-014 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.peers = {} # TEST-SUPPORT: PERF-PROXY-015 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.pending = [] # TEST-SUPPORT: PERF-PROXY-016 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.serial = 0 # TEST-SUPPORT: PERF-PROXY-017 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.error = None # TEST-SUPPORT: PERF-PROXY-018 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.maximum_pending = 0 # TEST-SUPPORT: PERF-PROXY-019 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.counts = {direction: dict(datagrams=0, bytes=0, dropped=0, forwarded=0, forwardedBytes=0, socketErrors=0) for direction in ("client_to_host", "host_to_client")} # TEST-SUPPORT: PERF-PROXY-020 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.thread = threading.Thread(target=self.run, name="performance-udp-proxy", daemon=True) # TEST-SUPPORT: PERF-PROXY-021 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.thread.start() # TEST-SUPPORT: PERF-PROXY-022 | Tests: sMPGWM.Tests.PerformanceProcessTests

    def run(self): # TEST-SUPPORT: PERF-PROXY-023 | Tests: sMPGWM.Tests.PerformanceProcessTests
        try: # TEST-SUPPORT: PERF-PROXY-024 | Tests: sMPGWM.Tests.PerformanceProcessTests
            while not self.stop.is_set(): # TEST-SUPPORT: PERF-PROXY-025 | Tests: sMPGWM.Tests.PerformanceProcessTests
                for key, _ in self.selector.select(0.002): # TEST-SUPPORT: PERF-PROXY-026 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    direction = "client_to_host" if key.fileobj is self.listener else "host_to_client" # TEST-SUPPORT: PERF-PROXY-027 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    counters = self.counts[direction] # TEST-SUPPORT: PERF-PROXY-028 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    try: # TEST-SUPPORT: PERF-PROXY-029 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        data, sender = key.fileobj.recvfrom(65535) # TEST-SUPPORT: PERF-PROXY-030 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    except BlockingIOError: # TEST-SUPPORT: PERF-PROXY-031 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        continue # TEST-SUPPORT: PERF-PROXY-032 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    except OSError: # TEST-SUPPORT: PERF-PROXY-033 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        counters["socketErrors"] += 1 # TEST-SUPPORT: PERF-PROXY-034 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        continue # TEST-SUPPORT: PERF-PROXY-035 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    counters["datagrams"] += 1 # TEST-SUPPORT: PERF-PROXY-036 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    counters["bytes"] += len(data) # TEST-SUPPORT: PERF-PROXY-037 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    if key.fileobj is self.listener: # TEST-SUPPORT: PERF-PROXY-038 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        if sender not in self.peers: # TEST-SUPPORT: PERF-PROXY-039 | Tests: sMPGWM.Tests.PerformanceProcessTests
                            outgoing = socket.socket(socket.AF_INET, socket.SOCK_DGRAM) # TEST-SUPPORT: PERF-PROXY-040 | Tests: sMPGWM.Tests.PerformanceProcessTests
                            outgoing.bind(("127.0.0.1", 0)) # TEST-SUPPORT: PERF-PROXY-041 | Tests: sMPGWM.Tests.PerformanceProcessTests
                            outgoing.setblocking(False) # TEST-SUPPORT: PERF-PROXY-042 | Tests: sMPGWM.Tests.PerformanceProcessTests
                            self.selector.register(outgoing, selectors.EVENT_READ, sender) # TEST-SUPPORT: PERF-PROXY-043 | Tests: sMPGWM.Tests.PerformanceProcessTests
                            self.peers[sender] = outgoing # TEST-SUPPORT: PERF-PROXY-044 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        destination, address = self.peers[sender], self.host # TEST-SUPPORT: PERF-PROXY-045 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    else: # TEST-SUPPORT: PERF-PROXY-046 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        destination, address = self.listener, key.data # TEST-SUPPORT: PERF-PROXY-047 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    if self.random.random() < self.loss: # TEST-SUPPORT: PERF-PROXY-048 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        counters["dropped"] += 1 # TEST-SUPPORT: PERF-PROXY-049 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        continue # TEST-SUPPORT: PERF-PROXY-050 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    self.serial += 1 # TEST-SUPPORT: PERF-PROXY-051 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    due = time.monotonic() + self.random.uniform(self.minimum, self.maximum) # TEST-SUPPORT: PERF-PROXY-052 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    heapq.heappush(self.pending, (due, self.serial, destination, address, data, direction)) # TEST-SUPPORT: PERF-PROXY-053 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    self.maximum_pending = max(self.maximum_pending, len(self.pending)) # TEST-SUPPORT: PERF-PROXY-054 | Tests: sMPGWM.Tests.PerformanceProcessTests
                now = time.monotonic() # TEST-SUPPORT: PERF-PROXY-055 | Tests: sMPGWM.Tests.PerformanceProcessTests
                while self.pending and self.pending[0][0] <= now: # TEST-SUPPORT: PERF-PROXY-056 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    _, _, destination, address, data, direction = heapq.heappop(self.pending) # TEST-SUPPORT: PERF-PROXY-057 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    counters = self.counts[direction] # TEST-SUPPORT: PERF-PROXY-058 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    try: # TEST-SUPPORT: PERF-PROXY-059 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        sent = destination.sendto(data, address) # TEST-SUPPORT: PERF-PROXY-060 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        counters["forwarded"] += 1 # TEST-SUPPORT: PERF-PROXY-061 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        counters["forwardedBytes"] += sent # TEST-SUPPORT: PERF-PROXY-062 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    except OSError: # TEST-SUPPORT: PERF-PROXY-063 | Tests: sMPGWM.Tests.PerformanceProcessTests
                        counters["socketErrors"] += 1 # TEST-SUPPORT: PERF-PROXY-064 | Tests: sMPGWM.Tests.PerformanceProcessTests
        except Exception as error: # TEST-SUPPORT: PERF-PROXY-065 | Tests: sMPGWM.Tests.PerformanceProcessTests
            self.error = repr(error) # TEST-SUPPORT: PERF-PROXY-066 | Tests: sMPGWM.Tests.PerformanceProcessTests
        finally: # TEST-SUPPORT: PERF-PROXY-067 | Tests: sMPGWM.Tests.PerformanceProcessTests
            for outgoing in self.peers.values(): # TEST-SUPPORT: PERF-PROXY-068 | Tests: sMPGWM.Tests.PerformanceProcessTests
                outgoing.close() # TEST-SUPPORT: PERF-PROXY-069 | Tests: sMPGWM.Tests.PerformanceProcessTests
            self.listener.close() # TEST-SUPPORT: PERF-PROXY-070 | Tests: sMPGWM.Tests.PerformanceProcessTests
            self.selector.close() # TEST-SUPPORT: PERF-PROXY-071 | Tests: sMPGWM.Tests.PerformanceProcessTests

    def finish(self, path): # TEST-SUPPORT: PERF-PROXY-072 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.stop.set() # TEST-SUPPORT: PERF-PROXY-073 | Tests: sMPGWM.Tests.PerformanceProcessTests
        self.thread.join(timeout=5) # TEST-SUPPORT: PERF-PROXY-074 | Tests: sMPGWM.Tests.PerformanceProcessTests
        if self.thread.is_alive(): # TEST-SUPPORT: PERF-PROXY-075 | Tests: sMPGWM.Tests.PerformanceProcessTests
            raise RuntimeError("Impairment proxy did not stop.") # TEST-SUPPORT: PERF-PROXY-076 | Tests: sMPGWM.Tests.PerformanceProcessTests
        report = dict(profile=self.profile, seed=1042, delaySecondsEachDirection=[self.minimum,self.maximum], delayDistribution="uniform", lossProbabilityEachDirection=self.loss, mechanism="localhost UDP datagram proxy; delay-induced reordering; no duplication or bandwidth limit", listenerPort=self.port, hostPort=self.host[1], peers=len(self.peers), counters=self.counts, pendingAtStop=len(self.pending), maximumPending=self.maximum_pending, error=self.error) # TEST-SUPPORT: PERF-PROXY-077 | Tests: sMPGWM.Tests.PerformanceProcessTests
        path.write_text(json.dumps(report, indent=2)) # TEST-SUPPORT: PERF-PROXY-078 | Tests: sMPGWM.Tests.PerformanceProcessTests
        if self.error is not None: # TEST-SUPPORT: PERF-PROXY-FINISH-ERROR-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
            raise RuntimeError("Impairment proxy failed: " + self.error) # TEST-SUPPORT: PERF-PROXY-FINISH-ERROR-2 | Tests: sMPGWM.Tests.PerformanceProcessTests

TEST = "sMPGWM.Tests.PerformanceProcessTests" # TEST-SUPPORT: PERF-RUN-005 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser = argparse.ArgumentParser() # TEST-SUPPORT: PERF-RUN-006 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--source-root", help="Production source checkout/archive; instrumentation and fixtures come from this harness.")
parser.add_argument("--source-revision", help="Revision label for an archived source root; staged hashes remain authoritative.")
parser.add_argument("--output", required=True) # TEST-SUPPORT: PERF-RUN-007 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--players", type=int, nargs="+", default=[5,10]) # TEST-SUPPORT: PERF-RUN-008 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--repeats", type=int, default=3) # TEST-SUPPORT: PERF-RUN-009 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--seconds", type=float, default=630) # TEST-SUPPORT: PERF-RUN-010 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--scenario", default="matrix") # TEST-SUPPORT: PERF-RUN-011 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--weapons", type=int, choices=[0,9], default=0) # TEST-SUPPORT: PERF-FIRE-LOAD-001 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--weapon-rate", type=int, choices=[15,60], default=15) # TEST-SUPPORT: PERF-FIRE-LOAD-002 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--configuration", default="Release", choices=["Debug","Release"]) # TEST-SUPPORT: PERF-RUN-012 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--diagnostic", action="store_true") # TEST-SUPPORT: PERF-RUN-013 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--uninstrumented", action="store_true") # TEST-SUPPORT: PERF-RUN-014 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--latejoin", action="store_true") # TEST-SUPPORT: PERF-RUN-015 | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--impairment", default="none", choices=["none","moderate","stress"]) # TEST-SUPPORT: PERF-PROXY-OPTION | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--render-host", action="store_true", help="Render the host at 1280x720; other peers stay headless.") # TEST-SUPPORT: PERF-RENDER-HOST-OPTION | Tests: sMPGWM.Tests.PerformanceProcessTests
parser.add_argument("--render-client", action="store_true", help="Render client1 with a headless host to distinguish host-wide residency rendering cost.")
parser.add_argument("--show-collider-canvas", action="store_true", help="Controlled staging experiment: restore collision-shape CanvasItem rendering for comparison.")
parser.add_argument("--asteroids", choices=["fields", "maximum"], help="Stage an asteroid population comparison without editing production content.")
parser.add_argument("--ready-sample", action="store_true", help="Wait for host readiness before connecting clients; begin warmup/sample only after every peer enters the game.")
parser.add_argument("--prepare-only", action="store_true", help="Stage and build the isolated workload without launching peers.")
parser.add_argument("--field-separated", action="store_true", help="Place peers near asteroids in separate high-demand regions; seconds measures the ready-state sample.")
args = parser.parse_args() # TEST-SUPPORT: PERF-RUN-016 | Tests: sMPGWM.Tests.PerformanceProcessTests
if args.ready_sample and (args.field_separated or args.latejoin or args.scenario in ("matrix", "restored")):
    parser.error("--ready-sample requires one steady scenario without late joining or field separation.")
if args.render_host and args.render_client:
    parser.error("Choose either --render-host or --render-client.")
source_root = select_source_root(ROOT, args.source_root)
source_metadata, source_patch = source_identity(source_root, args.source_revision)
harness_metadata, harness_patch = source_identity(ROOT)
rendered_peer = 1 if args.render_client else 0 if args.render_host else -1
output = Path(args.output).resolve() # TEST-SUPPORT: PERF-RUN-017 | Tests: sMPGWM.Tests.PerformanceProcessTests
output.mkdir(parents=True, exist_ok=True)
if (output / "manifest.json").exists():
    raise RuntimeError("Refusing to overwrite existing measurement evidence: " + str(output)) # TEST-SUPPORT: PERF-RUN-018 | Tests: sMPGWM.Tests.PerformanceProcessTests
project = Path(tempfile.mkdtemp(prefix="smpgwm-performance-")) / "project" # TEST-SUPPORT: PERF-RUN-019 | Tests: sMPGWM.Tests.PerformanceProcessTests
engine = os.environ.get("GODOT_BIN", str(Path.home() / "godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe")) # TEST-SUPPORT: PERF-RUN-020 | Tests: sMPGWM.Tests.PerformanceProcessTests
verification = stage_project(source_root, ROOT, project)
settings = project / "project.godot" # TEST-SUPPORT: PERF-RUN-026 | Tests: sMPGWM.Tests.PerformanceProcessTests
settings.write_text(settings.read_text(encoding="utf-8").replace("[autoload]", '[autoload]\nPerformanceVerification="*res://Scripts/Verification/PerformanceVerification.cs"'), encoding="utf-8") # TEST-SUPPORT: PERF-RUN-027 | Tests: sMPGWM.Tests.PerformanceProcessTests
config = project / "config/config.cfg" # TEST-SUPPORT: PERF-RUN-028 | Tests: sMPGWM.Tests.PerformanceProcessTests
if not args.diagnostic: # TEST-SUPPORT: PERF-RUN-029 | Tests: sMPGWM.Tests.PerformanceProcessTests
    content, count = re.subn(r"(?m)^log_level_value\s*=.*$", 'log_level_value = "Info"', config.read_text(encoding="utf-8"))
    if count != 1:
        raise RuntimeError("Expected one configuration key: log_level_value")
    config.write_text(content.replace("development = true", "development = false"), encoding="utf-8") # TEST-SUPPORT: PERF-RUN-030 | Tests: sMPGWM.Tests.PerformanceProcessTests
counter = 0 # TEST-SUPPORT: PERF-RUN-031 | Tests: sMPGWM.Tests.PerformanceProcessTests
def cs(line): # TEST-SUPPORT: PERF-RUN-032 | Tests: sMPGWM.Tests.PerformanceProcessTests
    global counter # TEST-SUPPORT: PERF-RUN-033 | Tests: sMPGWM.Tests.PerformanceProcessTests
    counter += 1 # TEST-SUPPORT: PERF-RUN-034 | Tests: sMPGWM.Tests.PerformanceProcessTests
    return line + " // TEST-SUPPORT: PERF-INJECT-" + str(counter) + " | Tests: " + TEST + " | Tests: tools/run_performance_matrix.py\n" # TEST-SUPPORT: PERF-RUN-035 | Tests: sMPGWM.Tests.PerformanceProcessTests
def replace(path, old, new): # TEST-SUPPORT: PERF-RUN-036 | Tests: sMPGWM.Tests.PerformanceProcessTests
    source = path.read_text(encoding="utf-8") # TEST-SUPPORT: PERF-RUN-037 | Tests: sMPGWM.Tests.PerformanceProcessTests
    if source.count(old) != 1: # TEST-SUPPORT: PERF-RUN-038 | Tests: sMPGWM.Tests.PerformanceProcessTests
        raise RuntimeError("Missing/ambiguous instrumentation anchor: " + old) # TEST-SUPPORT: PERF-RUN-039 | Tests: sMPGWM.Tests.PerformanceProcessTests
    path.write_text(source.replace(old,new), encoding="utf-8") # TEST-SUPPORT: PERF-RUN-040 | Tests: sMPGWM.Tests.PerformanceProcessTests
if args.asteroids == "maximum":
    import yaml
    field_file = project / "assets/game_data/entities/worlds/asteroids/asteroid_fields.yml"
    field_data = yaml.safe_load(field_file.read_text())
    for field in field_data["Fields"]:
        field["AsteroidCount"]["Min"] = field["AsteroidCount"]["Max"]
    field_data["Generation"]["SystemFieldCount"]["Min"] = field_data["Generation"]["SystemFieldCount"]["Max"]
    field_file.write_text(yaml.safe_dump(field_data, sort_keys=False))
if args.show_collider_canvas:
    replace(project / "Scripts/AsteroidSystem/AsteroidPool.cs", "new CollisionShape2D { Disabled = true, Visible = false }",
        "new CollisionShape2D { Disabled = true, Visible = true } /* TEST-SUPPORT: PERF-VISIBLE-COLLIDER-CANVAS-001 | Tests: tools/run_performance_matrix.py */")
# TEST-SUPPORT: PERF-FIELD-ADMISSION-INJECT-001 | Tests: tools/run_performance_matrix.py
replace(project / "Scripts/NetworkSystem/NetworkManager.Asteroids.cs", "    public bool AsteroidBaselineReady", """    // TEST-SUPPORT: PERF-FIELD-ADMISSIONS-001
    // Tests: tools/run_performance_matrix.py
    public bool VerificationFieldAdmissionsReady()
    {
        foreach (var interest in _asteroidPeers.Values)
            foreach (var field in interest.Fields.Values) if (!field.Admission.Ready) return false;
        return true;
    }
    public bool AsteroidBaselineReady""")
coordinator = project / "Scripts/NetworkSystem/SynchronizationCoordinator.cs" # TEST-SUPPORT: PERF-RUN-041 | Tests: sMPGWM.Tests.PerformanceProcessTests
if args.weapons == 9: # TEST-SUPPORT: PERF-FIRE-LOAD-003 | Tests: sMPGWM.Tests.PerformanceProcessTests
    groups = '[' + ', '.join('weapon_' + str(index) for index in range(1,10)) + ']'
    loadouts = project / "assets/game_data/entities/loadouts/loadouts.yml"
    for loadout_id in ("starter", "development"):
        matches = list(re.finditer(r"(?ms)^  - Id: " + loadout_id + r"\n.*?(?=^  - Id: |\Z)", loadouts.read_text()))
        if len(matches) != 1:
            raise RuntimeError("Missing/ambiguous performance loadout: " + loadout_id)
        original = matches[0].group()
        staged, removed = re.subn(r"(?m)^      - \{Slot: weapon_[0-9]+, ItemId: [^}]+\}\n", "", original)
        if removed == 0:
            raise RuntimeError("Missing performance weapon entries: " + loadout_id)
        staged = staged.replace("ItemId: basic_weapon_fixture}", "ItemId: advanced_weapon_fixture}")
        weapons = "".join("      - {Slot: weapon_" + str(index) + ", ItemId: vulcan_mk1}\n" for index in range(1,10))
        staged, primary = re.subn(r"(?m)^    PrimaryWeapons: \[[^\n]*\]$", weapons + "    PrimaryWeapons: " + groups, staged)
        staged, secondary = re.subn(r"(?m)^    SecondaryWeapons: \[[^\n]*\]$", "    SecondaryWeapons: " + groups, staged)
        if primary != 1 or secondary != 1:
            raise RuntimeError("Missing/ambiguous performance weapon groups: " + loadout_id)
        replace(loadouts, original, staged)
    reactor = project / "assets/game_data/entities/items/reactor.yml" # TEST-SUPPORT: PERF-FIRE-LOAD-010 | Tests: sMPGWM.Tests.PerformanceProcessTests
    reactor_text = reactor.read_text()
    for reactor_id in ("neutron_reactor", "fusion_reactor"):
        pattern = r"(?ms)(^- Id: " + reactor_id + r"\n(?:(?!^- Id: ).)*?^  EnergyProduction: )[^\n]+"
        reactor_text, updated = re.subn(pattern, r"\g<1>1000", reactor_text)
        if updated != 1:
            raise RuntimeError("Missing/ambiguous performance reactor: " + reactor_id)
    reactor.write_text(reactor_text)
if args.scenario == "combat":
    shield = project / "assets/game_data/entities/items/shield_generator.yml"
    shield.write_text(shield.read_text().replace("ShieldCapacity: 100", "ShieldCapacity: 1000000"))
if args.weapon_rate != 15: # TEST-SUPPORT: PERF-FIRE-LOAD-008 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(project / "assets/game_data/entities/items/light_weapon.yml", '  AttackSpeed: 15', '  AttackSpeed: ' + str(args.weapon_rate)) # TEST-SUPPORT: PERF-FIRE-LOAD-009 | Tests: sMPGWM.Tests.PerformanceProcessTests
if not args.uninstrumented: # TEST-SUPPORT: PERF-RUN-042 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(coordinator, "    public override void _PhysicsProcess(double delta)\n    {", cs("    public override void _PhysicsProcess(double delta)") + cs("    {") + cs("        var perfStart = sMPGWM.Scripts.Verification.PerformanceRecorder.BeginStep();") + cs("        try {")) # TEST-SUPPORT: PERF-RUN-043 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(coordinator, "    public void TimingReply(long token, long hostTick)", cs("        finally { sMPGWM.Scripts.Verification.PerformanceRecorder.EndStep(perfStart, CompletedTick, NetworkManager.IsHost()); }") + cs("    }") + "    public void TimingReply(long token, long hostTick)") # TEST-SUPPORT: PERF-RUN-044 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(coordinator, "                NetworkManager.PublishMovement(Snapshot());", cs("                var perfBytes = Snapshot(); NetworkManager.PublishMovement(perfBytes); sMPGWM.Scripts.Verification.PerformanceRecorder.Publication(tick, perfBytes.Length);")) # TEST-SUPPORT: PERF-RUN-045 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(coordinator, "        CompletedTick = tick;\n        _clock.Observe", cs("        sMPGWM.Scripts.Verification.PerformanceRecorder.Arrival(tick);") + "        CompletedTick = tick;\n        _clock.Observe") # TEST-SUPPORT: PERF-RUN-046 | Tests: sMPGWM.Tests.PerformanceProcessTests
if not args.uninstrumented:
    weapon = project / "Scripts/WeaponSystem/WeaponSimulation.cs"
    replace(weapon, "            var contact = _query.Cast(ship, origin, origin + direction * (float)binding.Definition.Range);",
        cs("            var castStart = sMPGWM.Scripts.Verification.AllocationRecorder.Begin();") +
        "            var contact = _query.Cast(ship, origin, origin + direction * (float)binding.Definition.Range);\n" +
        cs("            sMPGWM.Scripts.Verification.AllocationRecorder.End(0, castStart);"))
    replace(weapon, "                _query.Prepare(_world, ship);",
        cs("                var prepareStart = sMPGWM.Scripts.Verification.AllocationRecorder.Begin();") +
        "                _query.Prepare(_world, ship);\n" +
        cs("                sMPGWM.Scripts.Verification.AllocationRecorder.End(1, prepareStart);"))
    hud = project / "Scripts/UiSystem/HudSystem/PlayerStatsPanel.cs"
    replace(hud, "    public override void _Process(double delta) => Refresh();",
        cs("    public override void _Process(double delta) {") +
        cs("        var hudStart = sMPGWM.Scripts.Verification.AllocationRecorder.Begin();") +
        cs("        try { Refresh(); } finally { sMPGWM.Scripts.Verification.AllocationRecorder.End(2, hudStart); }") + cs("    }"))
    presentation = project / "Scripts/VfxSystem/ShotPresentationController.cs"
    replace(presentation, "    public void Advance(double localTick, double remoteTick)\n    {",
        "    public void Advance(double localTick, double remoteTick)\n    {\n" +
        cs("        var presentationStart = sMPGWM.Scripts.Verification.AllocationRecorder.Begin();") + cs("        try {"))
    replace(presentation, "    public void Advance(double presentationTick) => Advance(presentationTick, presentationTick);",
        cs("        finally { sMPGWM.Scripts.Verification.AllocationRecorder.End(3, presentationStart); }") + cs("    }") +
        "    public void Advance(double presentationTick) => Advance(presentationTick, presentationTick);")
    replace(verification / "PerformanceRecorder.cs", "        Directory.CreateDirectory(output);",
        "        Directory.CreateDirectory(output);\n" + cs("        AllocationRecorder.Flush(output);"))
def instrument_scope(relative, signature, kind):
    path = project / relative
    source = path.read_text(encoding="utf-8")
    if source.count(signature) != 1:
        raise RuntimeError("Missing/ambiguous scope anchor: " + signature)
    start = source.index("{", source.index(signature))
    depth = 1
    end = start + 1
    while depth:
        if source[end] == "{": depth += 1
        if source[end] == "}": depth -= 1
        end += 1
    body = source[start + 1:end - 1]
    replace(path, source[start:end], "{\n" + cs("        var scopeStart = sMPGWM.Scripts.Verification.AllocationRecorder.Begin();") +
        cs("        try {") + body + cs("        } finally { sMPGWM.Scripts.Verification.AllocationRecorder.End(" + str(kind) + ", scopeStart); }") + "    }")

if not args.uninstrumented:
    for relative, signature, kind in [
        ("NetworkManager.cs", "public void PublishWorldTopology()", 4),
        ("NetworkManager.Items.cs", "private void PublishItemChanges()", 5),
        ("NetworkManager.Items.cs", "private bool SendItems(int peer)", 6),
        ("NetworkManager.cs", "public void PublishMovement(byte[] payload)", 7),
        ("NetworkManager.cs", "private void ReceiveMovement(byte[] payload)", 8),
        ("NetworkManager.GameplayDeltas.cs", "private void ReceiveGameplayDeltas(string session, Array rows)", 9)]:
        instrument_scope("Scripts/NetworkSystem/" + relative, signature, kind)
    if args.asteroids:
        replace(verification / "AllocationRecorder.cs", '"gameplay_receive_body"]', '"gameplay_receive_body", "asteroid_baseline_send"]')
        instrument_scope("Scripts/NetworkSystem/NetworkManager.Asteroids.cs", "private bool SendAsteroidBaseline(int peer)", 10)
for relative, anchor, label in [("Scripts/GamePlaySystem/SessionInitialization.cs", "            prepare();", "definitions"), ("Scripts/GamePlaySystem/SessionInitialization.cs", "        construct();", "construction"), ("Scripts/GamePlaySystem/SessionInitialization.cs", "            bindAndActivate();", "binding"), ("Scripts/ShipSystem/ShipFactory.cs", "            ship = GamePlayProvider.CreateShip();", "ship_resource_instance"), ("Scripts/ShipSystem/ShipFactory.cs", "            ship.ConfigureEquipment(store, authoritative);", "loadout")]: # TEST-SUPPORT: PERF-PHASE-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
    replace(project / relative, anchor, cs('        sMPGWM.Scripts.Verification.PerformanceRecorder.Mark("phase_' + label + '_start");') + anchor + "\n" + cs('        sMPGWM.Scripts.Verification.PerformanceRecorder.Mark("phase_' + label + '_end");')) # TEST-SUPPORT: PERF-PHASE-2 | Tests: sMPGWM.Tests.PerformanceProcessTests
manifest = dict(revision=source_metadata["revision"], source=source_metadata, harness=harness_metadata, arguments=vars(args), project=str(project), engine=engine, startedUtc=time.strftime("%Y-%m-%dT%H:%M:%SZ",time.gmtime()), placement="one rendered 1280x720 client and headless host/other clients on one machine" if args.render_client else "one rendered 1280x720 host and headless clients on one machine" if args.render_host else "all headless peers on one machine", profiler="bounded in-process raw recorder" if not args.uninstrumented else "disabled recorder") # TEST-SUPPORT: PERF-RUN-047 | Tests: sMPGWM.Tests.PerformanceProcessTests
manifest["hashes"] = {str(p.relative_to(project)): hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(project.rglob("*")) if p.is_file() and (p.suffix in (".cs",".yml",".json",".cfg") and ".godot" not in p.parts)} # TEST-SUPPORT: PERF-RUN-048 | Tests: sMPGWM.Tests.PerformanceProcessTests
manifest["environment"] = dict(machine=platform.node(), cpu=os.environ.get("PROCESSOR_IDENTIFIER", platform.processor()), os=platform.platform(), logicalProcessors=os.cpu_count(), engineVersion=subprocess.check_output([engine, "--version"], text=True).strip(), dotnetVersion=subprocess.check_output(["dotnet", "--version"], text=True).strip())
manifest["sourceState"] = source_metadata["gitStatus"]
# Retain copied executable source, including untracked files and instrumentation.
with zipfile.ZipFile(output / "source.zip", "w", zipfile.ZIP_DEFLATED) as archive:
    for path in sorted(project.rglob("*")):
        if path.is_file() and ".godot" not in path.parts and (path.suffix in (".cs", ".csproj", ".yml", ".json", ".cfg", ".tscn") or path.name == "project.godot"):
            archive.write(path, str(path.relative_to(project)))
(output / "manifest.json").write_text(json.dumps(manifest,indent=2)) # TEST-SUPPORT: PERF-RUN-049 | Tests: sMPGWM.Tests.PerformanceProcessTests
(output / "initial.patch").write_bytes(source_patch)
(output / "harness.patch").write_bytes(harness_patch) # TEST-SUPPORT: PERF-RUN-050 | Tests: sMPGWM.Tests.PerformanceProcessTests
shutil.copyfile(config,output / "config.cfg") # TEST-SUPPORT: PERF-RUN-051 | Tests: sMPGWM.Tests.PerformanceProcessTests
shutil.copytree(project / "assets/game_data", output / "definitions", dirs_exist_ok=True) # TEST-SUPPORT: PERF-RUN-052 | Tests: sMPGWM.Tests.PerformanceProcessTests
with (output / "build.log").open("w") as log: # TEST-SUPPORT: PERF-RUN-053 | Tests: sMPGWM.Tests.PerformanceProcessTests
    subprocess.run(["dotnet","build",str(project / "sMPGWM.csproj"),"-c",args.configuration],check=True,stdout=log,stderr=subprocess.STDOUT) # TEST-SUPPORT: PERF-RUN-054 | Tests: sMPGWM.Tests.PerformanceProcessTests
if args.configuration == "Release": # TEST-SUPPORT: PERF-RUN-055 | Tests: sMPGWM.Tests.PerformanceProcessTests
    shutil.copytree(project / ".godot/mono/temp/bin/Release",project / ".godot/mono/temp/bin/Debug",dirs_exist_ok=True) # TEST-SUPPORT: PERF-RUN-056 | Tests: sMPGWM.Tests.PerformanceProcessTests
import_project_if_needed(project, engine, output / "import.log",
                         dict(os.environ, APPDATA=str(output / "import-userdata")))
if args.prepare_only:
    print("PREPARED", str(project), flush=True)
    raise SystemExit(0)
def wait_for_game(processes, run, timeout=120):
    deadline = time.monotonic() + timeout
    while True:
        ready = True
        for name, process, _ in processes:
            if process.poll() is not None:
                raise RuntimeError(f"{name} exited before readiness: {process.returncode}")
            ready &= (run / name / "game.ready").is_file()
        if ready:
            return
        if time.monotonic() >= deadline:
            raise TimeoutError("Peers did not reach InGame before the readiness deadline.")
        time.sleep(.1)

results = [] # TEST-SUPPORT: PERF-RUN-057 | Tests: sMPGWM.Tests.PerformanceProcessTests
for players in args.players: # TEST-SUPPORT: PERF-RUN-058 | Tests: sMPGWM.Tests.PerformanceProcessTests
    for repeat in range(1,args.repeats+1): # TEST-SUPPORT: PERF-RUN-059 | Tests: sMPGWM.Tests.PerformanceProcessTests
        run = output / (str(players) + "-players-run-" + str(repeat)) # TEST-SUPPORT: PERF-RUN-060 | Tests: sMPGWM.Tests.PerformanceProcessTests
        run.mkdir(exist_ok=True) # TEST-SUPPORT: PERF-RUN-061 | Tests: sMPGWM.Tests.PerformanceProcessTests
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as sock: # TEST-SUPPORT: PERF-RUN-062 | Tests: sMPGWM.Tests.PerformanceProcessTests
            sock.bind(("127.0.0.1",0)) # TEST-SUPPORT: PERF-RUN-063 | Tests: sMPGWM.Tests.PerformanceProcessTests
            port = sock.getsockname()[1] # TEST-SUPPORT: PERF-RUN-064 | Tests: sMPGWM.Tests.PerformanceProcessTests
        processes = [] # TEST-SUPPORT: PERF-RUN-065 | Tests: sMPGWM.Tests.PerformanceProcessTests
        proxy = DatagramProxy(port,args.impairment) if args.impairment != "none" else None # TEST-SUPPORT: PERF-PROXY-START | Tests: sMPGWM.Tests.PerformanceProcessTests
        started = time.monotonic() # TEST-SUPPORT: PERF-RUN-066 | Tests: sMPGWM.Tests.PerformanceProcessTests
        print("RUN",run.name,"port",port,flush=True) # TEST-SUPPORT: PERF-RUN-067 | Tests: sMPGWM.Tests.PerformanceProcessTests
        client_start = 0.0
        sample_gate = run / "sample.ready"
        try: # TEST-SUPPORT: PERF-RUN-068 | Tests: sMPGWM.Tests.PerformanceProcessTests
            for index in range(players): # TEST-SUPPORT: PERF-RUN-069 | Tests: sMPGWM.Tests.PerformanceProcessTests
                name = "host" if index == 0 else "client-" + str(index) # TEST-SUPPORT: PERF-RUN-070 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if args.ready_sample and index == 1:
                    wait_for_game(processes, run)
                    client_start = time.monotonic() - started
                delay = 0 if index == 0 else (10 if args.scenario == "restored" else 3) + (index-1)*0.5 # TEST-SUPPORT: PERF-RUN-071 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if args.ready_sample and index > 0:
                    delay = client_start + (index - 1) * .5
                if args.latejoin and index == players-1: # TEST-SUPPORT: PERF-RUN-072 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    delay = 60 # TEST-SUPPORT: PERF-RUN-073 | Tests: sMPGWM.Tests.PerformanceProcessTests
                time.sleep(max(0,started+delay-time.monotonic())) # TEST-SUPPORT: PERF-RUN-074 | Tests: sMPGWM.Tests.PerformanceProcessTests
                peer = run / name # TEST-SUPPORT: PERF-RUN-075 | Tests: sMPGWM.Tests.PerformanceProcessTests
                peer.mkdir(exist_ok=True) # TEST-SUPPORT: PERF-RUN-076 | Tests: sMPGWM.Tests.PerformanceProcessTests
                stream = (peer / "engine.log").open("w",encoding="utf-8") # TEST-SUPPORT: PERF-RUN-077 | Tests: sMPGWM.Tests.PerformanceProcessTests
                seconds = args.seconds + (3 if index == 0 or index == rendered_peer else 0) - (0 if args.field_separated or args.ready_sample else delay) # TEST-SUPPORT: PERF-RUN-078 | Tests: sMPGWM.Tests.PerformanceProcessTests
                env = dict(os.environ,APPDATA=str(peer / "userdata"),PERF_ROLE="host" if index == 0 else "client",PERF_PORT=str(port),PERF_SECONDS=str(seconds),PERF_SCENARIO=args.scenario,PERF_OUTPUT=str(peer),PERF_OFFSET=str(delay),PERF_PLAYERS=str(players)) # TEST-SUPPORT: PERF-RUN-079 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if args.ready_sample: env["PERF_SAMPLE_GATE"] = str(sample_gate)
                env["PERF_RENDER_HOST"] = "1" if index == rendered_peer else "0" # TEST-SUPPORT: PERF-RENDER-HOST-ENV | Tests: sMPGWM.Tests.PerformanceProcessTests
                env["PERF_COLLECT"] = "0" if args.uninstrumented else "1" # TEST-SUPPORT: PERF-COLLECT-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if args.asteroids: env["PERF_ASTEROIDS"] = args.asteroids
                env["PERF_FIELD_SEPARATED"] = "1" if args.field_separated else "0"
                if proxy is not None and index != 0: # TEST-SUPPORT: PERF-PROXY-CLIENT-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    env["PERF_PORT"] = str(proxy.port) # TEST-SUPPORT: PERF-PROXY-CLIENT-2 | Tests: sMPGWM.Tests.PerformanceProcessTests
                display = ["--windowed", "--resolution", "1280x720"] if index == rendered_peer else ["--headless"] # TEST-SUPPORT: PERF-RENDER-HOST-DISPLAY | Tests: sMPGWM.Tests.PerformanceProcessTests
                process = subprocess.Popen([engine,*display,"--max-fps","60","--path",str(project)],stdout=stream,stderr=subprocess.STDOUT,env=env) # TEST-SUPPORT: PERF-RUN-080 | Tests: sMPGWM.Tests.PerformanceProcessTests
                processes.append((name,process,stream)) # TEST-SUPPORT: PERF-RUN-081 | Tests: sMPGWM.Tests.PerformanceProcessTests
            if args.ready_sample:
                wait_for_game(processes, run)
                sample_gate.write_text("All peers entered InGame; each recorder marks sample_start before warmup.")
                print("READY", run.name, "starting warmup/sample", flush=True)
            while any(p.poll() is None for _,p,_ in processes): # TEST-SUPPORT: PERF-RUN-082 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if proxy is not None and proxy.error is not None: # TEST-SUPPORT: PERF-PROXY-FAIL-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    raise RuntimeError("Impairment proxy failed: " + proxy.error) # TEST-SUPPORT: PERF-PROXY-FAIL-2 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if time.monotonic()-started > args.seconds + (300 if args.field_separated or args.ready_sample else 60): # TEST-SUPPORT: PERF-RUN-083 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    raise TimeoutError("Performance run timed out") # TEST-SUPPORT: PERF-RUN-084 | Tests: sMPGWM.Tests.PerformanceProcessTests
                time.sleep(1) # TEST-SUPPORT: PERF-RUN-085 | Tests: sMPGWM.Tests.PerformanceProcessTests
            codes = {name:p.returncode for name,p,_ in processes} # TEST-SUPPORT: PERF-RUN-086 | Tests: sMPGWM.Tests.PerformanceProcessTests
            results.append(dict(run=run.name,exitCodes=codes,seconds=time.monotonic()-started)) # TEST-SUPPORT: PERF-RUN-087 | Tests: sMPGWM.Tests.PerformanceProcessTests
            (output / "runs.json").write_text(json.dumps(results,indent=2)) # TEST-SUPPORT: PERF-RUN-088 | Tests: sMPGWM.Tests.PerformanceProcessTests
            print("DONE",run.name,codes,flush=True) # TEST-SUPPORT: PERF-RUN-089 | Tests: sMPGWM.Tests.PerformanceProcessTests
            if any(codes.values()): # TEST-SUPPORT: PERF-RUN-090 | Tests: sMPGWM.Tests.PerformanceProcessTests
                raise RuntimeError("Peer failed: " + str(codes)) # TEST-SUPPORT: PERF-RUN-091 | Tests: sMPGWM.Tests.PerformanceProcessTests
        finally: # TEST-SUPPORT: PERF-RUN-092 | Tests: sMPGWM.Tests.PerformanceProcessTests
            for _,process,stream in processes: # TEST-SUPPORT: PERF-RUN-093 | Tests: sMPGWM.Tests.PerformanceProcessTests
                if process.poll() is None: # TEST-SUPPORT: PERF-RUN-094 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    process.terminate() # TEST-SUPPORT: PERF-RUN-095 | Tests: sMPGWM.Tests.PerformanceProcessTests
                    process.wait(timeout=15) # TEST-SUPPORT: PERF-RUN-096 | Tests: sMPGWM.Tests.PerformanceProcessTests
                stream.close() # TEST-SUPPORT: PERF-RUN-097 | Tests: sMPGWM.Tests.PerformanceProcessTests
            if proxy is not None: # TEST-SUPPORT: PERF-PROXY-STOP-1 | Tests: sMPGWM.Tests.PerformanceProcessTests
                proxy.finish(run / "impairment.json") # TEST-SUPPORT: PERF-PROXY-STOP-2 | Tests: sMPGWM.Tests.PerformanceProcessTests
print("COMPLETE",output,flush=True) # TEST-SUPPORT: PERF-RUN-098 | Tests: sMPGWM.Tests.PerformanceProcessTests

