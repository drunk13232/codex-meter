"""Rank individual usage records across sessions, without loading log text."""
from array import array
from contextlib import closing
from datetime import datetime
from itertools import chain
import json
import threading

from indexer import connect


SCORES = {
    "total": "total", "net": "max(0,inp-cache)+out",
    "fresh": "max(0,inp-cache)", "output": "out", "reason": "reason",
}
COLUMNS = "fid,seq,ms,model,inp,cache,out,reason,total,written,win"
PAGE = 25
BANDS = (1, 10, 50)


def integer(value, lo, hi):
    if type(value) is not int or not lo <= value <= hi:
        raise ValueError("Invalid ranking parameter")
    return value


def query(body):
    score = SCORES[body["metric"]]
    start, end = (int(datetime.strptime(body[k], "%Y-%m-%d").timestamp()*1000)
                  for k in ("from", "until"))
    model = body.get("model", "")
    if end <= start or not isinstance(model, str):
        raise ValueError("Invalid time or model")
    scope = "ms>=? AND ms<?"
    args = [start, end]
    if model:
        scope += " AND model=?"
        args.append(model)
    ids = body.get("ids")
    if ids is not None:
        if not isinstance(ids, list):
            raise ValueError("Invalid sessions")
        for fid in ids:
            integer(fid, 1, 2**53-1)
        scope += " AND fid IN (SELECT value FROM json_each(?))"
        args.append(json.dumps(ids, separators=(",", ":")))
    minimum = integer(body.get("minimum", 0), 0, 2**53-1)
    if minimum:
        scope += " AND ("+score+")>=?"
        args.append(minimum)
    hit = body.get("hit")
    if hit is not None:
        # A response without input has no cache hit rate.
        scope += " AND inp>0 AND cache*100<=inp*?"
        args.append(integer(hit, 0, 100))
    sql = ("SELECT "+score+",fid,seq FROM events WHERE "+scope+
           " ORDER BY 1 DESC,ms DESC,fid,seq")
    return sql, args, start, end, model


def describe(rows):
    # Packed (value, file id, sequence) triples in descending order. Nearest
    # rank percentiles are measured from the small end of this same ordering.
    n = len(rows)//3
    def percentile(p):
        return rows[3*(n-(n*p+99)//100)] if n else None

    def first(size):
        return dict(count=size, amount=sum(rows[:3*size:3]))

    return dict(**first(n), median=percentile(50), p90=percentile(90),
                maximum=percentile(100), bands={p:first((n*p+99)//100) for p in BANDS})


def nearby(c, item, start, end, model):
    # Preserve the date and model. Show ordinary neighbours even when a
    # minimum or cache filter excluded them from the leaderboard.
    fid, seq, ms = item[:3]
    where = "fid=? AND ms>=? AND ms<?"
    args = [fid, start, end]
    if model:
        where += " AND model=?"
        args.append(model)
    def side(op, order):
        sql = ("SELECT "+COLUMNS+" FROM events WHERE "+where+" AND (ms,seq)"+op+
               "(?,?) ORDER BY ms "+order+",seq "+order+" LIMIT 3")
        return [list(r) for r in c.execute(sql, [*args, ms, seq])]
    return side("<", "DESC")[::-1]+[item]+side(">", "ASC")


class Ranking:
    """Only the most recent ordering is kept, shared by pages and exports."""

    def __init__(self, index):
        self.index = index
        self.lock = threading.Lock()
        self.key = None
        self.rows = self.summary = None

    def read(self, body):
        version = integer(body["version"], 0, 2**53-1)
        sql, args, start, end, model = query(body)
        top = integer(body.get("top", 100), 1, 100)
        page = integer(body.get("page", 0), 0, 2**31-1)
        limit = integer(body.get("limit", PAGE), 1, 10000)
        rank = body.get("rank")
        if top not in (*BANDS, 100):
            raise ValueError("Invalid share")
        key = (version, sql, args)
        with self.lock:
            if version != self.index.status["version"]:
                return dict(changed=True)
            with closing(connect(self.index.db)) as c:
                c.row_factory = None
                c.execute("BEGIN")
                if key != self.key:
                    # Only keep numeric pointers. A page change does not sort
                    # the log again or send the entire result to the browser.
                    rows = array("q", chain.from_iterable(c.execute(sql, args)))
                    self.rows, self.summary, self.key = rows, describe(rows), key
                rows, summary = self.rows, self.summary
                count = (summary["count"]*top+99)//100
                page = min(page, max(0, (count-1)//PAGE))
                lo, hi = page*PAGE, min(count, page*PAGE+limit)
                if rank is not None:
                    hi = integer(rank, 1, count)
                    lo = hi-1
                items = []
                for i in range(lo, hi):
                    pair = rows[i*3+1:i*3+3]
                    record = c.execute("SELECT "+COLUMNS+" FROM events WHERE fid=? AND seq=?", tuple(pair)).fetchone()
                    if record is None:
                        return dict(changed=True)
                    items.append(list(record))
                if rank is not None:
                    items = nearby(c, items[0], start, end, model)
            if version != self.index.status["version"]:
                return dict(changed=True)
            return dict(summary=summary, count=count, page=page, size=PAGE, items=items)
