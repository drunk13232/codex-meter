"""Windows integration test for a bundled orb with no browser clients."""
from datetime import datetime
import gzip
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import time
from urllib.request import Request, build_opener, ProxyHandler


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
        (data/"settings.json").write_text('{"refresh":5}', encoding="ascii")
        dock = dict(metric=4,chart=3,shape=0,edge=1,opacity=1,remaining=True,x=900,y=100)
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
            (logs/"abc.jsonl").write_text(json.dumps(row)+"\n",encoding="ascii")
            time.sleep(32)  # The headless server normally stops after 30 seconds.
            assert child.poll() is None and api("status")["orb"]["active"]
            assert sum(r[7] for r in api("data")["rows"])==130
            assert api("status")["timers"][0]==[started,0]
            stopped=api("timer",action="stop",running=started)["record"]
            assert stopped[0]==started and stopped[1]>started
            time.sleep(2.5)
            assert api("status")["orb"]["active"]
            assert api("status")["timers"][0]==stopped
            print("PASS - orb kept service alive and picked up 130 new tokens",flush=True)
        finally:
            if child.poll() is None:
                api("orb",action="close")
                assert not api("status")["orb"]["active"]
                assert child.wait(timeout=48)==0
        assert not marker.exists()
        assert json.loads((data/"orb.json").read_text("utf-8"))==dock
        print("PASS - closed orb, clean idle exit and endpoint removal")


if __name__ == "__main__":
    main()
