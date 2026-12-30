"""Connect an isolated Windows card to the real dashboard pipe and timer files."""
from datetime import datetime
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT/"meter"))
from activity import Measurements, activity
from server import Dashboard


def open_writer_refresh(build, data):
    home=data/"live"
    log=home/"sessions"/"active.jsonl"
    log.parent.mkdir(parents=True)
    log.write_bytes(b"{}\n")
    at=datetime.now().astimezone().replace(hour=12,minute=0,second=0,microsecond=0)
    with Dashboard(home,data,headless=True) as app, patch("orb.now_ms",return_value=int(at.timestamp()*1000)+1):
        app.prefs["refresh"]=0
        app.index.start(background=False)
        with log.open("ab",buffering=0) as writer:
            for i in range(4):
                event=dict(type="token_usage_record",timestamp=at.isoformat(),
                           payload=dict(response_id="response-"+str(i),usage=dict(input_tokens=100,output_tokens=20)))
                writer.write((json.dumps(event)+"\n").encode())
            child=app.orb.child=subprocess.Popen([str(build/"OrbTests.exe"),"--refresh-test"],
                creationflags=subprocess.CREATE_NO_WINDOW,env=dict(os.environ,METER_DATA=str(data)),
                stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
            worker=threading.Thread(target=app.orb._serve,args=(child,"f"*32,threading.Event(),{}),daemon=True)
            worker.start()
            try:
                injected=False
                until=time.monotonic()+12
                while child.poll() is None and time.monotonic()<until:
                    if app.sync_queued and not injected:
                        # Simulate a transient worker allocation failure on the
                        # first native refresh. The next click must still work.
                        with patch("indexer.threading.Thread.start",side_effect=RuntimeError("no worker")):
                            app.service_actions()
                        injected=True
                        assert app.index.status["startFailed"] and not app.index.lock.locked()
                    else:
                        app.service_actions()
                    time.sleep(.05)
                assert child.wait(timeout=1)==0,child.stderr.read().decode(errors="replace")
                assert injected and not app.index.status["startFailed"]
                assert app.index.status["changed"]==1 and not app.restarting.is_set()
            finally:
                app.orb.close()
                worker.join(timeout=5)
                child.stderr.close()
            assert not worker.is_alive()
        print("PASS - compact refresh -> failed worker -> retry on same service -> 480 in both native metrics")


def main():
    build = (ROOT/"build").resolve()
    assert build.parent == ROOT and (build/"OrbTests.exe").is_file()
    with tempfile.TemporaryDirectory(dir=build,prefix="orb-bridge-") as tmp:
        data=Path(tmp)
        assert data.resolve().parent == build
        open_writer_refresh(build,data/"manual")
        home=data/"example"
        logs=home/"sessions"
        logs.mkdir(parents=True)
        at=int(time.time()*1000)-5000
        with (logs/"test.jsonl").open("w",encoding="utf-8") as stream:
            for offset,tokens in [(-1,999),(0,100),(500,30),(15000,200)]:
                amount=dict(input_tokens=tokens,cached_input_tokens=0,output_tokens=0,total_tokens=tokens)
                event=dict(type="token_usage_record",
                           timestamp=datetime.fromtimestamp((at+offset)/1000).astimezone().isoformat(),
                           payload=dict(response_id=str(offset),model="example",usage=amount))
                stream.write(json.dumps(event)+"\n")
        with Dashboard(home,data,headless=True) as app:
            app.index.start(background=False)
            assert not app.index.status["error"]
            app.prefs["refresh"]=0
            app.prefs["budget"]=12500000000
            child=subprocess.Popen([str(build/"OrbTests.exe"),"--pipe-test"],
                creationflags=subprocess.CREATE_NO_WINDOW,env=dict(os.environ,METER_DATA=tmp),
                stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
            app.orb.child=child
            result={}
            worker=threading.Thread(target=app.orb._serve,
                args=(child,"f"*32,threading.Event(),result),daemon=True)
            with patch("server.now_ms",side_effect=[at,at+2000]), patch("orb.now_ms",return_value=at+2500):
                worker.start()
                try:
                    code=child.wait(timeout=15)
                    assert code==0,child.stderr.read().decode(errors="replace")
                finally:
                    app.orb.close()
                    worker.join(timeout=5)
                    child.stderr.close()
            assert not worker.is_alive() and result==dict(minimized=False)
            assert app.restarting.is_set(), "the native restart command should reach the service"
            until=time.monotonic()+10
            while app.index.status["busy"] and time.monotonic()<until:
                time.sleep(.05)
            assert not app.index.status["busy"] and not app.index.status["error"]
            expected=[[at,at+2000]]
            assert app.timers.entries==Measurements(app.index.db).entries==expected
            assert sum(r[7] for r in activity(app.index,at,at+2000)["rows"])==130
            print("PASS - native restart menu -> service, saved timer -> live usage: 130 tokens, one start, one stop")


if __name__=="__main__":
    main()
