"""Time windows over indexed responses. A measurement only stores two clock readings."""
from contextlib import closing
import json
import os
import time

from indexer import connect


WINDOWS = {"m5": 5, "m15": 15, "m60": 60, "m300": 300}
HISTORY = 20


def now_ms():
    return time.time_ns() // 1_000_000


class Measurements:
    """The server serializes changes. Different Codex homes have different clocks."""
    def __init__(self, db):
        self.path = db.with_suffix(".timers.json")
        self.entries = []
        self.issue = ""
        try:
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
            self.entries = records
        except FileNotFoundError:
            pass
        except (OSError, ValueError, RecursionError):
            self.issue = "计量记录无法读取。请备份 .meter 下的 .timers.json 文件后检查内容或权限。"

    @property
    def running(self):
        return self.entries[0][0] if self.entries and not self.entries[0][1] else 0

    def change(self, action, expected, now):
        if self.issue:
            raise ValueError(self.issue)
        if type(expected) is not int or self.running != expected:
            raise ValueError("计量状态已变化，请刷新后重试。")
        if action == "start" and not self.running:
            if self.entries and now < self.entries[0][1]:
                raise ValueError("本机时间早于上次结束时间，请检查系统时钟。")
            records = [[now, 0], *self.entries[:HISTORY]]
        elif action == "stop" and self.running:
            if now <= self.running:
                raise ValueError("结束时间必须晚于开始时间，请检查系统时钟。")
            records = [[self.running, now], *self.entries[1:HISTORY]]
        else:
            raise ValueError("计量操作无效，请刷新后重试。")
        tmp = self.path.with_suffix(".tmp")
        tmp.write_text(json.dumps(records), encoding="utf-8")
        os.replace(tmp, self.path)
        self.entries = records
        return records[0]

    def bounds(self, window, now):
        if window in WINDOWS:
            return now - WINDOWS[window] * 60000, now
        for start, end in self.entries:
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


def activity(index, start, end):
    """Bound chart density, including for measurements spanning multiple days."""
    if not 0 < start < end <= 32503680000000:
        raise ValueError("invalid activity window")
    seconds = (end - start + 59999) // 60000
    step = 1000 * next((s for s in (1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800,
                                   3600, 7200, 10800, 21600, 43200, 86400) if s >= seconds),
                       ((seconds+86399)//86400)*86400)
    with closing(connect(index.db)) as c:
        rows = [list(r) for r in c.execute(QUERY, dict(start=start,end=end,step=step))]
    return dict(start=start, end=end, step=step, rows=rows)
