import json
import os
from pathlib import Path
import unittest
import tempfile
from datetime import datetime, timedelta
from compression import zstd
from contextlib import closing
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"meter"))
from indexer import Index, connect
from report import overview, detail, store_prefs, load_prefs
from parse import BLOCK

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
