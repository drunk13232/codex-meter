"""Exact time windows with optional per-measurement conversation selection."""
from contextlib import closing
import json
import os
import re
import time

from indexer import connect


WINDOWS = {"m5": 5, "m15": 15, "m60": 60, "m300": 300}
HISTORY = 20


def now_ms():
    return time.time_ns() // 1_000_000


def _save(path, data):
    tmp = path.with_suffix(".tmp")
    tmp.write_text(json.dumps(data), encoding="utf-8")
    os.replace(tmp, path)


def _valid_ref(value):
    return isinstance(value,str) and bool(re.fullmatch("[0-9a-f]{32}",value))


class Measurements:
    """The server serializes changes. Different Codex homes have different clocks."""
    def __init__(self, db):
        self.path = db.with_suffix(".timers.json")
        self.focus_path = db.with_suffix(".timer-focus.json")
        self.entries = []
        self.issue = ""
        try:
            # Keep 1.3's time file readable by older installations. Only a
            # deliberately scoped measurement needs a separate lookup key.
            records = json.loads(self.path.read_text(encoding="utf-8"))
            if not isinstance(records, list) or len(records) > HISTORY + 1:
                raise ValueError
            for i, pair in enumerate(records):
                if not isinstance(pair, list) or len(pair) != 2:
                    raise ValueError
                start, end = pair
                if (type(start) is not int or type(end) is not int or not 0 < start < 32503680000000
                        or not (start < end <= 32503680000000 or (i == 0 and end == 0))
                        or i and end > records[i-1][0]):
                    raise ValueError
        except FileNotFoundError:
            return
        except (OSError, ValueError, RecursionError):
            self.issue = "计量记录无法读取。请备份 .meter 下的 .timers.json 文件后检查内容或权限。"
            return
        try:
            refs = json.loads(self.focus_path.read_text(encoding="utf-8"))
            if not isinstance(refs,dict) or not all(_valid_ref(v) for v in refs.values()):
                raise ValueError
            for pair in records:
                ref = refs.get(str(pair[0]))
                if ref:
                    pair.append(ref)
        except FileNotFoundError:
            pass
        except (OSError, ValueError, RecursionError):
            self.issue = "计量范围无法读取。请备份并检查 .meter 下的 .timer-focus.json 文件。"
            return
        self.entries = records

    @property
    def running(self):
        return self.entries[0][0] if self.entries and not self.entries[0][1] else 0

    def change(self, action, expected, now, ref="", start=None, prior=None):
        if self.issue:
            raise ValueError(self.issue)
        if type(expected) is not int or self.running != expected:
            raise ValueError("计量状态已变化，请刷新后重试。")
        if ref != "" and not _valid_ref(ref):
            raise ValueError("无效的对话标识。")
        if action == "focus":
            old = next((r for r in self.entries if r[0]==start),None)
            if not old or type(start) is not int or (old[2] if len(old)>2 else "") != prior:
                raise ValueError("计量范围已变化，请刷新后重试。")
            changed = [*old[:2], *([ref] if ref else [])]
            records = [changed if r is old else r for r in self.entries]
            self._save_focus(records)
            self.entries = records
            return changed
        if action == "start" and not self.running:
            if self.entries and now < self.entries[0][1]:
                raise ValueError("本机时间早于上次结束时间，请检查系统时钟。")
            records = [[now, 0, *([ref] if ref else [])], *self.entries[:HISTORY]]
            # Write a new binding first. If the second write fails, its
            # unreferenced key has no effect on any older time window.
            if ref or self.focus_path.exists():
                self._save_focus(records)
        elif action == "stop" and self.running:
            if now <= self.running:
                raise ValueError("结束时间必须晚于开始时间，请检查系统时钟。")
            records = [[self.running, now, *self.entries[0][2:]], *self.entries[1:HISTORY]]
        else:
            raise ValueError("计量操作无效，请刷新后重试。")
        _save(self.path, [r[:2] for r in records])
        self.entries = records
        return records[0]

    def _save_focus(self, records):
        _save(self.focus_path, {str(r[0]):r[2] for r in records if len(r)>2})

    def bounds(self, window, now):
        if window in WINDOWS:
            return now - WINDOWS[window] * 60000, now
        for start, end, *_ in self.entries:
            if window == str(start):
                return start, end or max(start + 1, now)
        raise ValueError("计量记录不存在")


# Use the existing hours table to skip sessions outside the selected interval.
# The second check on ms keeps the first and last partial minutes exact.
QUERY = """
SELECT fid, (ms - :start) / :step AS bucket, model,
       sum(inp),sum(cache),sum(out),sum(reason),sum(total),sum(written),
       count(*),max(total),min(ms),max(ms)
FROM events
WHERE fid IN (SELECT fid FROM hours WHERE last >= :start AND first < :end)
  AND ms >= :start AND ms < :end
GROUP BY fid,bucket,model
"""


def activity_rows(c, start, end):
    """Bound chart density, including for measurements spanning multiple days."""
    if not 0 < start < end <= 32503680000000:
        raise ValueError("invalid activity window")
    seconds = (end - start + 59999) // 60000
    step = 1000 * next((s for s in (1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800,
                                   3600, 7200, 10800, 21600, 43200, 86400) if s >= seconds),
                       ((seconds+86399)//86400)*86400)
    return step, c.execute(QUERY, dict(start=start,end=end,step=step))


def activity(index, start, end):
    with closing(connect(index.db)) as c:
        step, result = activity_rows(c,start,end)
        rows = [list(r) for r in result]
    return dict(start=start, end=end, step=step, rows=rows)
