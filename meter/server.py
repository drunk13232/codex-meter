"""Loopback-only local dashboard. No external requests or Codex account access."""
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parent))

from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import argparse
import gzip
import json
import os
import re
import secrets
import subprocess
import threading
import time
import traceback
import webbrowser
from urllib.parse import urlsplit, parse_qs

from indexer import home, data_dir, Index, database
from report import overview, detail, load_prefs, store_prefs, report_edges
from activity import Measurements, activity, now_ms
from ranking import Ranking
from orb import OrbHost

ASSETS = {"/":"index.html", "/app.js":"app.js", "/stats.js":"stats.js", "/trace.js":"trace.js", "/live.js":"live.js",
          "/measure.js":"measure.js","/digest.js":"digest.js","/poster.js":"poster.js","/reports.js":"reports.js",
          "/ranking.js":"ranking.js",
          "/style.css":"style.css", "/mark.svg":"mark.svg"}
TYPES = {".html":"text/html; charset=utf-8", ".js":"text/javascript; charset=utf-8",
         ".css":"text/css; charset=utf-8", ".svg":"image/svg+xml"}


def encode(value):
    return json.dumps(value,ensure_ascii=False,separators=(",",":"),allow_nan=False).encode()


def launch(url):
    for base in ("ProgramFiles(x86)", "ProgramFiles", "LOCALAPPDATA"):
        for browser in ("Microsoft/Edge/Application/msedge.exe","Google/Chrome/Application/chrome.exe"):
            app = Path(os.environ.get(base,"")) / browser
            if app.is_absolute() and app.is_file():
                try:
                    subprocess.Popen([str(app),"--app="+url,"--window-size=1460,940"],close_fds=True)
                    return
                except OSError:
                    pass
    if not webbrowser.open(url):
        raise RuntimeError("未找到可用的浏览器")


class Dashboard(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False

    def __init__(self, root, data, idle=180, headless=False):
        self.data = data
        self.prefs = load_prefs(data)
        self.index = Index(root, data)
        self.ranking = Ranking(self.index)
        self.orb = OrbHost(self, launch, headless)
        self.timers = Measurements(self.index.db)
        self.timer_lock = threading.Lock()
        self.sync_queued = False
        self.secret = secrets.token_urlsafe(32)
        self.lock = threading.Lock()
        self.last_client = self.last_sync = time.monotonic()
        self.idle = idle
        self.cached = (None,None)
        super().__init__(("127.0.0.1",0), Handler)
        self.host = "127.0.0.1:%d" % self.server_port
        self.url = "http://"+self.host+"/#"+self.secret

    def sync(self, full=False):
        if self.index.start(full):
            self.last_sync = time.monotonic()

    def timer_state(self):
        with self.timer_lock:
            entries = self.timers.entries
            return (tuple(entries[0]) if entries else ()), bool(self.timers.issue)

    def measure(self, action, running, ref="", start=None, prior=None):
        """Both interfaces use the same history, stale-write check and final scan."""
        with self.timer_lock:
            record = self.timers.change(action, running, now_ms(), ref, start, prior)
            entries = self.timers.entries
        if action == "stop":
            if self.index.status["busy"]:
                self.sync_queued = True
            else:
                self.sync()
        return dict(record=record, timers=entries)

    def service_actions(self):
        now = time.monotonic()
        if self.orb.active():
            self.last_client = now
        if self.idle and now-self.last_client > self.idle:
            self.index.cancel.set()
            threading.Thread(target=self.shutdown,daemon=True).start()
            self.idle = 0
        interval = self.prefs["refresh"]
        if (self.sync_queued or interval and now-self.last_sync>=interval) and not self.index.status["busy"]:
            self.sync_queued = False
            self.sync()

    def server_close(self):
        self.orb.close()
        super().server_close()

    def dataset(self):
        with self.lock:
            key = (self.index.status["version"],self.prefs["private"])
            if key != self.cached[0]:
                result = overview(self.index, self.prefs["private"])
                result["version"] = key[0]
                self.cached = key, gzip.compress(encode(result),compresslevel=3)
            return self.cached[1]


class Handler(BaseHTTPRequestHandler):
    server_version = "Meter"
    sys_version = ""

    def log_message(self, *args):
        pass

    def setup(self):
        super().setup()
        self.connection.settimeout(10)

    def send(self, payload, code=200, mime="application/json; charset=utf-8", zipped=False):
        if not isinstance(payload, bytes):
            payload = encode(payload)
        self.send_response(code)
        self.send_header("Content-Type",mime)
        self.send_header("Content-Length",str(len(payload)))
        if zipped:
            self.send_header("Content-Encoding","gzip")
        self.send_header("Cache-Control","no-store")
        self.send_header("X-Content-Type-Options","nosniff")
        self.send_header("X-Frame-Options","DENY")
        self.send_header("Referrer-Policy","no-referrer")
        self.send_header("Cross-Origin-Resource-Policy","same-origin")
        self.send_header("Content-Security-Policy","default-src 'self'; object-src 'none'; "
            "frame-ancestors 'none'; base-uri 'none'; form-action 'none'; "
            "style-src 'self' 'unsafe-inline'; img-src 'self' data:")
        self.end_headers()
        self.wfile.write(payload)

    def do_POST(self):
        self.route(True)

    def do_GET(self):
        self.route(False)

    def route(self, post):
        s = self.server
        try:
            if self.headers.get("Host") != s.host or self.headers.get("Origin") not in (None, "http://"+s.host):
                return self.send({},403)
            url = urlsplit(self.path)
            if not post and url.path in ASSETS:
                p = Path(__file__).parent/"web"/ASSETS[url.path]
                return self.send(p.read_bytes(),mime=TYPES[p.suffix])
            if not secrets.compare_digest(self.headers.get("X-Meter","").encode(), s.secret.encode()):
                return self.send({"error":"请从 Codex Meter 重新打开窗口。"},403)
            s.last_client = time.monotonic()
            if post:
                n = int(self.headers.get("Content-Length","0"))
                if n < 0 or n > (2097152 if url.path == "/api/ranking" else 131072):
                    return self.send({},413)
                body = json.loads(self.rfile.read(n) or b"{}")
                if url.path == "/api/orb":
                    try:
                        return self.send(s.orb.change(body))
                    except RuntimeError as exc:
                        return self.send({"error": str(exc)},409)
                if url.path == "/api/ranking":
                    result = s.ranking.read(body)
                    return self.send(gzip.compress(encode(result),compresslevel=2),zipped=True)
                if url.path == "/api/settings":
                    with s.lock:
                        s.prefs = store_prefs(s.data,body)
                    return self.send(s.prefs)
                if url.path == "/api/sync":
                    s.sync(body.get("full") is True)
                    return self.send(s.index.status.copy())
                if url.path == "/api/timer":
                    try:
                        result = s.measure(body.get("action"),body.get("running"),body.get("ref",""),
                                           body.get("start"),body.get("prior"))
                    except ValueError as exc:
                        return self.send({"error":str(exc)},409)
                    return self.send(result)
            elif url.path == "/api/status":
                return self.send(dict(**s.index.status, prefs=s.prefs,timers=s.timers.entries,orb=s.orb.status(),
                                      timerIssue=s.timers.issue,queued=s.sync_queued))
            elif url.path == "/api/data":
                return self.send(s.dataset(),zipped=True)
            elif url.path == "/api/report-edges":
                q = parse_qs(url.query, max_num_fields=3)
                version = int(q["version"][0])
                if version != s.index.status["version"]:
                    return self.send(dict(changed=True))
                result = report_edges(s.index,[int(ms) for ms in q["cut"]])
                if version != s.index.status["version"]:
                    return self.send(dict(changed=True))
                return self.send(dict(edges=result))
            elif url.path == "/api/live":
                q = parse_qs(url.query, max_num_fields=2)
                version = int(q["version"][0])
                if version != s.index.status["version"]:
                    return self.send(dict(changed=True))
                window = q["window"][0]
                with s.timer_lock:
                    start,end = s.timers.bounds(window,now_ms())
                    focus = next((r[2] for r in s.timers.entries if len(r)>2 and str(r[0])==window),"")
                result = activity(s.index,start,end)
                result["focus"] = focus
                if version != s.index.status["version"]:
                    return self.send(dict(changed=True))
                return self.send(gzip.compress(encode(result),compresslevel=2),zipped=True)
            elif url.path == "/api/events":
                q = parse_qs(url.query, max_num_fields=10)
                page = min(1000000,max(0,int(q.get("page",["0"])[0])))
                hour = int(q["hour"][0]) if "hour" in q else None
                bounds = (int(q["lo"][0]),int(q["hi"][0])) if "lo" in q or "hi" in q else None
                return self.send(detail(s.index, int(q["id"][0]), q["from"][0],
                                        q["until"][0],q.get("model",[""])[0],page,q.get("all")==["1"],
                                        hour,q.get("order",[None])[0],bounds))
            self.send({},404)
        except (ConnectionError, TimeoutError):
            pass
        except (KeyError,ValueError,TypeError,OverflowError,AttributeError):
            self.send({"error":"参数无效，请检查日期和数值。"},400)
        except Exception:
            if sys.stderr:
                traceback.print_exc()
            self.send({"error":"读取或写入本机数据失败，请检查文件权限和剩余空间。"},500)


def run():
    parser = argparse.ArgumentParser()
    parser.add_argument("--headless",action="store_true")
    args = parser.parse_args()
    data, root = data_dir(), home()
    db = database(root, data)
    lock = (db.with_suffix(".lock")).open("a+b")
    endpoint = db.with_suffix(".url")
    if os.name == "nt":
        import msvcrt
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
        except OSError:
            for _ in range(20):
                if endpoint.is_file():
                    url = endpoint.read_text("ascii").strip()
                    if re.fullmatch(r"http://127\.0\.0\.1:\d{1,5}/#[\w-]{43}",url):
                        if not args.headless:
                            launch(url)
                        elif sys.stdout:
                            print(url, flush=True)
                        return
                time.sleep(.1)
            raise RuntimeError("已有实例正在启动，请稍后重试。")
    try:
        with Dashboard(root,data,30 if args.headless else 180,headless=args.headless) as server:
            endpoint.write_text(server.url,encoding="ascii")
            server.sync()
            if not args.headless:
                launch(server.url)
            elif sys.stdout:
                print(server.url,flush=True)
            server.serve_forever(poll_interval=1)
    finally:
        endpoint.unlink(missing_ok=True)
        lock.close()


if __name__ == "__main__":
    try:
        run()
    except Exception as exc:
        if sys.stderr:
            raise
        import ctypes
        ctypes.windll.user32.MessageBoxW(0, "无法启动用量面板。\n"+str(exc), "Codex Meter", 16)
        sys.exit(1)
