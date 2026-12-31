"""Opt-in refresh benchmark. All logs and the index live in one temporary directory."""
from datetime import datetime, timedelta
from pathlib import Path
from statistics import median
from tempfile import TemporaryDirectory
from time import perf_counter, time_ns
import gzip
import json
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "meter"))
from orb import RecentUsage, snapshot
from server import Dashboard


def event(i, when):
    usage = dict(input_tokens=100, cached_input_tokens=40, output_tokens=20, total_tokens=120)
    payload = dict(response_id=str(i), model="demo", usage=usage)
    data = dict(type="token_usage_record", timestamp=when.isoformat(), payload=payload)
    return (json.dumps(data, separators=(",", ":")) + "\n").encode()


def exercise(root, files=6000, per_file=64, updates=30):
    home = root / "demo"
    # A large history outside the rolling windows and one active writer.
    then = datetime.now().astimezone() - timedelta(days=2)
    blob = b"".join(event(i, then) for i in range(per_file))
    for i in range(files):
        if i % 50 == 0:
            folder = home / ("archived_sessions" if i % 200 == 0 else "sessions") / str(i // 50)
            folder.mkdir(parents=True)
        log = folder / f"demo-{i:05d}.jsonl"
        log.write_bytes(blob)
    print(f"Created {files} logs with {files * per_file} responses", flush=True)

    with Dashboard(home, root / "db", headless=True) as service:
        def scan(expected, reread=False):
            start = perf_counter()
            assert service.index.start(background=False, reread=reread)
            state = service.index.status
            assert not (state["error"] or state["failed"]), state
            assert state["total"] == files and state["changed"] == expected, state
            return perf_counter() - start

        def check_dashboard(compressed):
            rows = json.loads(gzip.decompress(compressed))["rows"]
            assert sum(row[7] for row in rows) == (files * per_file + len(seen)) * 120

        print(f"Cold scan {scan(files):.3f}s, idle scan {scan(0):.3f}s", flush=True)
        elapsed, seen = [], []
        with log.open("ab", buffering=0) as stream:
            for i in range(1, updates + 1):
                when = datetime.now().astimezone() - timedelta(seconds=1)
                stream.write(event(i + per_file, when))
                seen.append(when)
                sync = scan(1)
                start = perf_counter()
                now = time_ns() // 1_000_000
                today = datetime.fromtimestamp(now / 1000).date()
                series = RecentUsage(now)
                stats = snapshot(service.index, today, series)
                frames = series.windows(now)
                orb = perf_counter() - start
                assert stats["today"] == 120 * sum(d.date() == today for d in seen)
                for frame in frames:
                    cutoff = now - 60_000 * frame["minutes"]
                    hits = sum(cutoff <= int(d.timestamp() * 1000) < now for d in seen)
                    assert sum(frame["counts"]) == hits
                    assert sum(frame["bars"]) == 120 * hits
                    assert sum(frame["netBars"]) == 80 * hits
                    assert sum(frame["outputBars"]) == 20 * hits
                start = perf_counter()
                compressed = service.dataset()
                dataset = perf_counter() - start
                assert service.dataset() is compressed
                check_dashboard(compressed)
                elapsed.append((sync, orb, dataset, sync + orb + dataset))
                if i % 10 == 0:
                    print(f"{i}/{updates} increments verified", flush=True)

        print(f"Targeted reread {scan(3, True):.3f}s, final idle scan {scan(0):.3f}s")
        check_dashboard(service.dataset())
        for name, times in zip(("scan", "orb", "dashboard", "combined"), zip(*elapsed)):
            print(f"{name:12} median {median(times):.4f}s max {max(times):.4f}s")
        print("PASS incremental totals, charts, cache, targeted reread", flush=True)


if __name__ == "__main__":
    with TemporaryDirectory(prefix="meter-refresh-") as tmp:
        exercise(Path(tmp))
