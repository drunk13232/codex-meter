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
import select
import socket
import subprocess
import threading
import time
import traceback
import webbrowser
from urllib.parse import urlsplit, parse_qs

from indexer import home, data_dir, Index, database
from report import overview, detail, load_prefs, store_prefs, report_edges, REFRESH_INTERVALS
from activity import Measurements, activity, now_ms
from ranking import Ranking
from orb import OrbHost

APP_VERSION = "1.19.0"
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

    def __init__(self, root, data, idle=180, headless=False, *, listener=None, secret=None):
        self.data = data
        self.prefs = load_prefs(data)
        self.index = Index(root, data)
        self.ranking = Ranking(self.index)
        self.orb = OrbHost(self, launch, headless)
        self.timers = Measurements(self.index.db)
        self.timer_lock = threading.Lock()
        self.sync_queued = False
        self.reread_queued = False
        self.secret = secret or secrets.token_urlsafe(32)
        self.instance = secrets.token_hex(16)
        self.restarting = threading.Event()
        self.stopping = False
        self.restart_error = ""
        self.writes = threading.RLock()
        self.lock = threading.Lock()
        self.last_client = self.last_sync = self.last_loop = time.monotonic()
        # Leave connections available for ordinary requests even with multiple tabs.
        self.panel_slots = threading.BoundedSemaphore(3)
        self.idle = idle
        self.cached = (None,None)
        if listener is None:
            super().__init__(("127.0.0.1",0), Handler)
        else:
            super().__init__(listener.getsockname(), Handler, bind_and_activate=False)
            self.socket.close()
            self.socket = listener
            self.server_name, self.server_port = self.server_address
        self.host = "127.0.0.1:%d" % self.server_port
        self.url = "http://"+self.host+"/#"+self.secret

    def queue_sync(self, *, reread=False):
        with self.writes:
            if reread and self.index.status.get("rereading"):
                return
            self.sync_queued = True
            self.reread_queued |= reread

    def update_prefs(self, changes):
        # A theme change in a background panel must not undo an interval
        # selected in the orb since that panel's last poll (and vice versa).
        if not isinstance(changes, dict):
            raise ValueError("设置格式不正确")
        with self.writes, self.lock:
            self.prefs = store_prefs(self.data, {**self.prefs, **changes})
            return self.prefs

    def set_interval(self, previous, seconds):
        with self.writes:
            if (self.restarting.is_set() or previous!=self.prefs["refresh"] or
                    seconds not in REFRESH_INTERVALS):
                return "changed"
            if seconds!=previous:
                try:
                    self.update_prefs(dict(refresh=seconds))
                except (OSError, ValueError):
                    return "write"
                if seconds:
                    self.queue_sync()
            return "ok"

    def sync(self, full=False):
        with self.writes:
            if self.restarting.is_set():
                return False
            # Merge any number of clicks during a scan into a single follow-up.
            # Rebuilds are explicit and never deferred.
            started = self.index.start(full, reread=self.reread_queued)
            if started is False:
                if not full:
                    self.sync_queued = True
                return False
            self.sync_queued = False
            self.reread_queued = False
            self.last_sync = time.monotonic()
            return started

    def request_restart(self, instance):
        # A delayed click from a second window must not restart the successor.
        with self.writes:
            if instance != self.instance:
                return False
            self.restarting.set()
            return True

    def timer_state(self):
        with self.timer_lock:
            # Keep each time range and its optional binding together while a
            # dashboard may be starting, stopping or re-binding a measurement.
            return tuple(map(tuple,self.timers.entries)), bool(self.timers.issue)

    def measure(self, action, running, ref="", start=None, prior=None):
        """Both interfaces use the same history, stale-write check and final scan."""
        with self.writes, self.timer_lock:
            if self.restarting.is_set():
                raise ValueError("正在重启，请稍后重试。")
            record = self.timers.change(action, running, now_ms(), ref, start, prior)
            entries = self.timers.entries
        if action == "stop":
            self.sync()
        return dict(record=record, timers=entries)

    def service_actions(self):
        now = time.monotonic()
        if self.stopping:
            return
        # A pause of the service loop (for example suspend) isn't proof that
        # the last client closed. Allow a normal idle interval after resume.
        gap, self.last_loop = now-self.last_loop, now
        if self.orb.active() or (self.idle and gap>self.idle/2):
            self.last_client = now
        if self.restarting.is_set() or (self.idle and now-self.last_client > self.idle):
            self.stopping = True
            self.index.cancel.set()
            threading.Thread(target=self.shutdown,daemon=True).start()
            return
        interval = self.prefs["refresh"]
        if (self.sync_queued or interval and now-self.last_sync>=interval) and not self.index.status["busy"]:
            self.sync()

    def server_close(self):
        self.index.cancel.set()
        self.orb.close()
        # Wait for the index writer's finally block to close its SQLite connection.
        with self.index.lock:
            pass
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

    def watch_panel(self):
        """Keep a live page attached while its JavaScript timers are suspended."""
        s = self.server
        if not s.panel_slots.acquire(False):
            return self.send(b"",204)
        try:
            self.send_response(200)
            self.send_header("Content-Type","application/octet-stream")
            self.send_header("Cache-Control","no-store")
            self.send_header("Cross-Origin-Resource-Policy","same-origin")
            self.send_header("X-Content-Type-Options","nosniff")
            self.send_header("Connection","close")
            self.end_headers()
            self.close_connection = True
            # The authenticated stream carries no usage or instance data. EOF
            # on this one-way connection means navigation, exit or abort.
            interval = min(10,s.idle/3) if s.idle else 10
            while not s.stopping and not s.restarting.is_set():
                self.wfile.write(b"\n")
                s.last_client = time.monotonic()
                # Wake immediately on handoff, letting the HTTP handler send
                # a clean EOF before the outgoing worker process disappears.
                if s.restarting.wait(interval) or select.select([self.connection],[],[],0)[0]:
                    break
        except OSError:
            pass
        finally:
            s.panel_slots.release()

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
                if url.path == "/api/restart":
                    if not isinstance(body, dict) or set(body) != {"instance"}:
                        return self.send({"error":"无效的重启请求。"},400)
                    if body["instance"] != s.instance:
                        return self.send({"error":"软件已重启，请刷新面板。"},409)
                    # Deliver the acknowledgement before asking the serving loop to exit.
                    self.send({"restarting":True,"instance":s.instance},202)
                    s.request_restart(body["instance"])
                    return
                if url.path == "/api/orb":
                    try:
                        with s.writes:
                            if s.restarting.is_set():
                                return self.send({"error":"正在重启，请稍后重试。"},409)
                            result = s.orb.change(body)
                        return self.send(result)
                    except RuntimeError as exc:
                        return self.send({"error": str(exc)},409)
                if url.path == "/api/ranking":
                    result = s.ranking.read(body)
                    return self.send(gzip.compress(encode(result),compresslevel=2),zipped=True)
                if url.path == "/api/settings":
                    with s.writes:
                        if s.restarting.is_set():
                            return self.send({"error":"正在重启，请稍后重试。"},409)
                        result = s.update_prefs(body)
                    return self.send(result)
                if url.path == "/api/sync":
                    full = body.get("full") is True
                    started = s.sync(full)
                    if started is None:
                        return self.send({"error":"无法启动日志检查，请稍后重试。"},503)
                    if not started and full:
                        return self.send({"error":"请等当前更新完成后再重建索引。"},409)
                    return self.send(dict(**s.index.status,queued=s.sync_queued))
                if url.path == "/api/timer":
                    try:
                        result = s.measure(body.get("action"),body.get("running"),body.get("ref",""),
                                           body.get("start"),body.get("prior"))
                    except ValueError as exc:
                        return self.send({"error":str(exc)},409)
                    return self.send(result)
            elif url.path == "/api/panel":
                return self.watch_panel()
            elif url.path == "/api/status":
                return self.send(dict(**s.index.status, prefs=s.prefs,timers=s.timers.entries,orb=s.orb.status(),
                                      instance=s.instance,restarting=s.restarting.is_set(),restartError=s.restart_error,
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


def serve_worker(root, data, headless):
    """One disposable service process. Bootstrap data only travels over a private pipe."""
    boot = json.load(sys.stdin.buffer)
    listener = (socket.fromshare(bytes.fromhex(boot["socket"])) if os.name == "nt"
                else socket.socket(fileno=boot["socket"]))
    with listener, Dashboard(root,data,30 if headless else 180,headless=headless,
                             listener=listener,secret=boot["secret"]) as server:
        server.sync()
        if boot["orb"] is not None:
            try:
                server.orb.resume(boot["orb"])
            except RuntimeError:
                server.restart_error = "悬浮球恢复失败，请在面板中重新开启。"
        print("panel" if server.restart_error else "ready",flush=True)
        server.serve_forever(poll_interval=.25)
        resume = server.orb.link if server.orb.active() else None
    if server.restarting.is_set():
        print(json.dumps({"orb":resume}),flush=True)


def supervise(endpoint, headless):
    # Keep the loopback socket and single-instance lock throughout the handoff.
    # Never rebind a recently freed port or send credentials on a command line.
    with socket.socket() as listener:
        listener.bind(("127.0.0.1",0))
        listener.listen(32)
        secret = secrets.token_urlsafe(32)
        url = "http://127.0.0.1:%d/#%s" % (listener.getsockname()[1],secret)
        cmd = [sys.executable,"-I","-B","-X","utf8",str(Path(__file__).resolve()),"--worker"]
        if headless:
            cmd.append("--headless")
        options = (dict(creationflags=subprocess.CREATE_NO_WINDOW) if os.name=="nt"
                   else dict(pass_fds=(listener.fileno(),)))
        first, orb, retried = True, None, False
        while True:
            with subprocess.Popen(cmd,stdin=subprocess.PIPE,stdout=subprocess.PIPE,**options) as child:
                shared = listener.share(child.pid).hex() if os.name=="nt" else listener.fileno()
                with child.stdin:
                    child.stdin.write(encode(dict(socket=shared,secret=secret,orb=orb)))
                ready = child.stdout.readline().strip()
                if ready not in (b"ready",b"panel"):
                    if not first and not retried:
                        retried = True
                        continue
                    raise RuntimeError("本地服务未能启动，请重新打开 Codex Meter。")
                if first:
                    endpoint.write_text(url,encoding="ascii")
                    if headless and sys.stdout:
                        print(url,flush=True)
                if not headless and (first or ready==b"panel"):
                    launch(url)
                first, retried = False, False
                restart = child.stdout.readline()
                if child.wait()!=0:
                    raise RuntimeError("本地服务异常退出，请重新打开 Codex Meter。")
                if not restart:
                    return
                orb = json.loads(restart)["orb"]


def confirm_switch():
    import ctypes
    return ctypes.windll.user32.MessageBoxW(0,
        "另一个版本的 Codex Meter 正在运行。要等它退出后启动 v"+APP_VERSION+" 吗？\n\n"
        "选“是”后，请关闭原来的面板和悬浮球。通常约 3 分钟后会自动打开新版，最多等待 10 分钟。\n"
        "选“否”继续打开正在运行的版本。", "Codex Meter · 切换版本", 0x24) == 6


def claim_instance(lock, endpoint, headless):
    import msvcrt
    waiting = False
    until = time.monotonic()+2
    while True:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(),msvcrt.LK_NBLCK,1)
            return True
        except OSError:
            pass
        try:
            url = endpoint.read_text("ascii").strip()
        except (OSError, UnicodeError):
            url = ""
        if re.fullmatch(r"http://127\.0\.0\.1:\d{1,5}/#[\w-]{43}",url):
            if headless:
                if sys.stdout:
                    print(url,flush=True)
                return False
            try:
                same = endpoint.with_suffix(".version").read_text("ascii")==APP_VERSION
            except (OSError, UnicodeError):
                same = False  # Versions before 1.15 have no version marker.
            if same or (not waiting and not confirm_switch()):
                launch(url)
                return False
            if not waiting:
                # Never terminate the other process or ping its idle timer.
                waiting = True
                until = time.monotonic()+600
        if time.monotonic()>=until:
            if waiting:
                raise RuntimeError("等待超时。请关闭原来的面板和悬浮球，稍后重新运行新版。")
            raise RuntimeError("已有实例正在启动，请稍后重试。")
        time.sleep(1 if waiting else .1)


def run():
    parser = argparse.ArgumentParser()
    parser.add_argument("--headless",action="store_true")
    parser.add_argument("--worker",action="store_true",help=argparse.SUPPRESS)
    args = parser.parse_args()
    data, root = data_dir(), home()
    if args.worker:
        return serve_worker(root,data,args.headless)
    db = database(root, data)
    lock = (db.with_suffix(".lock")).open("a+b")
    endpoint = db.with_suffix(".url")
    with lock:
        if os.name=="nt" and not claim_instance(lock,endpoint,args.headless):
            return
        version = endpoint.with_suffix(".version")
        try:
            version.write_text(APP_VERSION,encoding="ascii")
            supervise(endpoint,args.headless)
        finally:
            endpoint.unlink(missing_ok=True)
            version.unlink(missing_ok=True)


if __name__ == "__main__":
    try:
        run()
    except Exception as exc:
        if "--worker" in sys.argv or "--headless" in sys.argv:
            if sys.stderr:
                raise
            sys.exit(1)
        if sys.stderr:
            raise
        import ctypes
        ctypes.windll.user32.MessageBoxW(0, "无法启动用量面板。\n"+str(exc), "Codex Meter", 16)
        sys.exit(1)
