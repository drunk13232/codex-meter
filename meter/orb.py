"""A private, aggregate-only pipe between the local index and the Windows orb."""
from contextlib import closing
from datetime import date
from pathlib import Path
import json
import os
import re
import sqlite3
import subprocess
import threading

from indexer import connect
from report import _metadata


def snapshot(index, today):
    """Match the dashboard's local calendar and per-hour uncached input clamp."""
    first = int(today.replace(day=1).strftime("%Y%m%d")) * 100
    start = int(today.strftime("%Y%m%d")) * 100
    latest = {}
    with closing(connect(index.db)) as db:
        db.execute("BEGIN")
        month, total, net, inp, cached = db.execute("""
            SELECT sum(total), sum(total) FILTER (WHERE hour>=?1),
                   sum(max(0,inp-cache)+out) FILTER (WHERE hour>=?1),
                   sum(inp) FILTER (WHERE hour>=?1), sum(cache) FILTER (WHERE hour>=?1)
            FROM hours WHERE hour>=?2 AND hour<?3""", (start, first, start+100)).fetchone()
        for row in db.execute("SELECT state FROM files"):
            limit = _metadata(row[0]).get("limits", {}).get("codex")
            if limit and limit["at"] > latest.get("at", 0):
                latest = limit
    data = dict(today=total or 0, net=net or 0, month=month or 0,
                hit=round(100*cached/inp, 2) if inp else None, limitAt=latest.get("at", 0))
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
        self.lock = threading.Lock()

    def active(self):
        child = self.child
        return child is not None and child.poll() is None

    def status(self):
        return dict(available=os.name == "nt" and self.exe.is_file(), active=self.active())

    def _serve(self, child, marker, ready, result):
        # Only this worker writes the pipe. A cached snapshot survives an
        # unchanged scan, but never a date rollover or an index revision.
        s = self.dashboard
        key, data, previous = None, {}, None
        try:
            with child.stdout, child.stdin:
                for raw in child.stdout:
                    if self.child is not child:
                        break
                    event = raw.strip()
                    if event == b"reopen":
                        if not self.headless:
                            self.reopen(s.url)
                        break
                    if event in (b"linked", b"ready"):
                        result["minimized"] = event == b"linked"
                        ready.set()
                        continue
                    if event == b"refresh":
                        s.sync_queued = True
                    if event not in (b"tick", b"refresh", b"init"):
                        break
                    st = s.index.status.copy()
                    revision = (st["version"], date.today())
                    failed = bool(st["failed"] or st["error"])
                    if key != revision:
                        try:
                            data = snapshot(s.index, revision[1])
                            key = revision
                        except (sqlite3.Error, ValueError, OSError):
                            failed = True
                            if key and key[1] != revision[1]:
                                data = {}
                    payload = dict(data, updated=st["updated"], busy=st["busy"] or s.sync_queued,
                                   failed=failed, manual=not s.prefs["refresh"], unit=s.prefs["unit"])
                    if event == b"init" and not self.headless:
                        payload["marker"] = marker
                    if payload == previous:
                        continue
                    child.stdin.write((json.dumps(payload, allow_nan=False)+"\n").encode("ascii"))
                    child.stdin.flush()
                    previous = payload
        except (OSError, ValueError, RuntimeError):
            pass
        finally:
            ready.set()

    def change(self, body):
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
            result, ready = {}, threading.Event()
            threading.Thread(target=self._serve, args=(child, marker, ready, result), daemon=True).start()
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
