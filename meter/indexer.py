"""Incremental local index. Every file update replaces its rows atomically."""
from concurrent.futures import ThreadPoolExecutor, as_completed
from contextlib import closing
from hashlib import blake2s
from heapq import nlargest
from pathlib import Path
from time import monotonic, time
import json
import os
import sqlite3
import sys
import threading
import time as clock

from parse import hours, log_key, scan_file, header_links, marker, usage_matches

SCHEMA = """
CREATE TABLE IF NOT EXISTS files(
 fid INTEGER PRIMARY KEY, name TEXT UNIQUE NOT NULL, path TEXT, size INTEGER, mtime INTEGER,
 archived INTEGER, state TEXT, count INTEGER, error TEXT);
CREATE TABLE IF NOT EXISTS events(
 fid INTEGER, seq INTEGER, ms INTEGER, model TEXT, inp INTEGER, cache INTEGER, out INTEGER,
 reason INTEGER, total INTEGER, written INTEGER, win INTEGER, PRIMARY KEY(fid,seq)
) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS hours(
 fid INTEGER, hour INTEGER, model TEXT, inp INTEGER, cache INTEGER, out INTEGER,
 reason INTEGER, total INTEGER, written INTEGER, n INTEGER, peak INTEGER, first INTEGER,
 last INTEGER, PRIMARY KEY(fid,hour,model)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS legacy_links ON files(fid)
 WHERE json_extract(state,'$.sub')=1 AND json_type(state,'$.links') IS NULL;
"""
UPSERT = """INSERT INTO hours VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)
 ON CONFLICT(fid,hour,model) DO UPDATE SET
 inp=inp+excluded.inp, cache=cache+excluded.cache, out=out+excluded.out,
 reason=reason+excluded.reason, total=total+excluded.total, written=written+excluded.written,
 n=n+excluded.n, peak=max(peak,excluded.peak),
 first=min(first,excluded.first), last=max(last,excluded.last)"""


def home():
    return Path(os.environ.get("CODEX_HOME") or Path.home() / ".codex").expanduser().resolve()


def data_dir():
    return Path(os.environ.get("METER_DATA") or Path(__file__).resolve().parents[1] / ".meter").resolve()


def database(root, data):
    data.mkdir(parents=True, exist_ok=True)
    scope = f"{os.path.normcase(root)}|{clock.tzname}|{clock.timezone}|{clock.altzone}"
    return data / ("usage-v1-" + blake2s(scope.encode(), digest_size=8).hexdigest() + ".sqlite3")


def connect(db):
    c = sqlite3.connect(db, timeout=12)
    c.row_factory = sqlite3.Row
    return c


def discover(root):
    found, conflicts, failures = {}, 0, []
    for sub in ("sessions", "archived_sessions"):
        path = root / sub
        if not path.is_dir():
            continue
        stack = [path]
        while stack:
            try:
                with os.scandir(stack.pop()) as entries:
                    for d in entries:
                        if d.is_symlink() or (hasattr(d, "is_junction") and d.is_junction()):
                            continue
                        if d.is_dir(follow_symlinks=False):
                            stack.append(d.path)
                        elif d.name.endswith((".jsonl", ".jsonl.zst")) and d.is_file(follow_symlinks=False):
                            f = Path(d.path)
                            # NTFS directory listings can keep the old size for the lifetime
                            # of a writer. Stat the file itself before deciding it is unchanged.
                            try:
                                stat = (os.stat(d.path, follow_symlinks=False) if os.name == "nt"
                                        else d.stat(follow_symlinks=False))
                            except OSError as exc:
                                failures.append(type(exc).__name__)
                                continue
                            key = log_key(f)
                            item = (f, stat.st_size, stat.st_mtime_ns)
                            if key in found:
                                conflicts += 1
                                rank = lambda x: (x[1] > 0, x[0].suffix == ".jsonl", x[2], x[1])
                                if rank(found[key]) >= rank(item):
                                    continue
                            found[key] = item
            except OSError as exc:
                failures.append(type(exc).__name__)
    return found, conflicts, failures


def save(c, key, item, result, root):
    f, size, mtime, old = item
    state, events, append = result
    archive = f.relative_to(root).parts[0] == "archived_sessions"
    count = len(events) + (old["count"] if append else 0)
    c.execute("""INSERT INTO files(name,path,size,mtime,archived,state,count,error)
        VALUES(?,?,?,?,?,?,?,NULL) ON CONFLICT(name) DO UPDATE SET
        path=excluded.path,size=excluded.size,mtime=excluded.mtime,archived=excluded.archived,
        state=excluded.state,count=excluded.count,error=NULL""",
        (key, str(f), size, mtime, archive, json.dumps(state, ensure_ascii=False), count))
    fid = c.execute("SELECT fid FROM files WHERE name=?", (key,)).fetchone()[0]
    if old and not append:
        clear_rows(c, fid)
    if events:
        c.executemany("INSERT INTO events VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                      ((fid, *row) for row in events))
        c.executemany(UPSERT, ((fid, *row) for row in hours(events)))


def clear_rows(c, fid):
    c.execute("DELETE FROM hours WHERE fid=?", (fid,))
    c.execute("DELETE FROM events WHERE fid=?", (fid,))


def title_stamp(root):
    try:
        return (root / "session_index.jsonl").stat().st_mtime_ns
    except OSError:
        return 0


class Index:
    def __init__(self, root, data):
        self.root, self.db = root, database(root, data)
        c = connect(self.db)
        try:
            c.execute("PRAGMA journal_mode=WAL")
            c.executescript(SCHEMA)
        finally:
            c.close()
        self.lock = threading.Lock()
        self.stamp = title_stamp(root)
        self.status = dict(busy=False, total=0, done=0, failed=0, duplicates=0, linking=0,
                           updated=0, version=1, error="", bytes=0, changed=0, seconds=0)
        self.cancel = threading.Event()
        self.probe_cursor = 0

    def _probes(self, unchanged):
        # At most 72 KiB of log reads per poll. Check the most recent writers
        # every time and rotate through the rest, including old open sessions.
        recent = nlargest(8, unchanged, key=lambda key: unchanged[key][2])
        yield from recent
        if len(recent) == len(unchanged):
            return
        others = [key for key in unchanged if key not in recent]
        start = self.probe_cursor % len(others)
        count = min(4, len(others))
        self.probe_cursor = (start + count) % len(others)
        for i in range(count):
            yield others[(start+i) % len(others)]

    def start(self, full=False, background=True, *, reread=False):
        """True if started, False if busy, None if no worker could be started."""
        if not self.lock.acquire(False):
            return False
        self.status.update(busy=True, error="", changed=0, seconds=0, rereading=reread, rereadCount=None,
                           started=round(time()*1000), startFailed=False)
        if background:
            try:
                threading.Thread(target=self._run, args=(full,reread), daemon=True).start()
            except (OSError, RuntimeError, MemoryError):
                # No worker exists to run the normal cleanup. Do not strand
                # later polls, manual refresh or server shutdown behind this lock.
                self.status.update(busy=False,rereading=False,startFailed=True,error="无法启动日志检查，请稍后重试。")
                self.lock.release()
                return None
        else:
            self._run(full,reread)
        return True

    def _run(self, full, reread):
        try:
            with closing(connect(self.db)) as c:
                c.execute("PRAGMA synchronous=NORMAL")
                self._sync(c, full, reread)
        except Exception as exc:
            self.status["error"] = "索引未完成 · " + type(exc).__name__ + " · " + str(exc)[:180]
            if sys.stderr:
                import traceback
                traceback.print_exc()
        finally:
            self.status.update(busy=False, rereading=False)
            self.lock.release()

    def _sync(self, c, full, reread):
        started = monotonic()
        found, duplicates, failures = discover(self.root)
        # Avoid copying the serialized parser state of every unchanged file on
        # each poll. Only a growing plain log needs its continuation checkpoint.
        existing = {r["name"]:r for r in c.execute(
            "SELECT fid,name,path,size,mtime,count,error FROM files")}
        if failures:
            self.status["error"] = "部分目录或日志无法读取，已保留上次索引。"
        if not found and not (self.root / "sessions").is_dir():
            self.status["error"] = "未找到 Codex 会话目录，请检查 CODEX_HOME。"
        # An explicit retry bypasses both the stat shortcut and the append
        # checkpoint for up to three recent, nonempty uncompressed logs.
        forced = set()
        if reread:
            plain = (k for k,(f,size,_) in found.items() if size and f.suffix==".jsonl")
            forced = set(nlargest(3, plain, key=lambda k: (found[k][2], k)))
        todo, unchanged = {}, {}
        for key, (f, size, mtime) in found.items():
            old = existing.get(key)
            if not full and key not in forced and old and not old["error"] and (
                old["path"], old["size"], old["mtime"]) == (str(f), size, mtime):
                if size and f.suffix == ".jsonl":
                    unchanged[key] = (f, size, mtime, old)
                continue
            todo[key] = (f, size, mtime, old)
        for key in self._probes(unchanged):
            f, size, _, old = unchanged[key]
            expected, probe = c.execute("""SELECT CASE WHEN json_extract(state,'$.offset')=size
                THEN json_extract(state,'$.mark') ELSE json_extract(state,'$.tail_mark') END,
                json_extract(state,'$.usage_probe')
                FROM files WHERE fid=?""", (old["fid"],)).fetchone()
            try:
                with f.open("rb", buffering=0) as stream:
                    if marker(stream, size) != expected or (probe and not usage_matches(stream, json.loads(probe), size)):
                        todo[key] = unchanged[key]
            except OSError:
                self.status["error"] = "部分日志无法核对，已保留上次索引。"
        st = self.status
        st.update(total=len(found), done=len(found)-len(todo), failed=0, duplicates=duplicates,
                  bytes=sum(x[1] for x in found.values()), packed=sum(x[0].suffix==".zst" for x in found.values()))
        missing = (existing.keys() - found.keys()) if not st["error"] else set()
        stamp = title_stamp(self.root)
        if stamp != self.stamp or missing:
            self.stamp = stamp
            with c:
                for key in missing:
                    fid = existing[key]["fid"]
                    clear_rows(c, fid)
                    c.execute("DELETE FROM files WHERE fid=?", (fid,))
            st["version"] += 1
        if todo:
            # Most recently active logs first. Bound the work submitted so that
            # closing the window can cancel an initial multi-GB scan quickly.
            ordered = iter(sorted(todo, key=lambda k: todo[k][2], reverse=True))
            pool = ThreadPoolExecutor(max_workers=3, thread_name_prefix="index")
            pending = {}
            def submit():
                key = next(ordered, None)
                if key is not None:
                    f, size, stamp, old = todo[key]
                    prior = None
                    if (old and not full and key not in forced and f.suffix == ".jsonl" and old["path"] == str(f)
                            and old["size"] is not None and size > old["size"]):
                        prior = c.execute("SELECT size,state FROM files WHERE fid=?", (old["fid"],)).fetchone()
                    pending[pool.submit(scan_file, (f,size,stamp,prior),self.cancel)] = key
            for _ in range(6):
                submit()
            try:
                last_commit = monotonic()
                while pending and not self.cancel.is_set():
                    job = next(as_completed(pending))
                    if self.cancel.is_set():
                        break
                    key = pending.pop(job)
                    submit()
                    item = todo[key]
                    error = None
                    try:
                        result = job.result()
                    except Exception as exc:
                        error = type(exc).__name__
                    else:
                        # A malformed row can fail only when binding values to
                        # SQLite, after old rows were removed. Keep that file's
                        # last good rows and still commit other writers' data.
                        if not c.in_transaction:
                            c.execute("BEGIN")
                        c.execute("SAVEPOINT one_log")
                        try:
                            save(c, key, item, result, self.root)
                        except (UnicodeError, OverflowError, sqlite3.DataError, sqlite3.IntegrityError) as exc:
                            c.execute("ROLLBACK TO one_log")
                            error = type(exc).__name__
                        c.execute("RELEASE one_log")
                    if error:
                        st["failed"] += 1
                        c.execute("""INSERT INTO files(name,path,state,count,error) VALUES(?,?,'{}',0,?)
                            ON CONFLICT(name) DO UPDATE SET error=excluded.error""",
                            (key, str(item[0]), error))
                    st["done"] += 1
                    st["changed"] += 1
                    if monotonic()-last_commit > 0.8 or not pending or st["changed"] == 1:
                        c.commit()
                        last_commit = monotonic()
                        st["version"] += 1
                        st["seconds"] = round(last_commit-started, 2)
            finally:
                pool.shutdown(wait=False, cancel_futures=True)
        self._migrate_links(c)
        st.update(updated=round(time()*1000), seconds=round(monotonic()-started, 2),
                  rereadCount=len(forced) if reread and not st["failed"] and not st["error"] else None)

    def _migrate_links(self, c):
        legacy = c.execute("""SELECT fid,path FROM files WHERE
            json_extract(state,'$.sub')=1 AND json_type(state,'$.links') IS NULL
            AND error IS NULL""").fetchall()
        if not legacy or self.cancel.is_set():
            return
        self.status["linking"] = len(legacy)
        updates = []
        try:
            with ThreadPoolExecutor(max_workers=3, thread_name_prefix="links") as pool:
                paths = (Path(row["path"]) for row in legacy)
                for row, links in zip(legacy, pool.map(header_links, paths, buffersize=12)):
                    if self.cancel.is_set():
                        break
                    if links is not None:
                        updates.append((json.dumps(links), row["fid"]))
                    self.status["linking"] -= 1
            if updates:
                with c:
                    c.executemany("UPDATE files SET state=json_set(state, '$.links', json(?)) WHERE fid=?", updates)
            self.status["version"] += 1
        finally:
            self.status["linking"] = 0


if __name__ == "__main__":
    index = Index(home(), data_dir())
    index.start(full="--full" in sys.argv)
    while index.status["busy"]:
        print(index.status, flush=True)
        clock.sleep(10)
    print(index.status, flush=True)
