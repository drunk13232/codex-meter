"""A private, aggregate-only pipe between the local index and the Windows orb."""
from array import array
from bisect import bisect_left
from collections import deque
from contextlib import closing
from datetime import date
from pathlib import Path
import json
import os
import re
import sqlite3
import subprocess
import threading

from activity import now_ms
from indexer import connect
from report import _metadata, conversations


class RecentUsage:
    """All four charts and their preceding intervals share one rolling index."""
    WINDOWS = ((5, 10), (15, 15), (60, 12), (300, 15))  # minutes, bars
    LOOKBACK = 2 * max(minutes for minutes, _ in WINDOWS) * 60_000

    def __init__(self, now, timer=()):
        self.since = now
        self.timer = timer
        self.times = array("q")
        self.sums = array("q", [0])
        self.responses = deque(maxlen=5)

    def load(self, db):
        # Skip inactive sessions just as the live page does. Keep future rows
        # out of the totals until the local clock actually reaches them.
        start = self.since - self.LOOKBACK
        for ms, total, inp, cache, out in db.execute("""
                SELECT ms,total,inp,cache,out FROM events
                WHERE fid IN (SELECT fid FROM hours WHERE last>=?1)
                  AND ms>=?1 ORDER BY ms,fid,seq""", (start,)):
            self.times.append(ms)
            self.sums.append(self.sums[-1] + total)
            if self.since-3600000 <= ms < self.since:
                self.responses.appendleft(dict(at=ms,total=total,fresh=max(0,inp-cache),cached=cache,output=out))

    def latest(self, now):
        # Neither session identifiers nor model, path or chat text cross the pipe.
        return [r for r in self.responses if now-3600000 <= r["at"] < now]

    def windows(self, now):
        # Half-open ranges match the live page. A response exactly at a cut
        # belongs to the newer bar, never to the preceding period as well.
        result = []
        for minutes, count in self.WINDOWS:
            length = minutes * 60_000
            step = length // count
            previous = self.sums[bisect_left(self.times, now - 2 * length)]
            cuts = [self.sums[bisect_left(self.times, now - i * step)] for i in range(count, -1, -1)]
            result.append(dict(minutes=minutes, previous=cuts[0] - previous,
                               bars=[b - a for a, b in zip(cuts, cuts[1:])]))
        return result

    def needs_reload(self, now):
        # A future timestamp or one exactly at the last exclusive cut may
        # now be eligible for both the latest responses and a live timer.
        return now < self.since or bisect_left(self.times, now) != bisect_left(self.times, self.since)


def measured_usage(db, timer, now, records, sessions, pending):
    """Calculate the latest measurement within the same snapshot as the orb."""
    start, end, *selection = timer
    allowed = None
    if selection:
        if pending:
            return None
        chats = conversations(records, sessions, {}, True)
        allowed = {fid for fid, group in sessions.items() if chats[group[-1]][3]==selection[0]}
        if not allowed:
            return None  # Never substitute global usage for a missing chat.
    stop = end or max(start+1, now)
    total = 0
    # Entire sessions use their hourly sums. Only split sessions need a
    # second pass over the individual events at the exact clock boundaries.
    for fid, lo, hi, amount in db.execute("""
            SELECT fid,min(first),max(last),sum(total) FROM hours
            WHERE last>=? AND first<? GROUP BY fid""", (start,stop)):
        if allowed is not None and fid not in allowed:
            continue
        if lo < start or hi >= stop:
            amount = db.execute("SELECT sum(total) FROM events WHERE fid=? AND ms>=? AND ms<?",
                                (fid,start,stop)).fetchone()[0]
        total += amount or 0
    return total


def snapshot(index, today, recent=None):
    """Match the dashboard's local calendar and per-hour uncached input clamp."""
    first = int(today.replace(day=1).strftime("%Y%m%d")) * 100
    start = int(today.strftime("%Y%m%d")) * 100
    latest, records, sessions = {}, {}, {}
    timer = recent.timer if recent else ()
    pending = False
    measured = None
    with closing(connect(index.db)) as db:
        db.execute("BEGIN")
        if recent is not None:
            recent.load(db)
        month, total, fresh, inp, cached, out, reason, count, active, peak, last = db.execute("""
            SELECT sum(total), sum(total) FILTER (WHERE hour>=?1),
                   sum(max(0,inp-cache)) FILTER (WHERE hour>=?1),
                   sum(inp) FILTER (WHERE hour>=?1), sum(cache) FILTER (WHERE hour>=?1),
                   sum(out) FILTER (WHERE hour>=?1), sum(reason) FILTER (WHERE hour>=?1),
                   sum(n) FILTER (WHERE hour>=?1), count(DISTINCT fid) FILTER (WHERE hour>=?1),
                   max(peak) FILTER (WHERE hour>=?1), max(last) FILTER (WHERE hour>=?1)
            FROM hours WHERE hour>=?2 AND hour<?3""", (start, first, start+100)).fetchone()
        for fid, name, raw, file_count in db.execute("SELECT fid,name,state,count FROM files ORDER BY fid"):
            state = _metadata(raw)
            if len(timer)>2:
                records[fid] = (state.get("sid") or name,state.get("sub"),state.get("links", ("","")))
                if file_count:
                    sessions[fid] = []
                if state.get("sub") and "links" not in state:
                    pending = True
            limit = state.get("limits", {}).get("codex")
            if limit and limit["at"] > latest.get("at", 0):
                latest = limit
        if timer:
            measured = measured_usage(db, timer, recent.since, records, sessions, pending)
    detail = dict(fresh=fresh or 0,cached=cached or 0,output=out or 0,reasoning=reason or 0,
                  count=count or 0,sessions=active,peak=peak or 0,last=last or 0)
    data = dict(today=total or 0, net=(fresh or 0)+(out or 0), month=month or 0, dayDetail=detail,
                hit=round(100*cached/inp, 2) if inp else None, limitAt=latest.get("at", 0))
    if timer:
        data["meterTotal"] = measured
    for used, minutes, reset in latest.get("windows", []):
        if minutes in (300, 10080):
            key = "short" if minutes == 300 else "week"
            data[key+"Used"] = used
            data[key+"Reset"] = reset if reset and 0 < reset < 253402300800 else 0
    return data


class OrbHost:
    def __init__(self, dashboard, reopen, headless):
        self.dashboard = dashboard
        self.reopen = reopen
        self.headless = headless
        base = Path(__file__).resolve().parents[1]
        self.exe = base / ("." if (base / "pythonw.exe").is_file() else "build") / "MeterOrb.exe"
        self.child = None
        self.link = ""
        self.lock = threading.Lock()

    def active(self):
        child = self.child
        return child is not None and child.poll() is None

    def status(self):
        return dict(available=os.name == "nt" and self.exe.is_file(), active=self.active())

    def _serve(self, child, marker, ready, result, resume=None):
        # Only this worker writes the pipe. A cached snapshot survives an
        # unchanged scan, but never a date rollover or an index revision.
        s = self.dashboard
        key, data, previous, recent = None, {}, None, None
        try:
            with child.stdout, child.stdin:
                for raw in child.stdout:
                    if self.child is not child:
                        break
                    event = raw.strip()
                    if event == b"restart":
                        s.request_restart(s.instance)
                        continue
                    if event == b"reopen":
                        if not self.headless:
                            self.reopen(s.url)
                        break
                    if re.fullmatch(rb"linked:\d{1,19}:\d{1,10}:[01]",event):
                        self.link = event[7:].decode("ascii")
                        event = b"linked"
                    if event in (b"linked", b"ready"):
                        result["minimized"] = event == b"linked"
                        ready.set()
                        continue
                    if event == b"refresh":
                        s.queue_sync()
                    reply = None
                    command = re.fullmatch(rb"timer:(start|stop):(\d{1,14})", event)
                    if command:
                        try:
                            s.measure(command[1].decode("ascii"), int(command[2]))
                            reply = "ok"
                        except ValueError:
                            reply = "changed"
                        except OSError:
                            reply = "write"
                    elif event not in (b"tick", b"refresh", b"init"):
                        break
                    timer, timer_issue = s.timer_state()
                    st = s.index.status.copy()
                    now = now_ms()
                    revision = (st["version"], date.fromtimestamp(now / 1000), timer)
                    failed = bool(st["failed"] or st["error"])
                    if key != revision or recent is None or recent.needs_reload(now):
                        try:
                            window = RecentUsage(now,timer)
                            data = snapshot(s.index, revision[1], window)
                            key, recent = revision, window
                        except (sqlite3.Error, ValueError, OverflowError, OSError):
                            failed = True
                            recent = None
                            if key and key[1:] != revision[1:]:
                                data = {}
                    queued = s.sync_queued
                    payload = dict(data, updated=st["updated"], busy=st["busy"] or queued, queued=queued,
                                   scanStarted=st.get("started",0) if st["busy"] else 0,
                                   startFailed=st.get("startFailed",False),
                                   refreshSeconds=s.prefs["refresh"], latest=recent.latest(now) if recent else None,
                                   budget=s.prefs.get("budget", 0),
                                   windows=recent.windows(now) if recent else None,
                                   meterStart=timer[0] if timer else 0, meterEnd=timer[1] if timer else 0,
                                   meterFocused=len(timer)>2, meterIssue=timer_issue,
                                   failed=failed, manual=not s.prefs["refresh"], unit=s.prefs["unit"])
                    if event == b"init" and not self.headless:
                        if resume is None:
                            payload["marker"] = marker
                        else:
                            payload["restoredLink"] = resume
                    if reply:
                        payload["meterReply"] = reply
                    if not reply and payload == previous:
                        continue
                    child.stdin.write((json.dumps(payload, allow_nan=False)+"\n").encode("ascii"))
                    child.stdin.flush()
                    previous = payload
        except (OSError, ValueError, RuntimeError):
            pass
        finally:
            ready.set()

    def resume(self, link):
        # Only the private launcher handoff can restore an existing window.
        return self.change(dict(action="open",marker="0"*32),resume=link)

    def change(self, body, *, resume=None):
        action = body.get("action")
        marker = body.get("marker", "")
        if action not in ("open", "close") or (action == "open" and not re.fullmatch("[0-9a-f]{32}", marker)):
            raise ValueError("invalid orb request")
        with self.lock:
            if action == "close":
                self._stop()
                return self.status()
            if self.active():
                return self.status()
            if not self.status()["available"]:
                raise RuntimeError("悬浮球需要 Windows 版 Codex Meter，请使用完整的 EXE。")
            cmd = [str(self.exe)]
            if self.headless:
                cmd.append("--offscreen")
            try:
                child = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                         stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW,
                                         env=dict(os.environ, METER_DATA=str(self.dashboard.data)))
            except OSError as exc:
                raise RuntimeError("无法启动悬浮球，请检查程序文件或系统权限。") from exc
            self.child = child
            self.link = ""
            result, ready = {}, threading.Event()
            threading.Thread(target=self._serve, args=(child, marker, ready, result, resume), daemon=True).start()
            if not ready.wait(7) or "minimized" not in result or not self.active():
                self._stop()
                raise RuntimeError("悬浮球未能就绪，请稍后重试。")
            return dict(self.status(), **result)

    def _stop(self):
        child, self.child = self.child, None
        if child and child.poll() is None:
            # EOF tells the native message loop to close, including on server exit.
            try:
                child.stdin.close()
            except OSError:
                pass
            try:
                child.wait(timeout=2)
            except subprocess.TimeoutExpired:
                child.terminate()
                child.wait(timeout=2)

    def close(self):
        with self.lock:
            self._stop()
