"""Replay a week of log appends on a simulated clock, including a year change."""
from collections import deque
from datetime import datetime, timedelta
import io
import json
from pathlib import Path
import sys
import tempfile
from threading import Event
from types import SimpleNamespace
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"meter"))
from indexer import Index
from orb import OrbHost


def main():
    build=(ROOT/"build").resolve()
    build.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=build,prefix="week-replay-") as tmp:
        data=Path(tmp)
        home=data/"example"
        log=home/"sessions"/"growing.jsonl"
        log.parent.mkdir(parents=True)
        index=Index(home,data)
        service=SimpleNamespace(index=index,prefs=dict(refresh=30,unit="compact"),sync_queued=False,
                                timer_state=lambda:((),False))
        host=OrbHost(service,None,headless=True)
        first=datetime(2026,12,28,12,0)
        periods=7*24*12
        usage=deque(maxlen=60)
        today=month=frames=0
        stamp=None

        def ticks(writer):
            nonlocal today,month,stamp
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
                usage.append(total)
                today+=total
                month+=total
                event=dict(type="token_usage_record",timestamp=at.astimezone().isoformat(),
                           payload=dict(response_id="r"+str(i),usage=dict(input_tokens=total-10,
                                        cached_input_tokens=20,output_tokens=10,total_tokens=total)))
                writer.write((json.dumps(event)+"\n").encode())
                assert index.start(background=False)
                assert not index.status["error"] and index.status["changed"]==1
                yield b"tick" if i else b"init"

        class Receiver(io.BytesIO):
            def write(self, raw):
                nonlocal frames
                frame=json.loads(raw)
                assert not frame["failed"] and frame["today"]==today and frame["month"]==month
                expected=list(usage)
                for window,span in zip(frame["windows"],(1,3,12,60),strict=True):
                    assert sum(window["bars"])==sum(expected[-span:])
                assert [r["total"] for r in frame["latest"]]==expected[-5:][::-1]
                frames+=1
                if frames%288==0:
                    print(f"Day {frames//288} of 7: {frames} simulated frames",flush=True)
                return len(raw)

        with log.open("ab",buffering=0) as writer, patch("orb.now_ms",side_effect=lambda:stamp):
            # Use the regular pipe handler. Collect no actual log or account data.
            class Commands(io.BytesIO):
                def __iter__(self):
                    return ticks(writer)
            child=host.child=SimpleNamespace(stdout=Commands(),stdin=Receiver())
            host._serve(child,"f"*32,Event(),{})
        assert frames==periods
        print("PASS - 2016 simulated frames, calendar resets, all four rolling windows and last five responses")


if __name__=="__main__":
    main()
