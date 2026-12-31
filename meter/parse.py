"""Read only Codex usage metadata. No message text is written to the index."""
from compression import zstd
from datetime import datetime
from hashlib import blake2s
import json
import re

# Bound memory even when an unrelated image/tool result spans hundreds of MiB.
BLOCK = 1024 * 1024
MAX_ROW = 8 * BLOCK
UUID = re.compile(r"([0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})$", re.I)
FIELDS = ("input_tokens", "cached_input_tokens", "output_tokens",
          "reasoning_output_tokens", "total_tokens", "cache_write_input_tokens")
READER_VERSION = 3
# Only use a short prefix to recognize an unambiguous outer type. In other
# key orders a large payload can precede the type, even on valid usage rows.
ROW_HEADER = re.compile(rb'\s*\{\s*(?:"timestamp"\s*:\s*"[^"\\]*"\s*,\s*)?"type"\s*:\s*"(\w+)"')
META_TYPES = (b"token_usage_record", b"turn_context", b"session_meta")
META_TAGS = tuple(b'"'+kind+b'"' for kind in (*META_TYPES,b"token_count"))


def metadata_row(line):
    match = ROW_HEADER.match(line, 0, 256)
    if match:
        kind = match[1]
        return kind in META_TYPES or (kind == b"event_msg" and b'"token_count"' in line)
    return any(tag in line for tag in META_TAGS)


def log_key(path):
    stem = path.name.removesuffix(".zst").removesuffix(".jsonl")
    m = UUID.search(stem)
    return m.group(1).lower() if m else stem


def marker(source, offset):
    """Small fingerprints around both ends of the already indexed prefix."""
    h = blake2s(digest_size=16)
    for pos in (0, max(0, offset - 1024)):
        source.seek(pos)
        h.update(source.read(min(1024, offset - pos)))
    return h.hexdigest()


def usage_sample(line, start):
    """Fingerprint the last counted response, even behind a long tool result."""
    line = line.removesuffix(b"\r")
    length = len(line)
    sample = line if length <= 4096 else line[:2048] + line[-2048:]
    return [start, length, blake2s(sample, digest_size=16).hexdigest()]


def usage_matches(source, probe, size):
    if not probe:
        return True
    start, length, expected = probe
    # The existing end marker already covers a short response at either end.
    if start >= size - 1024 or start + length <= 1024:
        return True
    source.seek(start)
    if length <= 4096:
        sample = source.read(length)
    else:
        sample = source.read(2048)
        source.seek(start + length - 2048)
        sample += source.read(2048)
    return blake2s(sample, digest_size=16).hexdigest() == expected


def clean(value, n=250):
    if not isinstance(value, str):
        return ""
    # JSON permits escaped, unpaired UTF-16 surrogates. They cannot be
    # written to SQLite as TEXT and must not abort scans of other logs.
    return value.strip()[:n].encode("utf-8", "replace").decode("utf-8")


def lineage(meta):
    """Only explicit session and parent IDs can associate another thread."""
    src = meta.get("source")
    sub = src.get("subagent") if isinstance(src, dict) else None
    spawn = sub.get("thread_spawn") if isinstance(sub, dict) else None
    parent = clean(meta.get("parent_thread_id"))
    if not parent and isinstance(spawn, dict):
        parent = clean(spawn.get("parent_thread_id"))
    return [clean(meta.get("session_id")), parent]


def header_links(path):
    # One-time upgrade of cached 1.0 subagents. Never read the whole history.
    try:
        with (zstd.open(path) if path.suffix == ".zst" else path.open("rb")) as source:
            raw = source.readline(MAX_ROW + 1)
        if len(raw) <= MAX_ROW:
            row = json.loads(raw)
            if row.get("type") == "session_meta":
                return lineage(row["payload"])
    except (OSError, EOFError, zstd.ZstdError, ValueError, RecursionError, KeyError, AttributeError):
        pass
    return None


def project(s):
    s = clean(s, 2048).removeprefix("\\\\?\\").replace("\\", "/")
    if len(s) > 3:
        s = s.rstrip("/")
    return s[:1].upper() + s[1:] if s[1:2] == ":" else s


def read_usage(value):
    if not isinstance(value, dict):
        return None
    if not any(k in value for k in ("input_tokens", "output_tokens", "total_tokens")):
        return None
    v = [value.get(k, 0) or 0 for k in FIELDS]
    if not all(type(n) is int and 0 <= n < 10**15 for n in v):
        return None
    v[4] = v[4] or v[0] + v[2]
    return v


def snapshot(r, ms):
    if not isinstance(r, dict):
        return None
    windows = []
    for key in ("primary", "secondary"):
        w = r.get(key)
        if isinstance(w, dict) and type(w.get("used_percent")) in (float, int):
            minutes = w.get("window_minutes")
            reset = w.get("resets_at")
            if 0 <= w["used_percent"] <= 10000:
                windows.append([w["used_percent"], minutes if type(minutes) is int else None,
                                reset if type(reset) is int else None])
    if windows:
        return dict(id=clean(r.get("limit_id")) or "codex", at=ms, windows=windows)


def consume(row, state, entries, ordinal):
    """A cumulative counter is a checkpoint, not an amount to add per record."""
    t, p = row.get("type"), row.get("payload")
    if not isinstance(p, dict):
        return
    if t == "session_meta":
        # Nested history may contain session_meta of the parent. Keep the outer ID.
        if state.get("meta"):
            state["nested"] = True
            return
        src = p.get("source")
        links = lineage(p)
        parent = links[1]
        sub = bool(parent) or isinstance(src, dict) and "subagent" in src or src == "subagent"
        start = p.get("subagent_history_start_ordinal")
        state.update(meta=True, sid=clean(p.get("id")), project=project(p.get("cwd")),
                     sub=sub, links=links, fork=bool(p.get("forked_from_id")),
                     skip=start if type(start) is int and start >= 0 else 0,
                     start=clean(p.get("timestamp")), source=clean(src, 60))
        return
    if t == "turn_context":
        state["model"] = clean(p.get("model"), 150) or state.get("model", "")
        if not state.get("project"):
            state["project"] = project(p.get("cwd"))
        return
    record = t == "token_usage_record"
    if not record and (t != "event_msg" or p.get("type") != "token_count"):
        return
    dt = datetime.fromisoformat(row["timestamp"])
    ms = int(dt.timestamp() * 1000)
    if not 0 < ms < 32503680000000:
        raise ValueError("timestamp")
    # New versions write one response record followed by a token_count update.
    # Keep the two streams independent. Context compaction is itself a response,
    # but some versions exclude it from the cumulative token_count checkpoint.
    if record:
        info = dict(total_token_usage=p.get("thread_token_usage"),last_token_usage=p.get("usage"))
    else:
        info = p.get("info")
    current = read_usage(info.get("total_token_usage")) if isinstance(info, dict) else None
    last = read_usage(info.get("last_token_usage")) if isinstance(info, dict) else None
    channel = "thread" if record else "prev"
    prev = state.get(channel)
    if current is not None:
        state[channel] = current

    # Child history has its own timestamps on replay; ordinals are authoritative.
    if ordinal < state.get("skip", 0) or (
        state.get("fork") and state.get("start") and
        dt.timestamp() < datetime.fromisoformat(state["start"]).timestamp()
    ) or (
        record and (state.get("sub") or state.get("fork")) and
        state.get("sid") and p.get("thread_id") and state["sid"] != p["thread_id"]
    ):
        state["inherited"] += 1
        return
    snap = snapshot(p.get("rate_limits"), ms)
    if snap:
        state.setdefault("limits", {})[snap["id"]] = snap
    if info is None:
        return
    same_total = current is not None and prev is not None and current[4] == prev[4]
    identified = record and isinstance(p.get("response_id"), str) and bool(p["response_id"].strip())
    if record and p.get("response_id"):
        ident = blake2s(str(p["response_id"]).encode("utf-8", "surrogatepass"),digest_size=12).hexdigest()
        prior_id = state.get("response")
        # A writer can emit new, individually identified responses while
        # the thread checkpoint stands still. Still reject replayed IDs.
        if prior_id == ident or (same_total and ident in state.get("plateau", ())):
            state[channel] = prev
            state["repeat"] += 1
            return
        if same_total and prior_id:
            state["plateau"] = (state.get("plateau", []) + [prior_id])[-32:]
        else:
            state.pop("plateau", None)
        state["response"] = ident
    if not record and type(info.get("model_context_window")) is int and 0 < info["model_context_window"] < 10**15:
        state["window"] = info["model_context_window"]
    if not record and (pending := state.pop("pending",None)):
        if (last and last == pending[0]) or (current and current == pending[1]):
            state["pairs"] += 1
            if entries and state.get("window"):
                entries[-1] = (*entries[-1][:-1],state["window"])
            return
    if same_total and not (identified and last and last[4]):
        state["repeat"] += 1
        return
    if current is not None and prev is not None and current[4] < prev[4]:
        state["resets"] += 1
        prev = None
    if record and last:
        # Actual per-response usage has priority over inferred deltas.
        v = last
        state["pending"] = [last,current]
    elif current is None:
        if not last:
            raise ValueError("missing counters")
        # For older logs with last-only events, advance an existing baseline too.
        sig = [ms, last]
        if state.get("sig") == sig:
            state["repeat"] += 1
            return
        if prev:
            state[channel] = [a+b for a, b in zip(prev, last)]
        v = last
    elif prev is not None:
        delta = [a-b for a,b in zip(current, prev)]
        if min(delta) < 0 or (not delta[0] and not delta[2] and last and last[0]+last[2]):
            v = last or [max(0, n) for n in delta]
            state["fallback"] += 1
        else:
            v = delta
    else:
        # A resumed/forked rollout can begin with a nonzero inherited baseline.
        v = last if last and last[4] else current
        if v[4] != current[4]:
            state["baseline"] += 1
    if not v[4]:
        return
    if not v[0] and not v[2] and isinstance(info.get("last_token_usage"),dict) and "input_tokens" in info["last_token_usage"]:
        state["context"] += 1
        return
    state["sig"] = [ms, last]
    model = clean(p.get("model"), 150) or clean(info.get("model"), 150) or state.get("model") or "未知模型"
    if v[1] > v[0] or v[3] > v[2] or v[0] + v[2] != v[4]:
        state["anomaly"] += 1
    state["direct"] += int(record)
    window = state.get("window")
    entries.append((ordinal, ms, model, *v, window if type(window) is int else 0))


def chunks(stream, remaining):
    """Yield bounded lines, including final non-newline-terminated snapshots."""
    pending = b""
    long_line = False
    offset = 0
    while remaining is None or remaining > 0:
        buf = stream.read(BLOCK if remaining is None else min(BLOCK, remaining))
        if not buf:
            if remaining:
                raise OSError("truncated")
            break
        if remaining is not None:
            remaining -= len(buf)
        parts = buf.split(b"\n")
        parts[0] = pending + parts[0]
        pending = parts.pop()
        for line in parts:
            offset += len(line) + 1
            yield line if not long_line else b"", offset, True
            long_line = False
        if len(pending) > MAX_ROW:
            # Preserve the prefix to identify overlong usage records only.
            offset += len(pending) - 512
            pending = pending[:512]
            long_line = True
    if pending:
        yield pending if not long_line else b"", offset + len(pending), False


def scan_file(item, cancel=None):
    path, size, mtime, cached = item
    packed = path.suffix == ".zst"
    state = {k: 0 for k in ("repeat", "inherited", "resets", "fallback", "bad",
                              "baseline", "anomaly", "lines", "offset", "direct", "pairs","context")}
    state["reader"] = READER_VERSION
    append = False
    entries = []
    with path.open("rb") as raw:
        if cached and not packed and cached["size"] < size:
            old = json.loads(cached["state"])
            # On the first append after an upgrade, recover usage skipped by
            # the older filter. Leave inactive logs alone until a rebuild.
            if (old.get("reader")==READER_VERSION and old["offset"] and
                    marker(raw, old["offset"]) == old.get("mark") and
                    usage_matches(raw, old.get("usage_probe"), old["offset"])):
                if old.get("complete"):
                    append, state = True, old
                elif old.pop("accepted_tail",False):
                    # A complete JSON object was counted before its line ending
                    # arrived. Consume the separator once, without a new ordinal.
                    raw.seek(old["offset"])
                    sep = raw.read(min(size-old["offset"],2))
                    if sep.startswith((b"\n",b"\r\n")):
                        old["offset"] += 1 if sep[0] == 10 else 2
                        append, state = True, old
        raw.seek(state["offset"])
        stream = zstd.ZstdFile(raw, "rb") if packed else raw
        start = state["offset"]
        state["complete"] = True
        last_usage = None
        try:
            for line, used, complete in chunks(stream, None if packed else size-start):
                ordinal = state["lines"]
                if cancel is not None and ordinal % 2048 == 0 and cancel.is_set():
                    raise InterruptedError()
                relevant = ordinal == 0 or metadata_row(line)
                if not complete and not packed:
                    # An active writer may be midway through a line. Keep the
                    # checkpoint *before* the incomplete tail, never its bytes.
                    if not relevant or len(line) > MAX_ROW:
                        break
                    try:
                        tail = json.loads(line)
                    except (ValueError, RecursionError):
                        break
                    state["accepted_tail"] = True
                state["lines"] += 1
                state["offset"] = used + start
                state["complete"] = complete
                if not relevant:
                    continue
                try:
                    if len(line) > MAX_ROW:
                        raise ValueError("long record")
                    consume(tail if not complete and not packed else json.loads(line), state, entries, ordinal)
                    if not packed and entries and entries[-1][0] == ordinal:
                        last_usage = line, state["offset"] - len(line) - int(complete)
                except (ValueError, KeyError, TypeError, AttributeError, OverflowError, OSError, RecursionError):
                    state["bad"] += 1
        finally:
            if packed:
                stream.close()
        if not packed:
            if last_usage:
                state["usage_probe"] = usage_sample(*last_usage)
            state["mark"] = marker(raw, state["offset"])
            # Keep the append checkpoint before an incomplete line, but also
            # recognize writers that finish that line in place without growing.
            if state["offset"] < size:
                state["tail_mark"] = marker(raw, size)
            else:
                state.pop("tail_mark", None)
    return state, entries, append


def hours(entries):
    # Cache only aggregates for the fast dashboard. Keep timestamps for drill-down.
    groups = {}
    for _, ms, model, *v in entries:
        dt = datetime.fromtimestamp(ms / 1000)
        key = ((dt.year*10000 + dt.month*100 + dt.day)*100 + dt.hour, model)
        bucket = groups.get(key)
        if bucket is None:
            bucket = groups[key] = [0,0,0,0,0,0,0,0,ms,ms]
        for i in range(6):
            bucket[i] += v[i]
        bucket[6] += 1
        bucket[7] = max(bucket[7], v[4])
        bucket[8] = min(bucket[8], ms)
        bucket[9] = max(bucket[9], ms)
    return [(*k,*v) for k,v in groups.items()]
