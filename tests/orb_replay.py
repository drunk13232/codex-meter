"""Replay a week of log appends on a simulated clock, including a year change."""
from collections import deque
from contextlib import contextmanager
from datetime import datetime, timedelta
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from threading import Event
from types import SimpleNamespace
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"meter"))
from indexer import Index
from orb import OrbHost


@contextmanager
def native_reader(build, data):
    """Optionally replay the exact pipe payloads in one hidden native form."""
    if "--native" not in sys.argv:
        yield None
        return
    with subprocess.Popen([str(build/"OrbTests.exe"),"--replay-test"],stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE,stderr=subprocess.STDOUT,
                          creationflags=subprocess.CREATE_NO_WINDOW,
                          env=dict(os.environ,METER_DATA=str(data))) as proc:
        try:
            yield proc.stdin
            output,_=proc.communicate(timeout=30)
            print(output.decode(errors="replace").strip())
            assert proc.returncode==0 and b"PASS" in output
        finally:
            if proc.poll() is None:
                proc.kill()
                proc.wait(timeout=5)


def main():
    build=(ROOT/"build").resolve()
    build.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=build,prefix="week-replay-") as tmp:
        data=Path(tmp)
        home=data/"example"
        log=home/"sessions"/"growing.jsonl"
        log.parent.mkdir(parents=True)
        index=Index(home,data)
        first=datetime(2026,12,28,12,0)
        periods=7*24*12
        split=2*24*12
        original=int(first.timestamp()*1000)
        second=int((first+timedelta(minutes=5*split)).timestamp()*1000)
        entries=((original,0),)
        service=SimpleNamespace(index=index,prefs=dict(refresh=30,unit="compact"),sync_queued=False,
                                timer_state=lambda:(entries,False))
        host=OrbHost(service,None,headless=True)
        # Inspect the running task, then an old task for one day while the
        # new one grows, then compare them across New Year. Close on day 7.
        commands={0:b"init",1:b"inspect:0",split:("inspect:"+str(original)).encode(),
                  split+288:f"compare:{second}:{original}".encode(),
                  periods-576:b"inspect:0",periods-288:b"inspect:close"}
        totals=[]
        usage=deque(maxlen=60)
        today=month=frames=0
        stamp=None

        def ticks(writer):
            nonlocal today,month,stamp,entries
            previous=first
            for i in range(periods):
                at=first+timedelta(minutes=i*5)
                if at.date()!=previous.date():
                    today=0
                if at.month!=previous.month:
                    month=0
                previous=at
                stamp=int(at.timestamp()*1000)+1000
                total=100+i%317
                totals.append(total)
                if i==split:
                    entries=((second,0),(original,second))
                usage.append(total)
                today+=total
                month+=total
                event=dict(type="token_usage_record",timestamp=at.astimezone().isoformat(),
                           payload=dict(response_id="r"+str(i),usage=dict(input_tokens=total-10,
                                        cached_input_tokens=20,output_tokens=10,total_tokens=total)))
                writer.write((json.dumps(event,sort_keys=i%3==0)+"\n").encode())
                assert index.start(background=False)
                assert not index.status["error"] and index.status["changed"]==1
                index.status["updated"]=stamp
                yield commands.get(i,b"tick")

        class Receiver(io.BytesIO):
            def write(self, raw):
                nonlocal frames
                frame=json.loads(raw)
                assert not frame["failed"] and frame["today"]==today and frame["month"]==month
                expected=list(usage)
                for window,span in zip(frame["windows"],(1,3,12,60,1),strict=True):
                    assert sum(window["bars"])==sum(expected[-span:])
                    n=min(len(expected),span)
                    assert sum(window["netBars"])==sum(expected[-span:])-20*n
                    assert sum(window["outputBars"])==10*n
                    assert sum(window["counts"])==n
                assert [r["total"] for r in frame["latest"]]==expected[-5:][::-1]
                live=totals[split:] if frames>=split else totals
                assert frame["meterTotal"]==sum(live)
                assert frame.get("meterChange")== (live[-1] if len(live)>1 else None)
                if split+288<=frames<periods-576:
                    base=frame["meterBase"]
                    assert base["start"]==original and base["end"]==second
                    assert base["total"]==sum(totals[:split]) and base["count"]==split
                    assert frame["meterSameScope"]
                else:
                    assert "meterBase" not in frame
                if 1<=frames<periods-288:
                    history=split<=frames<split+288
                    task=totals[:split] if history else live
                    n=len(task)
                    detail=frame["meterDetail"]
                    assert detail["start"]==(original if history or frames<split else second)
                    assert detail["end"]==(second if history else 0)
                    assert detail["total"]==sum(task) and detail["count"]==n
                    assert detail["fresh"]==sum(task)-30*n and detail["cached"]==20*n
                    assert detail["output"]==10*n and detail["peak"]==max(task)
                else:
                    assert "meterDetail" not in frame and "meterStarts" not in frame
                if native is not None:
                    native.write(raw)
                    native.flush()
                frames+=1
                if frames%288==0:
                    print(f"Day {frames//288} of 7: {frames} simulated frames",flush=True)
                return len(raw)

        with native_reader(build,data) as native, log.open("ab",buffering=0) as writer, \
             patch("orb.now_ms",side_effect=lambda:stamp):
            # Use the regular pipe handler. Collect no actual log or account data.
            class Commands(io.BytesIO):
                def __iter__(self):
                    return ticks(writer)
            child=host.child=SimpleNamespace(stdout=Commands(),stdin=Receiver())
            host._serve(child,"f"*32,Event(),{})
        assert frames==periods
        print("PASS - 2016 simulated frames, calendar resets, live task deltas, comparison, history, five rolling windows, three measures and last five responses")


if __name__=="__main__":
    main()
