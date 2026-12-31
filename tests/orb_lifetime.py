"""Windows integration test for a bundled orb with no browser clients."""
from datetime import datetime
from contextlib import closing
import gzip
import json
import os
from pathlib import Path
import re
import secrets
import sqlite3
import subprocess
import sys
import tempfile
import time
from urllib.request import Request, build_opener, ProxyHandler


def soak(data, current, api, instance):
    """Ten wall-clock minutes without HTTP traffic. Read the index independently."""
    # Start at a daily total large enough to mask all 100 updates at 2.25B.
    base=2_250_000_000
    prior=dict(type="token_usage_record",timestamp=datetime.now().astimezone().isoformat(),
               payload=dict(response_id="large",model="demo",usage=dict(input_tokens=base)))
    current.with_name("large.jsonl").write_bytes((json.dumps(prior)+"\n").encode())
    api("sync",full=False)
    until=time.monotonic()+10
    while True:
        state=api("status")
        if not state["busy"] and not state["queued"]:
            break
        assert time.monotonic()<until
        time.sleep(.05)
    assert sum(r[7] for r in api("data")["rows"])==base+260
    api("settings",**dict(api("status")["prefs"],refresh=5))
    started=api("timer",action="start",running=0)["record"][0]
    db=next(data.glob("*.sqlite3"))
    begin=time.monotonic()
    delays=[]
    print("Soak started: open writer, 5 s auto refresh, hidden native orb, no dashboard requests",flush=True)
    with current.open("ab",buffering=0) as writer, closing(sqlite3.connect(db.as_uri()+"?mode=ro",uri=True)) as reader:
        for i in range(1,101):
            time.sleep(max(0,begin+(i-1)*6-time.monotonic()))
            event=dict(type="token_usage_record",timestamp=datetime.now().astimezone().isoformat(),
                       payload=dict(response_id="steady-"+str(i),model="demo",thread_id="abc",
                                    usage=dict(input_tokens=100,output_tokens=20,total_tokens=120)))
            # Half of the writes put the type after the payload, outside the
            # old fixed-prefix filter. All writes arrive in two pieces.
            row=(json.dumps(event,sort_keys=i%2==0)+"\n").encode()
            if i%2==0:
                assert row.index(b'"token_usage_record"')>160
            writer.write(row[:60])
            time.sleep(.15)
            writer.write(row[60:])
            sent=time.monotonic()
            while True:
                seen=reader.execute("SELECT count(*),sum(total) FROM events").fetchone()
                delay=time.monotonic()-sent
                if seen==(3+i,base+260+120*i):
                    break
                assert delay<13 and seen==(2+i,base+260+120*(i-1)),(i,seen,delay)
                time.sleep(.2)
            delays.append(delay)
            if i%20==0:
                print(f"  {i}/100 updates, elapsed {time.monotonic()-begin:.1f}s, max delay {max(delays):.2f}s",flush=True)
        time.sleep(max(0,begin+600-time.monotonic()))
        state=api("status")
        assert state["orb"]["active"] and state["instance"]==instance
        assert not state["error"] and not state["failed"] and state["timers"][0]==[started,0]
        assert sum(r[7] for r in api("data")["rows"])==base+12260
        live=api("live?window="+str(started)+"&version="+str(state["version"]))
        assert sum(r[7] for r in live["rows"])==12000
    print(f"PASS - {time.monotonic()-begin:.1f}s, 100 appends, 12000 new tokens, max delay {max(delays):.2f}s",flush=True)


def main():
    root = Path(__file__).resolve().parents[1]
    exe = (root / os.environ.get("METER_TEST_EXE", "Codex Meter.exe")).resolve()
    build = (root / "build").resolve()
    assert build.parent == root
    build.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="orb-check-",dir=build) as tmp:
        data = Path(tmp)
        assert data.resolve().parent == build
        home = data / "demo"
        logs = home / "sessions"
        logs.mkdir(parents=True)
        current=logs/"abc.jsonl"
        current.write_bytes(b"{}\n")
        (data/"settings.json").write_text('{"refresh":5}', encoding="ascii")
        dock = dict(metric=6,chart=3,compact=True,shape=0,edge=1,opacity=1,remaining=True,x=900,y=100)
        (data/"orb.json").write_text(json.dumps(dock), encoding="ascii")
        child = subprocess.Popen([str(exe), "--headless"], cwd=root,
            env=dict(os.environ, METER_DATA=tmp, CODEX_HOME=str(home)),
            creationflags=subprocess.CREATE_NO_WINDOW)
        for _ in range(200):
            marker = next(data.glob("*.url"), None)
            if marker and marker.stat().st_size:
                break
            assert child.poll() is None, "launcher exited"
            time.sleep(.1)
        assert marker
        link = marker.read_text("ascii")
        assert re.fullmatch(r"http://127\.0\.0\.1:\d{1,5}/#[\w-]{43}",link)
        address, key = link.split("#")
        http = build_opener(ProxyHandler({}))

        def api(route, **body):
            req = Request(address+"api/"+route, data=json.dumps(body).encode() if body else None,
                          headers={"X-Meter":key})
            with http.open(req, timeout=15) as response:
                if response.getheader("Content-Encoding")=="gzip":
                    return json.loads(gzip.decompress(response.read()))
                return json.load(response)

        try:
            assert not api("data")["rows"]
            started=api("timer",action="start",running=0)["record"][0]
            orb = api("orb",action="open",marker=secrets.token_hex(16))
            assert orb["active"] and not orb["minimized"]
            original=api("status")
            assert marker.with_suffix(".version").read_text("ascii")=="1.18.0"
            instance=original["instance"]
            seen={instance}
            for _ in range(2):
                assert api("restart",instance=instance)==dict(restarting=True,instance=instance)
                until=time.monotonic()+15
                while time.monotonic()<until:
                    time.sleep(.12)
                    state=api("status")
                    if state["instance"]!=instance and not state["busy"]:
                        break
                instance=state["instance"]
                assert instance not in seen and not state["restarting"] and not state["restartError"]
                seen.add(instance)
                assert state["timers"][0]==[started,0] and state["prefs"]==original["prefs"]
                assert state["orb"]["active"] and marker.read_text("ascii")==link
                assert list(data.glob("*.url"))==[marker] and child.poll() is None
            # A second EXE must still find the original lock and leave the new worker alone.
            second=subprocess.run([str(exe),"--headless"],cwd=root,timeout=12,
                env=dict(os.environ,METER_DATA=tmp,CODEX_HOME=str(home)),
                creationflags=subprocess.CREATE_NO_WINDOW)
            assert second.returncode==0 and api("status")["instance"]==instance
            print("PASS - two service restarts, same endpoint, saved prefs, live timer, restored orb and single instance",flush=True)
            print("Hidden orb active with saved five-hour chart strip, no dashboard requests for 35 seconds",flush=True)
            time.sleep(3)
            amount = dict(input_tokens=120,cached_input_tokens=45,output_tokens=10,total_tokens=130)
            row = dict(type="token_usage_record",timestamp=datetime.now().astimezone().isoformat(),
                       payload=dict(response_id="r1",model="demo",thread_id="abc",
                                    usage=amount,thread_token_usage=amount))
            # Keep a single logging handle open through both kinds of refresh.
            with current.open("ab",buffering=0) as writer:
                writer.write((json.dumps(row)+"\n").encode())
                time.sleep(32)  # The headless server normally stops after 30 seconds.
                assert child.poll() is None and api("status")["orb"]["active"]
                assert sum(r[7] for r in api("data")["rows"])==130
                api("settings",**dict(original["prefs"],refresh=0))
                row["payload"]["response_id"]="r2"
                row["payload"]["thread_token_usage"]=dict(total_tokens=260)
                row["timestamp"]=datetime.now().astimezone().isoformat()
                writer.write((json.dumps(row)+"\n").encode())
                for _ in range(2):
                    api("sync",full=False)
                    until=time.monotonic()+10
                    while time.monotonic()<until:
                        check=api("status")
                        if not check["busy"] and not check["queued"]:
                            break
                        time.sleep(.05)
                    assert not check["busy"] and not check["queued"]
                    assert check["instance"]==instance and check["orb"]["active"]
                    assert sum(r[7] for r in api("data")["rows"])==260
                assert check["changed"]==0
            assert api("status")["timers"][0]==[started,0]
            stopped=api("timer",action="stop",running=started)["record"]
            assert stopped[0]==started and stopped[1]>started
            time.sleep(2.5)
            assert api("status")["orb"]["active"]
            assert api("status")["timers"][0]==stopped
            # Replace the last response in place, preserving both length and
            # modification time, then force a normal manual (non-rebuild) scan.
            old=current.stat()
            raw=current.read_bytes()
            corrected=raw.rsplit(b"\n",2)[0]+b"\n"
            row["payload"]["usage"]=dict(input_tokens=130,cached_input_tokens=45,output_tokens=10,total_tokens=140)
            row["payload"]["thread_token_usage"]=dict(total_tokens=270)
            corrected+=(json.dumps(row)+"\n").encode()
            assert len(corrected)==len(raw)
            for content,expected in [(corrected,270),(raw,260)]:
                current.write_bytes(content)
                os.utime(current,ns=(old.st_atime_ns,old.st_mtime_ns))
                api("sync",full=False)
                until=time.monotonic()+10
                while time.monotonic()<until:
                    check=api("status")
                    if not check["busy"] and not check["queued"]:
                        break
                    time.sleep(.05)
                assert check["changed"]==1 and not check["busy"] and not check["queued"]
                assert check["instance"]==instance and sum(r[7] for r in api("data")["rows"])==expected
            print("PASS - same size, same mtime, manual scan corrected 260 -> 270 -> 260",flush=True)
            print("PASS - orb kept service alive, open writer automatic 130 then manual 260 twice, same service",flush=True)
            if "--soak" in sys.argv:
                soak(data,current,api,instance)
        finally:
            if child.poll() is None:
                api("orb",action="close")
                assert not api("status")["orb"]["active"]
                assert child.wait(timeout=48)==0
        assert not marker.exists() and not marker.with_suffix(".version").exists()
        assert json.loads((data/"orb.json").read_text("utf-8"))==dock
        print("PASS - closed orb, clean idle exit and endpoint removal")


if __name__ == "__main__":
    main()
