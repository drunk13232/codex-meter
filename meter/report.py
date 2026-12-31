"""Build compact browser snapshots from local aggregates only."""
from contextlib import closing
from datetime import datetime
from functools import lru_cache
from hashlib import sha256
import json
import math
import os
import time

from indexer import connect
from parse import clean

DEFAULTS = dict(theme="light", refresh=30, private=False, rates={}, budget=0, unit="compact")
REFRESH_INTERVALS = (0, 5, 15, 30, 60, 300)
KINDS = ["主会话", "子代理", "自动审核"]
COUNTERS = ("bad", "repeat", "inherited", "resets", "fallback", "baseline", "anomaly", "direct", "pairs", "context")


def preferences(obj):
    result = DEFAULTS.copy()
    if not isinstance(obj, dict):
        raise ValueError("设置格式不正确")
    for key, allowed in dict(theme=["light","dark","system"], refresh=REFRESH_INTERVALS,
                             unit=["compact","full","cn"]).items():
        if obj.get(key) in allowed and (key!="refresh" or type(obj[key]) is int):
            result[key] = obj[key]
    result["private"] = obj.get("private") is True
    budget = obj.get("budget",0)
    if type(budget) is not int or not 0 <= budget <= 9*10**15:
        raise ValueError("月预算需要非负整数")
    result["budget"] = budget
    result["rates"] = rates = {}
    values = obj.get("rates", {})
    if not isinstance(values, dict) or len(values)>1000:
        raise ValueError("费率格式不正确")
    for model, row in values.items():
        if not (isinstance(model,str) and len(model) <= 150 and isinstance(row,list) and len(row)==3 and
                all(type(n) in (float,int) and math.isfinite(n) and 0 <= n <= 10**8 for n in row)):
            raise ValueError("每个模型需要三项非负单价")
        rates[model] = row
    return result


def load_prefs(folder):
    try:
        return preferences(json.loads((folder/"settings.json").read_text(encoding="utf-8")))
    except (OSError, ValueError, OverflowError):
        return preferences({})


def store_prefs(folder, obj):
    obj = preferences(obj)
    p = folder/"settings.tmp"
    p.write_text(json.dumps(obj, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(p, folder/"settings.json")
    return obj


def read_titles(root):
    out = {}
    try:
        with (root/"session_index.jsonl").open("rb") as f:
            for line in f:
                if len(line) > 65536:
                    continue
                try:
                    obj = json.loads(line)
                    title = clean(obj.get("thread_name"), 160)
                    if title:
                        out[clean(obj.get("id"))] = " ".join(title.split())
                except (ValueError, AttributeError, RecursionError):
                    continue
    except OSError:
        pass
    return out


def conversations(records, sessions, titles, private):
    """Keep every original file addressable. Group only along explicit lineage."""
    threads = {}
    for fid, (sid, sub, links) in records.items():
        threads.setdefault(sid, (fid, sub, links))

    def root(sid):
        seen = set()
        while sid in threads and sid not in seen:
            seen.add(sid)
            _, sub, (session, parent) = threads[sid]
            if not sub:
                return sid, True
            if session and session in threads and not threads[session][1]:
                return session, True
            dest = parent or (session if session != sid else "")
            if not dest:
                return sid, False
            sid = dest
        return (min(seen) if sid in seen else sid), False

    by_key, groups = {}, {}
    for fid, file in sessions.items():
        sid = records[fid][0]
        key, resolved = root(sid)
        # The public group ID is numeric even in privacy mode. Use a member
        # as the handle so a missing root never collides with a real group.
        gid = by_key.setdefault(key, fid)
        if gid not in groups:
            title = titles.get(key) or ""
            # A file id can be reused after a log disappears. Persist only a
            # stable digest of the root id, independent of title and privacy.
            ref = sha256(key.encode("utf-8","surrogatepass")).hexdigest()[:32]
            groups[gid] = [str(gid) if private else key, title, resolved, ref]
        file.append(gid)
    return groups


@lru_cache(maxsize=8192)
def _metadata(raw):
    # Repeated dashboard refreshes normally replace only a few file states.
    # Nothing from the optional title index is kept in this cache.
    return json.loads(raw)


def overview(index, private=False):
    titles = {} if private else read_titles(index.root)
    metrics = dict.fromkeys(COUNTERS, 0)
    metrics.update(empty=0, archived=0, records=0, indexed=0, pending=0)
    projects, models, sessions, limits, rows, errors = {}, {}, {}, {}, [], []
    records = {}
    with closing(connect(index.db)) as c:
        c.execute("BEGIN")
        for f in c.execute("SELECT * FROM files ORDER BY fid"):
            state = _metadata(f["state"])
            if state.get("sub") and "links" not in state:
                metrics["pending"] += 1
            fid = f["fid"]
            records[fid] = (state.get("sid") or f["name"],state.get("sub"),state.get("links", ("","")))
            for key in COUNTERS:
                metrics[key] += state.get(key,0)
            if f["error"]:
                errors.append([f["fid"] if private else f["name"], f["error"]])
            for name, snap in state.get("limits", {}).items():
                if snap["at"] > limits.get(name,{}).get("at",0):
                    limits[name] = snap
            metrics["indexed"] += 1
            metrics["archived"] += bool(f["archived"])
            if not f["count"]:
                metrics["empty"] += 1
                continue
            metrics["records"] += f["count"]
            name = f["name"]
            title = titles.get(name) or titles.get(state.get("sid")) or ""
            path = state.get("project") or "未知项目"
            pi = projects.setdefault(path,len(projects))
            kind = 2 if state.get("model") == "codex-auto-review" else int(bool(state.get("sub")))
            sessions[fid] = [str(fid) if private else name, title, pi, kind, bool(f["archived"])]
        for row in c.execute("SELECT * FROM hours"):
            fid,hour,model,*values = row
            mi = models.setdefault(model,len(models))
            rows.append([fid,hour,mi,*values])
    chats = conversations(records, sessions, titles, private)
    metrics["unresolved"] = sum(not entry[2] for entry in chats.values())
    projects = [f"项目 {i+1:03d}" for i in range(len(projects))] if private else list(projects)
    return dict(rows=rows, projects=projects, models=list(models), sessions=sessions, chats=chats,
                limits=sorted(limits.values(),key=lambda x:x["at"],reverse=True),
                metrics=metrics, errors=errors, private=private,
                home="本机 Codex" if private else str(index.root), zone=time.strftime("%Z"))


def report_edges(index, cuts):
    """Recount only the hours split by a report's exclusive time boundaries."""
    if not 1 <= len(cuts) <= 2 or any(type(ms) is not int or not 0 < ms < 32503680000000 for ms in cuts):
        raise ValueError("Invalid report boundaries")
    # Start from the small hours table. Restrict the individual responses
    # with the existing events primary key, including for very large logs.
    query = """
    SELECT h.fid, h.hour, h.model, sum(e.inp),sum(e.cache),sum(e.out),
           sum(e.reason),sum(e.total),sum(e.written),count(*),max(e.total),min(e.ms),max(e.ms)
    FROM hours AS h CROSS JOIN events AS e
    WHERE h.first < :cut AND h.last >= :cut AND e.fid=h.fid AND e.model=h.model
      AND e.ms>=h.first AND e.ms<:cut AND hour_key(e.ms)=h.hour
    GROUP BY h.fid,h.hour,h.model
    """
    with closing(connect(index.db)) as c:
        c.create_function("hour_key",1,lambda ms:int(datetime.fromtimestamp(ms/1000).strftime("%Y%m%d%H")))
        c.execute("BEGIN")
        return {str(cut):[list(r) for r in c.execute(query,{"cut":cut})] for cut in set(cuts)}


EVENTS_ORDER = {
    "latest": "ms DESC, seq DESC", "oldest": "ms, seq",
    "total": "total DESC, ms DESC, seq DESC",
    "net": "(max(inp-cache,0)+out) DESC, ms DESC, seq DESC",
    "fresh": "(max(inp-cache,0)) DESC, ms DESC, seq DESC",
    "output": "out DESC, ms DESC, seq DESC", "reason": "reason DESC, ms DESC, seq DESC",
    "cache": "cache DESC, ms DESC, seq DESC", "input": "inp DESC, ms DESC, seq DESC",
}


def detail(index, fid, start, end, model, page, all_rows=False, hour=None, order=None, bounds=None):
    start_day = datetime.strptime(start, "%Y-%m-%d")
    end_day = datetime.strptime(end, "%Y-%m-%d")
    if end_day <= start_day or hour is not None and (
            not 0 <= hour < 24 or (end_day-start_day).days != 1):
        raise ValueError("Invalid detail interval")
    start_ms, end_ms = (int(d.timestamp()*1000) for d in (start_day, end_day))
    if bounds is not None:
        if hour is not None or not start_ms <= bounds[0] < bounds[1] <= end_ms:
            raise ValueError("Invalid live bounds")
        start_ms, end_ms = bounds
    cond = "fid=? AND ms>=? AND ms<?"
    args = [fid,start_ms,end_ms]
    if model:
        cond += " AND model=?"
        args.append(model)
    if hour is not None:
        # Match parse.hours even in a repeated local hour at the end of DST.
        cond += " AND local_hour(ms)=?"
        args.append(hour)
    sort = EVENTS_ORDER[order or ("oldest" if all_rows else "latest")]
    with closing(connect(index.db)) as c:
        if hour is not None:
            c.create_function("local_hour", 1, lambda ms: datetime.fromtimestamp(ms/1000).hour)
        c.execute("BEGIN")
        count, tokens = c.execute("SELECT count(*), coalesce(sum(total),0) FROM events WHERE "+cond,args).fetchone()
        suffix = " ORDER BY " + sort + ("" if all_rows else " LIMIT 50 OFFSET ?")
        rows = c.execute("SELECT seq,ms,model,inp,cache,out,reason,total,written,win FROM events WHERE "+
                         cond+suffix,args if all_rows else [*args,page*50])
        return dict(total=count, tokens=tokens, events=[list(r) for r in rows])
