"""Build a Windows x64 single-file launcher with a local isolated CPython runtime."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
from hashlib import sha256
import argparse
import os
import struct
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / "build"
PY = Path(sys.base_prefix)


def icon():
    # Plain Windows icon directory with 32-bit BGRA DIBs, matching web/mark.svg.
    blocks=[]
    for n in [16,24,32,48,64,128]:
        data = bytearray(struct.pack("<IiiHHIIiiII",40,n,n*2,1,32,0,n*n*4,0,0,0,0))
        for j in range(n-1,-1,-1):
            for i in range(n):
                x,y=(i+.5)*40/n,(j+.5)*40/n
                alpha = 255 if max(0,abs(x-20)-8)**2+max(0,abs(y-20)-8)**2<=144 else 0
                c = (81,87,236)
                if 12.5<=y<=25 and 18.5<=x+y*.4<=23.5: c=(165,233,234)
                if 9<=y<=29 and 26.6<=x+y*.4<=31.6: c=(255,255,255)
                if 14.5<=y<=26 and 33.9<=x+y*.4<=38.8: c=(184,191,255)
                data.extend((*reversed(c),alpha))
        data.extend(bytes((n+31)//32*4*n))
        blocks.append((n,data))
    blob = bytearray(struct.pack("<HHH",0,1,len(blocks)))
    pos=6+16*len(blocks)
    for n,b in blocks:
        blob.extend(struct.pack("<BBBBHHII",n,n,0,0,1,32,len(b),pos))
        pos+=len(b)
    for _,b in blocks:
        blob.extend(b)
    (BUILD/"meter.ico").write_bytes(blob)


def build(exe):
    assert sys.version_info[:2] == (3,14) and os.name=="nt" and sys.maxsize>2**32
    BUILD.mkdir(exist_ok=True)
    icon()
    compiler=Path(os.environ["WINDIR"])/"Microsoft.NET"/"Framework64"/"v4.0.30319"/"csc.exe"
    subprocess.run([str(compiler),"/nologo","/target:winexe","/platform:x64","/optimize+","/codepage:65001",
                    "/r:System.Windows.Forms.dll","/r:System.Drawing.dll","/r:System.Web.Extensions.dll",
                    "/win32icon:"+str(BUILD/"meter.ico"),"/out:"+str(BUILD/"MeterOrb.exe"),
                    str(ROOT/"scripts"/"Orb.cs")],check=True)
    with ZipFile(BUILD/"python314.zip","w", ZIP_DEFLATED,compresslevel=6) as lib:
        for f in sorted((PY/"Lib").rglob("*.py")):
            rel = f.relative_to(PY/"Lib")
            if set(rel.parts) & {"site-packages","test","tests","ensurepip","tkinter","idlelib","turtledemo","venv","unittest","__pycache__"}:
                continue
            lib.write(f, rel.as_posix())
    payload=BUILD/"runtime.zip"
    with ZipFile(payload,"w",ZIP_DEFLATED,compresslevel=6) as z:
        for name in ("pythonw.exe","python314.dll","python3.dll","vcruntime140.dll","vcruntime140_1.dll","LICENSE.txt"):
            z.write(PY/name,name)
        for name in ("_zstd.pyd","_bz2.pyd","_lzma.pyd","_socket.pyd","_sqlite3.pyd","sqlite3.dll",
                     "unicodedata.pyd","_decimal.pyd","select.pyd","_ctypes.pyd","libffi-8.dll",
                     "zlib1.dll","_queue.pyd","_uuid.pyd","_hashlib.pyd","_ssl.pyd","libssl-3.dll",
                     "libcrypto-3.dll","_zoneinfo.pyd","pyexpat.pyd","_elementtree.pyd","_overlapped.pyd"):
            z.write(PY/"DLLs"/name,name)
        z.write(BUILD/"python314.zip","python314.zip")
        z.write(BUILD/"MeterOrb.exe","MeterOrb.exe")
        z.writestr("python314._pth","python314.zip\n.\nmeter\n")
        # Explicit allowlist: no cached data, tests, source logs or local settings.
        for name in ("indexer.py","parse.py","report.py","server.py","activity.py","ranking.py","web/index.html","web/app.js",
                     "orb.py","web/ranking.js",
                     "web/stats.js","web/trace.js","web/live.js","web/measure.js","web/digest.js",
                     "web/poster.js","web/reports.js","web/style.css","web/mark.svg"):
            z.write(ROOT/"meter"/name,"meter/"+name)
    version=sha256(payload.read_bytes()).hexdigest()[:12]
    source=BUILD/"Launcher.cs"
    source.write_text((ROOT/"scripts"/"Launcher.cs").read_text(encoding="utf-8").replace("__VERSION__",version),encoding="utf-8-sig")
    subprocess.run([str(compiler),"/nologo","/target:winexe","/platform:x64","/optimize+",
                    "/r:System.Windows.Forms.dll","/r:System.IO.Compression.dll","/r:System.IO.Compression.FileSystem.dll",
                    "/win32icon:"+str(BUILD/"meter.ico"),"/out:"+str(exe),
                    "/resource:"+str(payload)+",payload.zip",str(source)],check=True)
    print(exe, exe.stat().st_size,version)


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output",type=Path,default=ROOT/"Codex Meter.exe",
                        help="Use another EXE name while a previous version is running.")
    args=parser.parse_args()
    if args.output.suffix.lower() != ".exe":
        parser.error("Output name must end in .exe")
    build(args.output.resolve())
