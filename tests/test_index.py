import json
import os
from pathlib import Path
import unittest
from unittest.mock import MagicMock, patch
from types import SimpleNamespace
from threading import Event
import tempfile
from datetime import datetime, timedelta
from compression import zstd
from contextlib import closing
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"meter"))
from indexer import Index, connect
from report import overview, detail, store_prefs, load_prefs, report_edges
from parse import BLOCK, scan_file, metadata_row
from activity import Measurements, activity
from ranking import Ranking, PAGE
from orb import snapshot, OrbHost, RecentUsage, measurement_detail, MeterProgress
from server import APP_VERSION, Dashboard, claim_instance

NOW = datetime.now().astimezone().replace(hour=12, minute=0, second=0, microsecond=0)


def line(t,p,sec=0,sorted_keys=False):
    return (json.dumps(dict(type=t,timestamp=(NOW+timedelta(seconds=sec)).isoformat(),payload=p),
                       sort_keys=sorted_keys, ensure_ascii=False)+"\n").encode()


def usage(inp,cache=0,out=0,reason=0):
    return dict(input_tokens=inp,cached_input_tokens=cache,output_tokens=out,
                reasoning_output_tokens=reason,total_tokens=inp+out)


def checkpoint(total,last=None,sec=1):
    return line("event_msg",dict(type="token_count",info=dict(total_token_usage=total,last_token_usage=last,
                model_context_window=200000),rate_limits=dict(primary=dict(used_percent=12,window_minutes=300))),sec)


def record(response,amount,counter,sec=1,model="test-model"):
    return line("token_usage_record",dict(response_id=response,model=model,usage=amount,
                                         thread_token_usage=counter,thread_id="abc"),sec)


class TestIndex(unittest.TestCase):
    @unittest.skipUnless(os.name=="nt","Windows instance lock")
    def test_upgrade_waits_for_lock_or_reopens_by_choice(self):
        endpoint=self.index.db.with_suffix(".url")
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            url=service.url
        endpoint.write_text(url,"ascii")
        with self.index.db.with_suffix(".lock").open("a+b") as lock, \
             patch("server.launch") as launch, patch("server.confirm_switch") as confirm, \
             patch("msvcrt.locking",side_effect=OSError) as acquire, patch("server.time.sleep") as sleep:
            confirm.return_value=False
            self.assertFalse(claim_instance(lock,endpoint,False))
            launch.assert_called_once_with(url)
            confirm.assert_called_once_with()
            endpoint.with_suffix(".version").write_text(APP_VERSION,"ascii")
            confirm.reset_mock()
            self.assertFalse(claim_instance(lock,endpoint,False))
            self.assertEqual(launch.call_count,2)
            confirm.assert_not_called()
            endpoint.with_suffix(".version").write_text("1.14.0","ascii")
            confirm.return_value=True
            acquire.side_effect=[OSError,OSError,None]
            self.assertTrue(claim_instance(lock,endpoint,False))
            self.assertEqual(sleep.call_count,2)
            self.assertEqual(launch.call_count,2)
            confirm.assert_called_once_with()
            acquire.side_effect=OSError
            with patch("server.time.monotonic",side_effect=[0,1,602]):
                with self.assertRaisesRegex(RuntimeError,"等待超时"):
                    claim_instance(lock,endpoint,False)
            self.assertEqual(endpoint.read_text("ascii"),url)

    def test_resume_after_long_pause_then_normal_idle_exit(self):
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.sync=MagicMock()
            wake=service.last_client+3600
            with patch.object(service,"shutdown"),patch("server.time.monotonic",return_value=wake) as clock:
                service.service_actions()
                self.assertFalse(service.stopping)
                service.sync.assert_called_once_with()
                service.prefs["refresh"]=0
                for second in range(1,182):
                    clock.return_value=wake+second
                    service.service_actions()
                self.assertTrue(service.stopping and service.index.cancel.is_set())

    def test_restart_through_orb_preserves_history_and_binding(self):
        with Dashboard(self.home,self.index.db.parent) as service:
            start=service.measure("start",0)["record"][0]
            self.assertFalse(service.request_restart("stale"))
            self.assertFalse(service.restarting.is_set())
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[b"init",b"linked:42:175:1",b"restart",b"restart"]
            result={}
            service.orb._serve(child,"a"*32,Event(),result)
            self.assertEqual(result,{"minimized":True})
            self.assertEqual(service.orb.link,"42:175:1")
            self.assertTrue(service.restarting.is_set())
            with self.assertRaises(ValueError):
                service.measure("stop",start)
            self.assertEqual(Measurements(self.index.db).entries,[[start,0]])
            with patch.object(service.index,"start") as scan:
                service.sync()
                scan.assert_not_called()
        with Dashboard(self.home,self.index.db.parent) as successor:
            child=successor.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[b"init",b"linked:42:175:1"]
            successor.orb._serve(child,"b"*32,Event(),{},resume=service.orb.link)
            frame=json.loads(child.stdin.write.call_args_list[0].args[0])
            self.assertEqual(frame["restoredLink"],"42:175:1")
            self.assertNotIn("marker",frame)
            self.assertNotIn("restoredLink",successor.orb.status())
            self.assertEqual(frame["meterStart"],start)
            self.assertNotEqual(service.instance,successor.instance)

    def test_orb_timer_commands_and_stale_stop(self):
        start=int(NOW.timestamp()*1000)
        self.f.write_bytes(self.meta+self.ctx+b"".join(
            record(str(i),usage(10),usage(10*(i+1)),sec)
            for i,sec in enumerate((-1,0,1,2))))
        self.scan()
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            self.assertEqual(service.index.db,self.index.db)
            service.sync=MagicMock()
            service.prefs["refresh"]=0
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[
                b"init",b"timer:start:0",b"timer:start:0",b"timer:stop:1",
                ("timer:stop:"+str(start)).encode(),b"timer:stop:1"]
            with patch("server.now_ms",side_effect=[start,start+1,start+2,start+2000,start+3000]), \
                 patch("orb.now_ms",return_value=start+3000):
                service.orb._serve(child,"a"*32,Event(),{})
            frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
            self.assertEqual([r.get("meterReply") for r in frames],[None,"ok","changed","changed","ok","changed"])
            self.assertEqual([r.get("meterTotal") for r in frames],[None,30,30,30,20,20])
            self.assertEqual(Measurements(self.index.db).entries,[[start,start+2000]])
            service.sync.assert_called_once_with()

    def test_orb_task_drilldown_obeys_boundaries_and_keeps_current_meter(self):
        ms=int(NOW.timestamp()*1000)
        self.f.write_bytes(self.meta+self.ctx+record("before",usage(999),None,-.001)+
                           record("left",usage(100,60,15,3),None,0)+
                           record("right",usage(20,7,5,2),None,1.999)+
                           record("live",usage(50,21,10,4),None,2))
        self.scan()
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.prefs["refresh"]=0
            service.timers.entries=[[ms+2000,0],[ms,ms+2000]]
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[
                b"init",b"inspect:0",("inspect:"+str(ms)).encode(),b"tick",
                b"inspect:0",b"inspect:17",b"inspect:close",b"tick"]
            with patch("orb.now_ms",return_value=ms+3000), \
                 patch("orb.measurement_detail",wraps=measurement_detail) as query:
                service.orb._serve(child,"a"*32,Event(),{})
            frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
            self.assertEqual(query.call_count,3)  # no history scan when closed or idle
            # Idle ticks are suppressed, explicit page selections get a reply.
            self.assertEqual([f["meterTotal"] for f in frames],[60]*6)
            for frame in frames[:1]+frames[-1:]:
                self.assertNotIn("meterDetail",frame)
                self.assertNotIn("meterStarts",frame)
            self.assertEqual(frames[1]["meterStarts"],[ms+2000,ms])
            self.assertEqual(frames[1]["meterDetail"]["total"],60)
            self.assertEqual(frames[2]["meterDetail"],dict(
                start=ms,end=ms+2000,focused=False,total=140,fresh=53,cached=67,
                output=20,reasoning=5,count=2,peak=115))
            self.assertEqual(frames[3]["meterDetail"],frames[1]["meterDetail"])
            self.assertEqual(frames[4]["meterDetail"],frames[1]["meterDetail"])
            self.assertEqual(service.timers.entries,[[ms+2000,0],[ms,ms+2000]])

    def test_orb_compare_pins_both_tasks_and_reuses_only_unchanged_series(self):
        ms=int(NOW.timestamp()*1000)
        a,b,c=ms,ms+2000,ms+4000
        self.f.write_bytes(self.meta+self.ctx+record("old",usage(100,30,5),None,0)+
                           record("current",usage(75,20,15),None,2))
        self.scan()
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.index=self.index
            service.timers.entries=[[b,0],[a,b]]
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            def commands():
                yield b"init"
                yield b"inspect:0"
                yield f"compare:{b}:{a}".encode()
                with self.f.open("ab") as stream:
                    stream.write(record("more",usage(33),None,3))
                    stream.write(record("other",usage(555),None,4))
                self.scan()
                yield b"tick"
                service.timers.entries=[[c,0],[b,c],[a,b]]
                yield b"tick"
                yield f"compare:{a}:{b}".encode()
                # Both page selection and fresh index revisions must work
                # without altering the active task or joining the two totals.
                service.timers.entries.pop()
                yield b"tick"
                yield f"compare:{b}:{b}".encode()
                yield f"compare:{b}:123".encode()
                yield b"inspect:close"
            child.stdout.__iter__.side_effect=commands
            with patch("orb.now_ms",return_value=ms+5000), \
                 patch.object(RecentUsage,"load",autospec=True,side_effect=RecentUsage.load) as load:
                service.orb._serve(child,"a"*32,Event(),{})
            frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
            self.assertEqual(len(frames),10)
            self.assertEqual(load.call_count,2)
            self.assertEqual([(f["meterDetail"]["total"],f["meterBase"]["total"],f["meterTotal"])
                              for f in frames[2:6]],[(90,105,90),(678,105,678),(123,105,555),(105,123,555)])
            self.assertTrue(all(f["meterSameScope"] for f in frames[2:6]))
            self.assertEqual(frames[4]["meterStarts"],[c,b,a])
            self.assertEqual(frames[4]["meterDetail"]["end"],c)
            for f in frames[:2]+frames[6:]:
                self.assertNotIn("meterBase",f)
                self.assertNotIn("meterSameScope",f)
            self.assertTrue(all(f["meterDetail"]["start"]==c for f in frames[6:9]))
            self.assertNotIn("meterDetail",frames[9])
            self.assertEqual(service.timers.entries,[[c,0],[b,c]])

    def test_orb_compare_uses_new_series_on_time_boundaries(self):
        ms=int(NOW.timestamp()*1000)
        self.f.write_bytes(self.meta+self.ctx+record("early",usage(70),None,0)+record("late",usage(80),None,3))
        self.scan()
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.timers.entries=[[ms+1000,0],[ms,ms+1000]]
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[
                b"init",b"inspect:0",f"compare:{ms+1000}:{ms}".encode(),b"tick",b"tick",b"tick"]
            moments=[ms+2000,ms+2500,ms+3000,ms+3001,ms+2999,ms+86400000]
            with patch("orb.now_ms",side_effect=moments), \
                 patch.object(RecentUsage,"load",autospec=True,side_effect=RecentUsage.load) as load:
                service.orb._serve(child,"a"*32,Event(),{})
            frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
            self.assertEqual(load.call_count,4)
            self.assertEqual([f["meterDetail"]["total"] for f in frames[2:]],[0,80,0,80])
            self.assertEqual([f["meterBase"]["total"] for f in frames[2:]],[70]*4)
            self.assertEqual([sum(f["windows"][0]["bars"]) for f in frames],[70,70,70,150,70,0])
            self.assertEqual(frames[-1]["today"],0)

    def test_live_meter_progress_never_crosses_scopes_or_partial_checks(self):
        progress=MeterProgress()
        first=(1,0,"a"*32)
        other=(1,0,"b"*32)
        def observed(at,total,scope=first,**flags):
            frame=dict(updated=at,meterTotal=total,busy=False,failed=False)
            frame.update(flags)
            progress.observe(scope,frame)
            return frame.get("meterChange")
        self.assertIsNone(observed(1,2250000000))
        self.assertIsNone(observed(2,2250000070,busy=True))
        self.assertEqual(observed(3,2250000120),120)
        self.assertEqual(observed(3,2250000120),120)
        self.assertIsNone(observed(4,2250000120))
        self.assertIsNone(observed(5,3200000000,other))
        self.assertIsNone(observed(6,None,other))
        self.assertIsNone(observed(7,3300000000,other))
        self.assertIsNone(observed(8,3500000000,other,failed=True))
        self.assertIsNone(observed(9,3600000000,other))
        self.assertIsNone(observed(10,5,other))
        self.assertEqual(observed(11,15,other),10)
        self.assertIsNone(observed(8,25,other))
        self.assertIsNone(observed(12,50,(1,12)))
        self.assertIsNone(observed(13,900,(12,0)))
        self.assertIsNone(observed(14,None,()))

    def test_orb_timer_failure_does_not_close_pipe(self):
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            child=service.orb.child=MagicMock()
            child.poll.return_value=0
            child.stdout.__iter__.return_value=[b"init",b"timer:start:0",b"refresh"]
            with patch("activity._save",side_effect=PermissionError("private directory")):
                service.orb._serve(child,"b"*32,Event(),{})
            frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
            self.assertEqual(frames[1]["meterReply"],"write")
            self.assertNotIn("private directory",str(frames))
            self.assertTrue(frames[2]["busy"])
            self.assertFalse(service.timers.entries)

    def test_orb_rolling_exact_edges_and_midnight(self):
        end = NOW.replace(hour=0, minute=2)
        ms = int(end.timestamp()*1000)
        entries = [(-3600001,7),(-3600000,12),(-3300000,16),(-300001,32),
                   (-300000,64),(-1,128),(-1,256),(0,512),(1,1024)]
        with closing(connect(self.index.db)) as db:
            for i,(delta,amount) in enumerate(entries):
                fid=1+i%3
                db.execute("INSERT INTO events VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                           (fid,i,ms+delta,"model",amount,0,0,0,amount,0,0))
                hour=int(datetime.fromtimestamp((ms+delta)/1000).strftime("%Y%m%d%H"))
                db.execute("INSERT INTO hours VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                           (fid,hour,str(i),amount,0,0,0,amount,0,1,amount,ms+delta,ms+delta))
            db.commit()
        history=RecentUsage(ms)
        snapshot(self.index,end.date(),history)
        self.assertEqual(history.windows(ms)[2]["bars"],[12,16]+[0]*8+[32,448])
        self.assertEqual(history.windows(ms+1)[2]["bars"][11],896)
        self.assertEqual(sum(history.windows(ms+3600002)[2]["bars"]),0)
        for delta in (0,1,2,60000,300000,300001,1800000,3600001):
            expected=activity(self.index,ms+delta-3600000,ms+delta)
            self.assertEqual(sum(history.windows(ms+delta)[2]["bars"]),sum(row[7] for row in expected["rows"]))

    def test_orb_trend_and_previous_interval_match_activity(self):
        end=NOW.replace(hour=0,minute=2)
        ms=int(end.timestamp()*1000)
        spans=((5,10),(15,15),(60,12),(300,15),(1,12))
        points={0,1,-1}
        for minutes,count in spans:
            width=minutes*60000
            for i in range(count+1):
                points.update([-width*i//count,-width*i//count-1])
            points.update([-2*width,-2*width-1])
        with closing(connect(self.index.db)) as db:
            for i,offset in enumerate(sorted(points)):
                fid=1+i%3
                amount=(i+1)*100000000
                db.execute("INSERT INTO events VALUES(?,?,?,?,?,?,?,?,?,?,?)",
                           (fid,i,ms+offset,"model",amount,0,0,0,amount,0,0))
                hour=int(datetime.fromtimestamp((ms+offset)/1000).strftime("%Y%m%d%H"))
                db.execute("INSERT INTO hours VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                           (fid,hour,str(i),amount,0,0,0,amount,0,1,amount,ms+offset,ms+offset))
            db.commit()
        recent=RecentUsage(ms)
        snapshot(self.index,end.date(),recent)
        def exact(start,stop):
            return sum(row[7] for row in activity(self.index,start,stop)["rows"])
        for t in (ms,ms+1,ms+300001,ms+36000001):
            frames=recent.windows(t)
            self.assertEqual(len(frames),len(spans))
            for frame,(minutes,count) in zip(frames,spans,strict=True):
                self.assertEqual(set(frame),{"minutes","bars","previous","netBars","netPrevious",
                                             "outputBars","outputPrevious","counts"})
                self.assertEqual(frame["minutes"],minutes)
                width=minutes*60000
                step=width//count
                expected=[exact(a,a+step) for a in range(t-width,t,step)]
                self.assertEqual(frame["bars"],expected)
                self.assertEqual(frame["previous"],exact(t-width*2,t-width))
                self.assertEqual(frame["netBars"],expected)
                self.assertEqual(frame["netPrevious"],frame["previous"])
                self.assertEqual(frame["outputBars"],[0]*count)
                self.assertEqual(frame["outputPrevious"],0)
                self.assertEqual(sum(frame["counts"]),sum(t-width<=ms+p<t for p in points))
            self.assertEqual(sum(frames[0]["bars"]),frames[2]["bars"][-1])
            self.assertEqual(sum(frames[1]["bars"]),sum(frames[2]["bars"][-3:]))

    def test_minute_trends_share_boundaries_with_latest_and_keep_earlier_period(self):
        self.f.write_bytes(self.meta+record("prior",usage(100,25,15),None,0)+
                           record("first",usage(60,60,0),None,60)+
                           record("recent",usage(130,30,45,12),None,115)+
                           record("tie",usage(20,40,5),None,115)+
                           record("future",usage(100),None,120))
        self.scan()
        now=int(NOW.timestamp()*1000)+120000
        recent=RecentUsage(now)
        snapshot(self.index,NOW.date(),recent)
        minute=recent.windows(now)[4]
        self.assertEqual(minute["bars"],[60]+[0]*10+[200])
        self.assertEqual(minute["counts"],[1]+[0]*10+[2])
        self.assertEqual(minute["netBars"],[0]*11+[150])
        self.assertEqual(minute["outputBars"],[0]*11+[50])
        self.assertEqual((minute["previous"],minute["netPrevious"],minute["outputPrevious"]),(115,90,15))
        self.assertEqual(sum(recent.windows(now+1)[4]["bars"]),300)
        self.assertEqual(sum(recent.windows(now+60001)[4]["counts"]),0)
        # A page selection on the same index may reuse all three series.
        copied=RecentUsage(now,inspected=(now-60000,now))
        snapshot(self.index,NOW.date(),copied,series=recent)
        self.assertEqual(copied.windows(now),recent.windows(now))
        self.assertIs(copied.net,recent.net)
        self.assertIs(copied.output,recent.output)

    def test_orb_expiry_while_idle_and_clock_rollback(self):
        self.f.write_bytes(self.meta+self.ctx+record("first",usage(100),usage(100),sec=0))
        self.scan()
        service=SimpleNamespace(index=self.index,prefs=dict(refresh=0,unit="compact"),sync_queued=False,timer_state=lambda:((),False))
        host=OrbHost(service,self.fail,headless=True)
        child=host.child=MagicMock()
        child.stdout.__iter__.return_value=[b"init",b"tick",b"tick",b"tick",b"tick"]
        t=int(NOW.timestamp()*1000)
        with patch("orb.now_ms",side_effect=[t+1,t+10,t+300001,t+3600001,t]), \
             patch("orb.snapshot",wraps=snapshot) as read:
            host._serve(child,"a"*32,Event(),{})
            self.assertEqual(read.call_count,2)
        frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
        self.assertEqual([r["windows"][2]["bars"][-1] for r in frames],[100,0,0,0])
        self.assertEqual([sum(r["windows"][2]["bars"]) for r in frames],[100,100,0,0])
        self.assertEqual([r["windows"][2]["previous"] for r in frames],[0,0,100,0])
        self.assertEqual([len(r["latest"]) for r in frames],[1,1,0,0])

    def test_orb_latest_five_ties_future_and_no_identifiers(self):
        # Equal timestamps keep file/sequence order. A record on the exact
        # upper cut becomes eligible without waiting for another log append.
        self.f.write_bytes(self.meta+self.ctx+b"".join(
            record("sensitive-"+str(i),usage(100+i,20,10),None,sec,model="private-model")
            for i,sec in enumerate([-3601,-3600,-125,-60,-2,-2,-1,0])))
        self.scan()
        t=int(NOW.timestamp()*1000)
        service=SimpleNamespace(index=self.index,prefs=dict(refresh=5,unit="compact"),sync_queued=False,timer_state=lambda:((),False))
        host=OrbHost(service,self.fail,headless=True)
        child=host.child=MagicMock()
        child.stdout.__iter__.return_value=[b"init",b"tick",b"tick",b"tick"]
        with patch("orb.now_ms",side_effect=[t,t+1,t+3600000,t+3600001]):
            host._serve(child,"a"*32,Event(),{})
        frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
        self.assertEqual([[r["total"] for r in frame["latest"]] for frame in frames],
                         [[116,115,114,113,112],[117,116,115,114,113],[117],[]])
        self.assertEqual(frames[1]["latest"][0],dict(at=t,total=117,fresh=87,cached=20,output=10))
        self.assertTrue(all(f["refreshSeconds"]==5 for f in frames))
        for private in ("private-model","sensitive-","Projects","abc","SECRET_BODY"):
            self.assertNotIn(private,str(frames))

    def test_orb_midnight_and_multi_day_gap(self):
        # Calendar totals roll at midnight. The recent list may span two days.
        midnight=NOW.replace(hour=0,minute=0,second=0,microsecond=0)
        t=int(midnight.timestamp()*1000)
        self.f.write_bytes(self.meta+self.ctx+record("late",usage(123),None,-43201))
        self.scan()
        service=SimpleNamespace(index=self.index,prefs=dict(refresh=30,unit="compact"),sync_queued=False,timer_state=lambda:((),False))
        host=OrbHost(service,self.fail,headless=True)
        child=host.child=MagicMock()
        def commands():
            yield b"init"
            yield b"tick"
            with self.f.open("ab",buffering=0) as writer:
                writer.write(record("morning",usage(456),None,-43198))
                self.scan()
                yield b"tick"
                yield b"tick"
        child.stdout.__iter__.side_effect=commands
        with patch("orb.now_ms",side_effect=[t-500,t+1,t+3000,t+7*86400000]):
            host._serve(child,"a"*32,Event(),{})
        frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
        self.assertEqual([f["today"] for f in frames],[123,0,456,0])
        self.assertEqual([[r["total"] for r in f["latest"]] for f in frames],[[123],[123],[456,123],[]])
        self.assertEqual([sum(f["windows"][0]["bars"]) for f in frames],[123,123,579,0])

    def test_orb_budget_changes_without_reindex(self):
        self.f.write_bytes(self.meta+self.ctx+record("first",usage(100,20),usage(100,20)))
        self.scan()
        service=SimpleNamespace(index=self.index,prefs=dict(refresh=0,unit="compact"),sync_queued=False,timer_state=lambda:((),False))
        host=OrbHost(service,self.fail,headless=True)
        child=host.child=MagicMock()
        def commands():
            yield b"init"
            for limit in (9*10**15,9*10**15,80,0):
                service.prefs["budget"]=limit
                yield b"tick"
        child.stdout.__iter__.side_effect=commands
        with patch("orb.now_ms",return_value=int(NOW.timestamp()*1000)+2500), \
             patch("orb.snapshot",wraps=snapshot) as read:
            host._serve(child,"a"*32,Event(),{})
            self.assertEqual(read.call_count,1)
        frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
        self.assertEqual([r["budget"] for r in frames],[0,9*10**15,80,0])
        self.assertTrue(all(r["month"]==100 and "prefs" not in r for r in frames))

    def test_orb_updates_without_dashboard_clients(self):
        self.f.write_bytes(self.meta+self.ctx+record("first",usage(100,20),usage(100,20)))
        self.scan()
        service=self.enterContext(Dashboard(self.home,self.index.db.parent,headless=True))
        service.index=self.index
        service.prefs["refresh"]=0
        host=OrbHost(service,self.fail,headless=True)
        child=host.child=MagicMock()
        def commands():
            yield b"init\n"
            yield b"ready\n"
            yield b"tick\n"  # unchanged, no repaint
            with self.f.open("ab") as f:
                f.write(record("second",usage(50,25),usage(150,45),sec=2))
            self.scan()
            yield b"tick\n"
            service.prefs.update(unit="cn")
            yield b"refresh\n"
            yield b"reopen\n"  # a hidden run must never launch the dashboard
        child.stdout.__iter__.side_effect=commands
        result,ready={},Event()
        host._serve(child,"a"*32,ready,result)
        self.assertTrue(ready.is_set() and service.sync_queued)
        self.assertEqual(result,dict(minimized=False))
        frames=[json.loads(call.args[0]) for call in child.stdin.write.call_args_list]
        self.assertEqual([row["today"] for row in frames],[100,150,150])
        self.assertEqual(frames[1]["net"],105)
        self.assertTrue(frames[2]["busy"] and frames[2]["manual"])
        self.assertEqual(frames[2]["unit"],"cn")
        self.assertNotIn("marker",frames[0])

    def test_orb_calendar_and_aggregates(self):
        day = datetime(2026, 12, 28).date()
        empty=dict(fresh=0,cached=0,output=0,reasoning=0,count=0,sessions=0,peak=0,last=0)
        self.assertEqual(snapshot(self.index, day), dict(today=0, net=0, month=0, hit=None, limitAt=0,dayDetail=empty))
        with closing(connect(self.index.db)) as c:
            for h,inp,cache,out in [(2026113023,999,0,1),(2026120100,100,0,3),
                                    (2026122800,20,12,3),(2026122823,80,8,7),(2026122900,120,60,30)]:
                c.execute("INSERT INTO hours VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                          (1,h,"private-model",inp,cache,out,0,inp+out,0,1,inp+out,0,0))
            c.commit()
        expected=dict(fresh=80,cached=20,output=10,reasoning=0,count=2,sessions=1,peak=87,last=0)
        self.assertEqual(snapshot(self.index, day), dict(today=110,net=90,month=213,hit=20,limitAt=0,dayDetail=expected))
        self.assertEqual(snapshot(self.index, day+timedelta(days=1))["month"],363)
        self.assertEqual(snapshot(self.index, datetime(2027,1,1).date())["month"],0)

    def test_orb_aggregate_only_and_latest_quota(self):
        self.f.write_bytes(self.meta+self.ctx+record("a",usage(100,75,8),usage(100,75,8))+
                           checkpoint(usage(100,75,8),usage(100,75,8)))
        self.scan()
        first=snapshot(self.index,NOW.date())
        self.assertEqual(first["shortUsed"],12)
        self.assertEqual(first["shortReset"],0)
        self.assertNotIn("weekUsed",first)
        with closing(connect(self.index.db)) as c:
            for i,name in enumerate(("codex","other")):
                stamp=first["limitAt"]+1000*(i+1)
                state=dict(project="secret-path",sid="secret-session",
                           limits={name:dict(at=stamp,windows=[[35+i,300,12345],[81,10080,67890],[0,60,0]])})
                c.execute("INSERT INTO files(name,state) VALUES(?,?)",(name,json.dumps(state)))
            c.commit()
        detail=dict(fresh=25,cached=75,output=8,reasoning=0,count=1,sessions=1,peak=108,
                    last=int(NOW.timestamp()*1000)+1000)
        self.assertEqual(snapshot(self.index,NOW.date()),
                         dict(today=108,net=33,month=108,hit=75,limitAt=first["limitAt"]+1000,
                              dayDetail=detail,
                              shortUsed=35,shortReset=12345,weekUsed=81,weekReset=67890))

    def test_orb_today_details_multiple_sessions(self):
        self.f.write_bytes(self.meta+self.ctx+record("a",usage(120,30,20,6),usage(120,30,20,6)))
        (self.root/"other.jsonl").write_bytes(line("session_meta",dict(id="b"))+
            record("b",usage(80,20,10,4),usage(80,20,10,4),sec=4))
        self.scan()
        data=snapshot(self.index,NOW.date())
        self.assertEqual(data["dayDetail"],dict(fresh=150,cached=50,output=30,reasoning=10,
                         count=2,sessions=2,peak=140,last=int(NOW.timestamp()*1000)+4000))
        self.assertEqual((data["today"],data["net"]),(230,180))

    def ranking(self, rows):
        with closing(connect(self.index.db)) as c:
            c.executemany("INSERT INTO events VALUES(?,?,?,?,?,?,?,?,?,?,?)", rows)
            c.commit()
        return Ranking(self.index), {"from":str(NOW.date()),"until":str((NOW+timedelta(days=1)).date()),
                                     "version":self.index.status["version"],"metric":"total"}

    def test_rank_cross_session_and_percentiles(self):
        ms = int(NOW.timestamp()*1000)
        rows = [(1+i%2,i,ms+i,'test',i,i//2,2,1,i+2,0,0) for i in range(1,102)]
        ranking, req = self.ranking(rows)
        result = ranking.read(req)
        self.assertEqual(result["items"], [list(r) for r in rows[::-1][:PAGE]])
        summary = result["summary"]
        self.assertEqual((summary["count"],summary["median"],summary["p90"],summary["maximum"]),(101,53,93,103))
        self.assertEqual(summary["bands"][1],dict(count=2,amount=205))
        self.assertEqual(summary["bands"][10]["count"],11)
        self.assertEqual(summary["amount"],sum(r[8] for r in rows))
        cached = ranking.rows
        self.assertEqual(ranking.read(dict(req,top=1))["items"],result["items"][:2])
        self.assertEqual(ranking.read(dict(req,page=50))["items"],[list(rows[0])])
        self.assertEqual(ranking.read(dict(req,limit=10000))["items"],[list(r) for r in rows[::-1]])
        self.assertIs(cached, ranking.rows)
        self.index.status["version"] += 1
        self.assertEqual(ranking.read(req),dict(changed=True))
        req["version"] += 1
        ranking.read(req)
        self.assertIsNot(cached,ranking.rows)

    def test_rank_boundaries_filters_context_and_ties(self):
        lo = int(NOW.replace(hour=0).timestamp()*1000)
        hi = int((NOW+timedelta(days=1)).replace(hour=0).timestamp()*1000)
        rows = [(1,i,lo,'a',100,25,10,2,110,0,0) for i in range(10)]
        rows += [(1,10,lo,'b',8,8,11,3,19,0,0),(1,11,hi-1,'a',0,0,90,60,90,0,0),
                 (2,1,lo,'a',100,25,10,2,110,0,0),(2,2,lo+1,'a',100,25,10,2,110,0,0),
                 (1,12,hi,'a',999,0,0,0,999,0,0),(1,13,lo-1,'a',999,0,0,0,999,0,0)]
        ranking, req = self.ranking(rows)
        self.assertEqual(ranking.read(req)["count"],14)
        self.assertEqual([r[1] for r in ranking.read(req)["items"][:3]],[2,0,1])
        scope = dict(req,model='a',ids=[1],metric='net',minimum=85,hit=25)
        result = ranking.read(scope)
        self.assertEqual(result["summary"]["amount"],850)
        self.assertEqual(result["count"],10)
        self.assertEqual(ranking.read(dict(scope,hit=24))["count"],0)
        self.assertEqual(ranking.read(dict(scope,minimum=86))["count"],0)
        self.assertEqual(ranking.read(dict(scope,rank=5))["items"],[list(r) for r in rows[1:8]])
        self.assertEqual(ranking.read(dict(scope,rank=10))["items"][-1],list(rows[11]))
        self.assertIsNone(ranking.read(dict(req,ids=[]))["summary"]["median"])
        self.assertEqual(ranking.read(dict(req,metric="reason"))["items"][0][1],11)
        self.assertEqual(ranking.read(dict(req,metric="output"))["summary"]["maximum"],90)
        self.assertEqual(ranking.read(dict(req,metric="fresh"))["summary"]["maximum"],75)
        for change in [dict(metric="unknown"),dict(top=2),dict(hit=101),dict(ids=[True]),
                       dict(page=-1),dict(limit=10001),dict(rank=15),dict(until=req["from"]),dict(minimum=-1)]:
            with self.assertRaises((KeyError,ValueError)):
                ranking.read({**req,**change})

    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory()
        self.home=Path(self.tmp.name)/"home"
        self.root=self.home/"sessions"
        self.root.mkdir(parents=True)
        self.f=self.root/"abc.jsonl"
        self.index=Index(self.home,Path(self.tmp.name)/"cache")
        self.meta=line("session_meta",dict(id="abc",cwd=r"C:\Projects\测试",source="cli",
                        base_instructions="SECRET_BODY"*500),sorted_keys=True)
        self.ctx=line("turn_context",dict(model="base-model"))
    def tearDown(self):
        self.tmp.cleanup()
    def scan(self,full=False):
        self.assertTrue(self.index.start(full,background=False))
        self.assertFalse(self.index.status["error"])
        self.data=overview(self.index)
        with closing(connect(self.index.db)) as c:
            values=tuple(c.execute("select count(*),coalesce(sum(total),0) from events").fetchone())
            self.assertEqual(values, (sum(r[9] for r in self.data['rows']),sum(r[7] for r in self.data['rows'])))
        return values

    def test_unclosed_writer_flows_into_dashboard_and_orb(self):
        # Do not open, stat or close the growing file between writes and scans.
        # On NTFS that could refresh directory metadata and hide the regression.
        self.f.write_bytes(self.meta + self.ctx)
        self.assertEqual(self.scan(), (0,0))
        with self.f.open("ab",buffering=0) as writer:
            for i in range(1,5):
                row=record(str(i),usage(100,20,20),usage(100*i,20*i,20*i),sec=i)
                writer.write(row[:80])
                self.assertEqual(self.scan(), (i-1,120*(i-1)))
                writer.write(row[80:])
                self.assertEqual(self.scan(), (i,120*i))
                window=RecentUsage(int(NOW.timestamp()*1000)+5000)
                card=snapshot(self.index,NOW.date(),window)
                self.assertEqual(card["today"],i*120)
                self.assertEqual(sum(window.windows(window.since)[0]["bars"]),i*120)
                self.assertEqual(self.scan(), (i,120*i))
                self.assertEqual(self.index.status["changed"],0)
        self.assertEqual(self.scan(), (4,480))

    def test_usage_type_after_payload_in_open_and_archived_logs(self):
        # Same usage, three different JSON key orders, including a type
        # outside both of the old fixed prefix and suffix filters.
        def entry(label, order):
            fields=json.loads(record(label,usage(100,40,30,12),None))
            if order=="last":
                fields=dict(timestamp=fields["timestamp"],payload=fields["payload"],type=fields["type"])
            elif order=="middle":
                fields={"before":"a"*260,**fields,"after":"z"*400}
            return json.dumps(fields).encode()+b"\n"
        events=[entry("a","first"),entry("b","last"),entry("c","middle")]
        self.assertGreater(events[1].index(b'"token_usage_record"'),160)
        with self.f.open("wb",buffering=0) as writer:
            writer.write(self.meta+self.ctx+events[0])
            self.assertEqual(self.scan(),(1,130))
            writer.write(events[1][:-50])
            self.assertEqual(self.scan(),(1,130))
            writer.write(events[1][-50:])
            self.assertEqual(self.scan(),(2,260))
            writer.write(events[2][:-1])
            self.assertEqual(self.scan(),(3,390))
            writer.write(b"\n")
            self.assertEqual(self.scan(),(3,390))
            self.assertEqual(snapshot(self.index,NOW.date())["today"],390)
        self.assertEqual(self.scan(True),(3,390))
        packed=self.f.with_suffix(".jsonl.zst")
        packed.write_bytes(zstd.compress(self.f.read_bytes()))
        self.f.unlink()
        self.assertEqual(self.scan(),(3,390))

    def test_identified_usage_during_flat_checkpoint_without_replaying_pairs(self):
        ceiling=usage(120)
        self.f.write_bytes(self.meta+record("a",usage(120),ceiling)+checkpoint(ceiling,usage(120)))
        self.assertEqual(self.scan(),(1,120))
        with self.f.open("ab",buffering=0) as writer:
            for i,(ident,n,expected) in enumerate((("b",80,(2,200)),("c",90,(3,290)),
                                                   ("c",90,(3,290)),("b",80,(3,290))),2):
                writer.write(record(ident,usage(n),ceiling,i)+checkpoint(ceiling,usage(n),i))
                self.assertEqual(self.scan(),expected)
            # Anonymous or cumulative-only repeats are still snapshots.
            writer.write(record("",usage(80),ceiling)+record("no-usage",None,ceiling))
            self.assertEqual(self.scan(),(3,290))
            writer.write(record("d",usage(50),usage(340))+checkpoint(usage(340),usage(50)))
            self.assertEqual(self.scan(),(4,340))
        self.assertEqual(self.scan(True),(4,340))

    def test_invalid_metadata_cannot_stop_other_writers(self):
        odd=self.root/"odd.jsonl"
        odd.write_bytes(b'{"type":"session_meta","payload":{"cwd":"x\\ud800"}}\n'+
                        line("event_msg",dict(type="token_count",info=dict(
                             model_context_window=10**35,total_token_usage=usage(35))))+
                        record("broken-title",usage(15),None).replace(b'test-model',b'test-\\ud800'))
        self.f.write_bytes(self.meta+record("first",usage(20),None))
        self.assertEqual(self.scan(),(3,70))
        self.assertFalse(self.index.status["failed"])
        self.data["models"][0].encode("utf-8")
        with self.f.open("ab",buffering=0) as writer:
            writer.write(record("next",usage(25),None))
            self.assertEqual(self.scan(),(4,95))

    def test_file_save_failure_preserves_previous_rows_and_unblocks_others(self):
        from indexer import save
        other=self.root/"other.jsonl"
        other.write_bytes(record("old",usage(30),None))
        self.f.write_bytes(record("active",usage(100),None))
        self.assertEqual(self.scan(),(2,130))
        other.write_bytes(record("replacement",usage(80),None))
        with self.f.open("ab") as writer:
            writer.write(record("append",usage(20),None))
        def fail_after_write(c,key,item,result,root):
            save(c,key,item,result,root)
            if item[0]==other:
                raise OverflowError("cannot bind")
        with patch("indexer.save",side_effect=fail_after_write):
            self.assertEqual(self.scan(),(3,150))
            self.assertEqual(self.index.status["failed"],1)
            self.assertFalse(self.index.status["error"])
            self.assertEqual(self.scan(),(3,150))
        self.assertEqual(self.scan(),(3,200))
        self.assertFalse(self.index.status["failed"])
        self.assertEqual(self.scan(True),(3,200))

    def test_old_checkpoint_recovers_skipped_rows_once_when_log_grows(self):
        first=record("first",usage(20),None)
        hidden=line("token_usage_record",dict(response_id="missed",usage=usage(31),padding="x"*500),
                    sorted_keys=True)
        self.f.write_bytes(self.meta+first+hidden)
        # Reproduce an old index that advanced past a row it did not count.
        with patch("parse.metadata_row",side_effect=lambda row:b'"token_usage_record"' in row[:160]):
            self.assertEqual(self.scan(),(1,20))
        with closing(connect(self.index.db)) as db, db:
            db.execute("UPDATE files SET state=json_remove(state,'$.reader')")
        self.assertEqual(self.scan(),(1,20))
        self.assertEqual(self.index.status["changed"],0)
        with self.f.open("ab",buffering=0) as writer:
            writer.write(record("next",usage(40),None))
            self.assertEqual(self.scan(),(3,91))
            writer.write(record("last",usage(50),None))
            with patch("parse.metadata_row",wraps=metadata_row) as classify:
                self.assertEqual(self.scan(),(4,141))
                self.assertEqual(classify.call_count,1)
        self.assertEqual(self.scan(True),(4,141))

    def test_late_context_checkpoint_and_unrelated_nested_usage(self):
        padding="PRIVATE_CONTENT"*70
        ctx=line("turn_context",dict(padding=padding,model="late-model"),sorted_keys=True)
        event=line("event_msg",dict(type="token_count",padding=padding,
                   info=dict(last_token_usage=usage(55,20,15),total_token_usage=usage(55,20,15))),
                   sorted_keys=True)
        unrelated=line("response_item",dict(type="token_usage_record",usage=usage(450),text=padding))
        self.f.write_bytes(self.meta+ctx+unrelated+event)
        self.assertEqual(self.scan(),(1,70))
        with closing(connect(self.index.db)) as db:
            self.assertEqual(db.execute("SELECT model FROM events").fetchone()[0],"late-model")
            self.assertNotIn(padding,db.execute("SELECT state FROM files").fetchone()[0])

    def test_failed_worker_does_not_strand_refresh_or_shutdown(self):
        self.f.write_bytes(record("first",usage(175),usage(175)))
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.prefs["refresh"]=5
            service.queue_sync()
            with patch("indexer.threading.Thread.start",side_effect=RuntimeError("unavailable")) as start:
                service.service_actions()
                self.assertFalse(service.index.status["busy"] or service.index.lock.locked())
                self.assertTrue(service.index.status["startFailed"])
                self.assertIn("稍后重试",service.index.status["error"])
                self.assertFalse(service.sync_queued)
                service.service_actions()
                self.assertEqual(start.call_count,1)
            service.last_sync-=6
            service.service_actions()
            self.assertTrue(service.index.lock.acquire(timeout=5))
            service.index.lock.release()
            self.assertFalse(service.index.status["error"])
            self.assertFalse(service.index.status["startFailed"])
            self.assertEqual(snapshot(service.index,NOW.date())["today"],175)
            with patch("indexer.threading.Thread.start",side_effect=OSError):
                self.assertIsNone(service.sync())
            self.assertTrue(service.sync())
            self.assertTrue(service.index.lock.acquire(timeout=5))
            service.index.lock.release()
            self.assertFalse(service.index.status["error"])

    def test_close_error_releases_scan_lock(self):
        self.f.write_bytes(record("first",usage(78),usage(78)))
        fixture=MagicMock()
        fixture.close.side_effect=OSError("close failed")
        with patch("indexer.connect",return_value=fixture), patch.object(self.index,"_sync"), patch("indexer.sys.stderr",None):
            self.index.start(background=False)
        self.assertFalse(self.index.status["busy"] or self.index.lock.locked())
        self.assertIn("close failed",self.index.status["error"])
        self.assertEqual(self.scan(),(1,78))

    def test_orb_interval_changes_preserve_preferences_and_handle_write_failures(self):
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.update_prefs(dict(private=True, refresh=0, budget=12345, rates={"test":[1,2,3]}))
            self.assertEqual(service.set_interval(0,7),"changed")
            with patch("server.store_prefs",side_effect=PermissionError):
                self.assertEqual(service.set_interval(0,5),"write")
            self.assertFalse(service.sync_queued)
            self.assertEqual(service.prefs["refresh"],0)
            self.assertEqual(service.set_interval(0,5),"ok")
            self.assertTrue(service.sync_queued)
            service.update_prefs({"theme":"dark"})
            self.assertEqual(service.set_interval(0,30),"changed")
            stored=load_prefs(service.data)
            self.assertEqual(stored,service.prefs)
            self.assertEqual(stored["refresh"],5)
            self.assertEqual(stored["theme"],"dark")
            self.assertTrue(stored["private"])
            self.assertEqual(stored["rates"],{"test":[1,2,3]})
            self.assertEqual(stored["budget"],12345)
            service.sync_queued=False
            self.assertEqual(service.set_interval(5,0),"ok")
            self.assertFalse(service.sync_queued)
            self.assertEqual(load_prefs(service.data)["refresh"],0)

    def test_busy_manual_refresh_runs_once_after_scan(self):
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.prefs["refresh"]=0
            with patch.object(service.index,"start",side_effect=[False,False,True]) as start:
                service.sync()
                service.sync()
                self.assertTrue(service.sync_queued)
                service.service_actions()
                self.assertFalse(service.sync_queued)
                service.service_actions()
                self.assertEqual(start.call_count,3)

    def test_live_inclusive_start_exclusive_end(self):
        self.f.write_bytes(self.meta + self.ctx + b"".join(
            record(str(i),usage(10,3,2),usage(10*(i+1),3*(i+1),2*(i+1)),sec,model)
            for i,(sec,model) in enumerate([(0,"x"),(1,"x"),(1.1,"y"),(2,"x"),(3,"z")])))
        self.assertEqual(self.scan(), (5,60))
        start = int(NOW.timestamp()*1000)+1000
        end = start+2000
        live = activity(self.index,start,end)
        self.assertEqual(live["step"],1000)
        rows = live["rows"]
        self.assertCountEqual([(r[1],r[2]) for r in rows],[(0,"x"),(0,"y"),(1,"x")])
        self.assertEqual(sum(r[7] for r in rows),36)
        args=(self.index,rows[0][0],str(NOW.date()),str(NOW.date()+timedelta(days=1)),"",0)
        events=detail(*args,bounds=(start,end))
        self.assertEqual((events["total"],events["tokens"]),(3,36))
        self.assertEqual(detail(*args,bounds=(start,start+1))["total"],1)
        self.assertEqual(activity(self.index,start+1,start+2)["rows"],[])
        for length in [1,60001,300000,3600000,86400000*90+1]:
            step = activity(self.index,start,start+length)["step"]
            self.assertLessEqual(length,60*step)
        with self.assertRaises(ValueError):
            detail(*args,bounds=(start,end+86400000))
        with self.assertRaises(ValueError):
            detail(*args,bounds=(start,end),hour=12)
        with self.assertRaises(ValueError):
            activity(self.index,end,start)
    def test_measurement_resume_retention_and_stale_writes(self):
        db = Path(self.tmp.name)/"demo.db"
        clock = Measurements(db)
        now = int(NOW.timestamp()*1000)
        self.assertEqual(clock.bounds("m300",now),(now-18000000,now))
        clock.change("start",0,now)
        clock = Measurements(db)
        self.assertEqual(clock.running,now)
        self.assertEqual(clock.bounds(str(now),now+90),(now,now+90))
        for action,expected,t in [("start",0,now+12),("stop",now-1,now+90),("stop",now,now)]:
            with self.assertRaises(ValueError):
                clock.change(action,expected,t)
        clock.change("stop",now,now+100)
        self.assertEqual(clock.bounds(str(now),now+200),(now,now+100))
        with self.assertRaises(ValueError):
            clock.change("start",0,now+95)
        for i in range(1,22):
            at=now+1000*i
            clock.change("start",0,at)
            clock.change("stop",at,at+20)
        self.assertEqual(len(Measurements(db).entries),20)
        with self.assertRaises(ValueError):
            clock.bounds(str(now),now+30000)
        bad = "[[12, 0], [10, 23]]"
        clock.path.write_text(bad,encoding="utf8")
        clock = Measurements(db)
        self.assertTrue(clock.issue)
        with self.assertRaises(ValueError):
            clock.change("start",0,now)
        self.assertEqual(clock.path.read_text(encoding="utf8"),bad)
    def test_report_partial_hour_matches_raw_responses(self):
        self.f.write_bytes(self.meta+self.ctx+b"".join(
            record(str(i),usage(n,2,3,1),None,sec,model)
            for i,(n,sec,model) in enumerate([(10,1,"A"),(20,5,"A"),(30,6,"B"),(40,10,"A"),
                                               (50,11,"B"),(60,3601,"A"),(70,3605,"A")])))
        self.assertEqual(self.scan(),(7,301))
        start=int(NOW.timestamp()*1000)
        cuts=[start+10000,start+3605000]
        result=report_edges(self.index,cuts)
        rows=result[str(cuts[0])]
        self.assertEqual({r[2]:r[7] for r in rows},{"A":36,"B":33})
        first=next(r for r in rows if r[2]=="A")
        self.assertEqual(first[3:11],[30,4,6,2,36,0,2,23])
        self.assertEqual(first[11:],[start+1000,start+5000])
        self.assertEqual(result[str(cuts[1])][0][7],63)
        self.assertEqual(report_edges(self.index,[start+1000])[str(start+1000)],[])
        for invalid in ([],[0],[True],[1,2,3]):
            with self.assertRaises(ValueError):
                report_edges(self.index,invalid)
    def test_direct_compaction_and_paired_events(self):
        self.f.write_bytes(self.meta+self.ctx+record("a",usage(70,20,10,5),usage(70,20,10,5))+
             checkpoint(usage(70,20,10,5),usage(70,20,10,5))+
             record("b",usage(120),usage(190,20,10,5),2)+
             checkpoint(usage(70,20,10,5),dict(total_tokens=33),2)+
             record("c",usage(30),usage(220,20,10,5),3)+checkpoint(usage(100,20,10,5),usage(30),4))
        self.assertEqual(self.scan(),(3,230))
        self.assertEqual(self.data["models"],["test-model"])
        self.assertEqual(self.data["metrics"]["pairs"],2)
        self.assertEqual(self.data["metrics"]["resets"],0)
        self.assertEqual(self.data["limits"][0]["windows"][0][:2],[12,300])
    def test_measurement_focus_legacy_resume_and_rebinding(self):
        db = Path(self.tmp.name)/"demo.db"
        db.with_suffix(".timers.json").write_text("[[100, 200]]",encoding="utf8")
        clock=Measurements(db)
        first,second="a"*32,"b"*32
        self.assertEqual(clock.entries,[[100,200]])
        clock.change("start",0,300,first)
        clock=Measurements(db)
        self.assertEqual(clock.entries,[[300,0,first],[100,200]])
        self.assertEqual(clock.bounds("300",350),(300,350))
        self.assertEqual(clock.change("stop",300,400),[300,400,first])
        clock.change("focus",0,420,second,100,"")
        self.assertEqual(Measurements(db).entries,[[300,400,first],[100,200,second]])
        with self.assertRaises(ValueError):
            clock.change("focus",0,430,"",100,"")
        with self.assertRaises(ValueError):
            clock.change("focus",0,445,"private title",100,second)
        with self.assertRaises(ValueError):
            clock.change("focus",0,450,first,888,"")
        clock.change("focus",0,470,"",100,second)
        self.assertEqual(Measurements(db).entries,[[300,400,first],[100,200]])
        self.assertEqual(json.loads(clock.path.read_text()),[[300,400],[100,200]])
        self.assertEqual(json.loads(clock.focus_path.read_text()),{"300":first})
        clock.focus_path.write_text('{"300":"invalid"}')
        clock=Measurements(db)
        self.assertTrue(clock.issue)
        self.assertEqual(clock.entries,[])
        with self.assertRaises(ValueError):
            clock.change("start",0,500)
    def test_append_checkpoint_at_boundary_and_rewrite(self):
        first=self.meta+record("abc",usage(120),usage(120))
        self.f.write_bytes(first)
        self.assertEqual(self.scan(),(1,120))
        with self.f.open("ab") as f:
            f.write(checkpoint(usage(120),usage(120))+record("two",usage(40),usage(160)))
        self.assertEqual(self.scan(),(2,160))
        self.assertEqual(self.scan(),(2,160))
        self.assertEqual(self.index.status["changed"],0)
        self.f.write_bytes(self.meta+checkpoint(usage(8))+line("response_item",dict(text="x"*9000)))
        self.assertEqual(self.scan(),(1,8))
        self.f.write_bytes(self.meta+checkpoint(usage(2)))
        self.assertEqual(self.scan(),(1,2))
        self.f.unlink()
        self.assertEqual(self.scan(),(0,0))
    def test_same_size_and_time_rewrite_reaches_orb(self):
        self.f.write_bytes(self.meta + record("abc",usage(123),usage(123)))
        self.assertEqual(self.scan(),(1,123))
        before=self.f.stat()
        def replace(row):
            self.f.write_bytes(self.meta + row)
            os.utime(self.f,ns=(before.st_atime_ns,before.st_mtime_ns))
            self.assertEqual(self.f.stat().st_size,before.st_size)
        second=record("abc",usage(456),usage(456))
        replace(second)
        self.assertEqual(self.scan(),(1,456))
        self.assertEqual(snapshot(self.index,NOW.date())["today"],456)
        replace(second[:-2]+b"  ")
        self.assertEqual(self.scan(),(0,0))
        self.assertEqual(self.scan(),(0,0))
        self.assertEqual(self.index.status["changed"],0)
        replace(second)
        self.assertEqual(self.scan(),(1,456))
        self.assertEqual(self.scan(),(1,456))
        self.assertEqual(self.index.status["changed"],0)
        with self.f.open("ab") as writer:
            writer.write(record("def",usage(100),usage(556)))
        self.assertEqual(self.scan(),(2,556))

    def test_last_usage_probe_behind_tool_output_in_place_then_growing(self):
        padding=line("response_item",dict(text="SECRET_BODY"*700))
        event=record("active",usage(175),usage(175))
        for extra in (b"",b" "*9000):
            for suffix in (b"",b'{"type":"partial"'):
                with self.subTest(size=len(extra),tail=bool(suffix)):
                    original=self.meta+padding+event[:-1]+extra+b"\r\n"+padding+suffix
                    self.f.write_bytes(original)
                    self.assertEqual(self.scan(True),(1,175))
                    before=self.f.stat()
                    corrected=original.replace(b"175",b"225")
                    self.f.write_bytes(corrected)
                    os.utime(self.f,ns=(before.st_atime_ns,before.st_mtime_ns))
                    self.assertEqual(self.scan(),(1,225))
                    self.assertEqual(snapshot(self.index,NOW.date())["today"],225)
                    self.assertEqual(self.scan(),(1,225))
                    self.assertEqual(self.index.status["changed"],0)
                    # Detect an edit to the earlier response even if more rows
                    # arrived before the next poll. It must not resume at EOF.
                    self.f.write_bytes(original+b"}\n"+record("next",usage(40),usage(215)))
                    self.assertEqual(self.scan(),(2,215))
                    with closing(connect(self.index.db)) as db:
                        state=db.execute("SELECT state FROM files").fetchone()[0]
                        self.assertNotIn("SECRET_BODY",state)
                        self.assertLess(len(state),2048)

    def test_damaged_archive_does_not_hide_new_data_on_the_orb(self):
        bad=self.root/"bad.jsonl.zst"
        bad.write_bytes(b"not a zstd frame")
        self.f.write_bytes(record("start",usage(110,20,10),None,0))
        self.assertEqual(self.scan(),(1,120))
        stamp=int(NOW.timestamp()*1000)+5000
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            host=service.orb
            child=host.child=MagicMock()
            child.poll.return_value=0
            def changes():
                service.index.start(background=False)
                yield b"init"
                with self.f.open("ab") as stream:
                    stream.write(record("next",usage(140,30,15),None,1))
                service.index.start(background=False)
                yield b"tick"
                bad.write_bytes(zstd.compress(record("restored",usage(40),None,2)))
                service.index.start(background=False)
                yield b"tick"
            child.stdout.__iter__.return_value=changes()
            with patch("orb.now_ms",return_value=stamp):
                host._serve(child,"a"*32,Event(),{})
            frames=[json.loads(c.args[0]) for c in child.stdin.write.call_args_list]
        self.assertEqual([f["partial"] for f in frames],[True,True,False])
        self.assertEqual([f["failedFiles"] for f in frames],[1,1,0])
        self.assertEqual([f["failed"] for f in frames],[True,True,False])
        self.assertEqual([f["today"] for f in frames],[120,275,315])
        self.assertEqual([sum(f["windows"][4]["netBars"]) for f in frames],[100,225,265])

    def test_queued_reread_forces_only_three_most_recent_plain_logs(self):
        padding=line("response_item",dict(text="x"*3000))
        raw=padding+record("old",usage(175),None)+record("last",usage(15),None)+padding
        files=[self.root/f"active-{i}.jsonl" for i in range(5)]
        for i,path in enumerate(files):
            path.write_bytes(raw)
            os.utime(path,(1000000000+i,)*2)
        (self.root/"packed.jsonl.zst").write_bytes(zstd.compress(record("packed",usage(10),None)))
        (self.root/"empty.jsonl").write_bytes(b"")
        self.assertEqual(self.scan(),(11,960))
        for i,path in enumerate(files):
            path.write_bytes(raw.replace(b"175",b"225"))
            os.utime(path,(1000000000+i,)*2)
        self.assertEqual(self.scan(),(11,960))
        with Dashboard(self.home,self.index.db.parent,headless=True) as service:
            service.prefs["refresh"]=0
            service.queue_sync(reread=True)
            service.queue_sync()
            with service.index.lock:
                service.service_actions()
                self.assertTrue(service.reread_queued and service.sync_queued)
            with patch("indexer.scan_file",wraps=scan_file) as scans:
                service.service_actions()
                self.assertTrue(service.index.lock.acquire(timeout=5))
                service.index.lock.release()
                self.assertEqual({c.args[0][0] for c in scans.call_args_list},set(files[-3:]))
                self.assertTrue(all(c.args[0][3] is None for c in scans.call_args_list))
            self.assertFalse(service.reread_queued or service.sync_queued)
            self.assertEqual(service.index.status["rereadCount"],3)
            self.assertEqual(snapshot(service.index,NOW.date())["today"],1110)
        self.assertEqual(self.scan(True),(11,1210))

    def test_bounded_rotating_log_checks(self):
        from parse import marker
        files=[self.root/f"writer-{i}.jsonl" for i in range(25)]
        for i,f in enumerate(files):
            f.write_bytes(record("abc",usage(120),usage(120)))
            os.utime(f,(1000000000+i,1000000000+i))
        self.assertEqual(self.scan(),(25,3000))
        with patch("indexer.marker",wraps=marker) as probe:
            checked=set()
            for _ in range(5):
                probe.reset_mock()
                self.assertEqual(self.scan(),(25,3000))
                names={call.args[0].name for call in probe.call_args_list}
                self.assertLessEqual(probe.call_count,12)
                self.assertTrue(all(str(f) in names for f in files[-8:]))
                checked.update(names)
            self.assertEqual(len(checked),len(files))
        with patch("indexer.marker",side_effect=PermissionError):
            self.index.start(background=False)
        self.assertTrue(self.index.status["error"])
        self.assertEqual(snapshot(self.index,NOW.date())["today"],3000)
        self.assertEqual(self.scan(),(25,3000))

    def test_last_only_reset_null_and_partial_tail(self):
        tail=checkpoint(usage(100),usage(25),8)
        self.f.write_bytes(self.meta+self.ctx+checkpoint(usage(30),usage(20))+checkpoint(usage(30),usage(20))+
             checkpoint(usage(40),usage(10))+checkpoint(usage(5),usage(5))+checkpoint(None,usage(70),7)+
             line("event_msg",dict(type="token_count",info=None))+tail[:130])
        self.assertEqual(self.scan(),(4,105))
        with self.f.open("ab") as f:f.write(tail[130:])
        self.assertEqual(self.scan(),(5,130))
        self.assertEqual(self.scan(True),(5,130))
        self.assertEqual(self.data["metrics"]["resets"],1)
        self.assertEqual(self.data["metrics"]["bad"],0)
    def test_partial_append_resumes_at_prior_record(self):
        prefix=self.meta+record("first",usage(10),usage(10))
        second=record("more",usage(45),usage(55),3)
        for split in (10,126,len(second)-3,len(second)-1):
            for sep in (b"\n",b"\r\n"):
                with self.subTest(split=split,sep=sep):
                    self.f.write_bytes(prefix+second[:split])
                    size=self.f.stat().st_size
                    state,events,_=scan_file((self.f,size,0,None))
                    self.assertEqual(state["offset"],size if split==len(second)-1 else len(prefix))
                    self.assertEqual(state["bad"],0)
                    prior={"size":size,"state":json.dumps(state)}
                    self.assertNotIn("SECRET_BODY",prior["state"])
                    with self.f.open("ab") as out:
                        out.write(second[split:-1]+sep+record("last",usage(12),usage(67),4))
                    item=(self.f,self.f.stat().st_size,1)
                    continued,diff,append=scan_file((*item,prior))
                    clean,full,_=scan_file((*item,None))
                    self.assertTrue(append)
                    self.assertEqual(events+diff,full)
                    self.assertEqual(continued,clean)
                    self.assertEqual(sum(r[7] for r in full),67)

    def test_initial_read_failure_then_growing_log(self):
        from unittest.mock import patch
        self.f.write_bytes(self.meta+self.ctx)
        with patch("indexer.scan_file",side_effect=PermissionError):
            self.assertEqual(self.scan(),(0,0))
            self.assertEqual(self.index.status["failed"],1)
        with self.f.open('ab') as f:
            f.write(checkpoint(usage(44)))
        self.assertEqual(self.scan(),(1,44))
        self.assertEqual(self.index.status["failed"],0)
    def test_archive_duplicate_multiframe_and_error(self):
        archived=self.home/"archived_sessions"
        archived.mkdir()
        z=archived/"abc.jsonl.zst"
        z.write_bytes(zstd.compress(self.meta+self.ctx)+zstd.compress(checkpoint(usage(440))))
        self.f.write_bytes(self.meta+self.ctx+checkpoint(usage(100)))
        self.assertEqual(self.scan(),(1,100))
        self.assertEqual(self.index.status["duplicates"],1)
        self.f.unlink()
        self.assertEqual(self.scan(),(1,440))
        self.assertEqual(self.data["metrics"]["archived"],1)
        z.write_bytes(b'invalid')
        self.assertEqual(self.scan(),(1,440))
        self.assertEqual(self.index.status["failed"],1)
        z.write_bytes(zstd.compress(self.meta+checkpoint(usage(30))))
        self.assertEqual(self.scan(),(1,30))
        self.assertEqual(self.index.status["failed"],0)
    def test_subagent_replay_and_model_switch(self):
        child=line("session_meta",dict(id="child",cwd="child-path",parent_thread_id="abc",
            subagent_history_start_ordinal=4,source={"subagent":{}}))
        self.f.write_bytes(child+self.meta+self.ctx+checkpoint(usage(300),usage(50))+
            checkpoint(usage(450),usage(150),40)+line("turn_context",dict(model="another"))+
            checkpoint(usage(540),usage(90),50))
        self.assertEqual(self.scan(),(2,240))
        self.assertEqual(self.data["projects"],["child-path"])
        self.assertEqual(self.data["metrics"]["inherited"],1)
        self.assertEqual(set(self.data["models"]),{"another","base-model"})
        fid=next(iter(self.data["sessions"]))
        res=detail(self.index,fid,NOW.date().isoformat(),(NOW+timedelta(days=1)).date().isoformat(),"another",0)
        self.assertEqual(res["total"],1)
        self.assertEqual(res["events"][0][7],90)
    def test_hourly_detail_sort_page_and_export(self):
        # Include midnight, distinct models, a tie, a page boundary and times
        # either side of the local interval. No assumption about UTC offset.
        start = NOW.date().isoformat()
        end = (NOW+timedelta(days=1)).date().isoformat()
        self.f.write_bytes(self.meta+self.ctx+b''.join(
            record(str(i),usage(1000+i,900+2*i,i,i//2),None,-43200+i,model="A") for i in range(53))
            +record("foreign",usage(9999),None,-43200,model="B")
            +record("prev",usage(9999),None,-43201,model="A")
            +record("after",usage(9999),None,-39600,model="A"))
        self.assertEqual(self.scan()[0],56)
        fid=next(iter(self.data["sessions"]))
        def read(order, page=0, all_rows=False, hour=0):
            return detail(self.index,fid,start,end,"A",page,all_rows,hour,order)
        first=read("total")
        last=read("total",1)
        self.assertEqual((first['total'],len(first['events']),len(last['events'])),(53,50,3))
        self.assertEqual(first["events"][0][7],1104)
        rows=read("total",all_rows=True)["events"]
        self.assertEqual(first['tokens'],sum(r[7] for r in rows))
        self.assertEqual(first["events"]+last["events"],rows)
        self.assertEqual(read("oldest")["events"][0][7],1000)
        self.assertEqual(read("net")["events"][0][7],1104)
        self.assertEqual(read("fresh")["events"][0][7],1000)
        self.assertEqual(read("latest",hour=1)["total"],1)
        self.assertEqual(read("latest",hour=2)["tokens"],0)
        self.assertEqual(read("latest",hour=None)["total"],54)
        for bad in (-1,24):
            with self.assertRaises(ValueError): read("latest",hour=bad)
        with self.assertRaises(KeyError): read("unknown")
        with self.assertRaises(ValueError): detail(self.index,fid,end,start,"",0)

    def test_blocks_empty_log_and_private(self):
        self.assertEqual(self.scan(),(0,0))
        self.f.write_bytes(self.meta+line("response_item",dict(text="x"*(BLOCK*10)))+self.ctx+
             b'{"type":"event_msg","payload":{"type":"token_count"\n'+checkpoint(usage(200,125,4,3)))
        (self.home/"session_index.jsonl").write_text('{"id":"abc","thread_name":"SECRET_TITLE"}\n',encoding="utf-8")
        self.assertEqual(self.scan(),(1,204))
        self.assertEqual(self.data["metrics"]["bad"],1)
        self.assertIn("SECRET_TITLE",str(self.data))
        clean=str(overview(self.index, True))
        for secret in ("SECRET_TITLE","SECRET_BODY","Projects","abc"):
            self.assertNotIn(secret,clean)
        raw=self.index.db.read_bytes()
        self.assertNotIn(b"SECRET_BODY",raw)
        self.assertNotIn(b"SECRET_TITLE",raw)
    def test_sanitized_settings(self):
        store_prefs(self.index.db.parent,dict(theme="dark",private=True,rates={"model":[1,.2,3]}))
        self.assertTrue(load_prefs(self.index.db.parent)["private"])
        for invalid in ([1,2],[-1,2,3],[1,2,float("nan")]):
            with self.assertRaises(ValueError):store_prefs(self.index.db.parent,dict(rates={"model":invalid}))

    def test_thread_aggregation_is_lossless_and_private(self):
        def add(name, sid, amount, *, parent=None, root=None, model="base"):
            meta = {"id":sid,"session_id":root or sid,"cwd":r"C:\test"}
            if parent:
                meta.update(parent_thread_id=parent,source={"subagent":"other"})
            raw = (line("session_meta",meta)+line("turn_context",dict(model=model))+
                   checkpoint(usage(amount)))
            (self.root / (name+".jsonl")).write_bytes(raw)
        add("main","root-id",100)
        add("second-part","root-id",50)
        add("child","branch",40,parent="root-id",root="root-id")
        add("review","auto",20,parent="branch",model="codex-auto-review")
        add("orphan","solo",7,parent="not-in-index")
        (self.home/"session_index.jsonl").write_text('{"id":"root-id","thread_name":"Visible title"}\n')
        self.assertEqual(self.scan(),(5,217))
        self.assertEqual(self.data["metrics"]["unresolved"],1)
        groups=self.data["chats"]
        self.assertEqual(len(groups),2)
        root=next(key for key,info in groups.items() if info[2])
        self.assertEqual(groups[root][:2],["root-id","Visible title"])
        ref=groups[root][3]
        self.assertRegex(ref,r"^[0-9a-f]{32}$")
        self.assertEqual(overview(self.index,True)["chats"][root][3],ref)
        ms=int(NOW.timestamp()*1000)
        for focus,expected in [(ref,210),("0"*32,None)]:
            window=RecentUsage(ms+2500,(ms,0,focus),(ms,0,focus))
            snap=snapshot(self.index,NOW.date(),window)
            self.assertEqual(snap["meterTotal"],expected)
            self.assertEqual(snap["meterDetail"]["total"],expected)
            self.assertTrue(snap["meterDetail"]["focused"])
            history=snapshot(self.index,NOW.date(),RecentUsage(ms+2500,(ms+2400,0),(ms,ms+2400,focus)))
            self.assertEqual(history["meterDetail"]["total"],expected)
            self.assertEqual(history["meterTotal"],0)
            pair=snapshot(self.index,NOW.date(),RecentUsage(ms+2500,(ms+2400,0),
                          (ms+2400,0),(ms,ms+2400,focus)))
            self.assertEqual(pair["meterBase"]["total"],expected)
            self.assertFalse(pair["meterSameScope"])
            self.assertEqual(pair["meterDetail"]["total"],0)
            self.assertNotIn(focus,str(pair))
            for text in ("root-id","not-in-index","Visible title","branch",ref):
                self.assertNotIn(text,str(snap))
                self.assertNotIn(text,str(history))
                self.assertNotIn(text,str(pair))
        (self.home/"session_index.jsonl").write_text('{"id":"root-id","thread_name":"Renamed"}\n')
        self.assertEqual(overview(self.index)["chats"][root][3],ref)
        self.assertEqual(sum(row[7] for row in self.data["rows"]
                             if self.data["sessions"][row[0]][5]==root),210)
        masked=str(overview(self.index,True))
        for text in ("root-id","not-in-index","Visible title","branch"):
            self.assertNotIn(text,masked)

    def test_legacy_headers_without_usage_rescan(self):
        self.f.write_bytes(self.meta+checkpoint(usage(100)))
        child = line("session_meta",dict(id="child",source={"subagent":{
            "thread_spawn":{"parent_thread_id":"abc"}}}))+checkpoint(usage(25))
        (self.root/"child.jsonl.zst").write_bytes(zstd.compress(child))
        self.assertEqual(self.scan(),(2,125))
        with closing(connect(self.index.db)) as c:
            c.execute("update files set state=json_remove(state,'$.links')")
            c.commit()
        self.assertEqual(self.scan(),(2,125))
        self.assertEqual(self.index.status['changed'],0)
        self.assertEqual(len(self.data["chats"]),1)
        self.assertTrue(next(iter(self.data["chats"].values()))[2])

if __name__=="__main__":
    unittest.main()
