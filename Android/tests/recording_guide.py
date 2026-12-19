"""Live regression on a disposable Chinese-language Android emulator.

Install the signed app and run tests/verify.ps1 to install ShareSink. Grant overlay and
screen-capture permissions on the emulator. Requires Python, numpy, Pillow and ffmpeg.
"""
import argparse
from io import BytesIO
from pathlib import Path
import re
import subprocess
import tempfile
import time
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image


class RecordingCheck:
    def __init__(self, adb, serial):
        if not re.fullmatch(r"emulator-\d+", serial):
            raise ValueError("Use a disposable emulator")
        self.command = [adb, "-s", serial]

    def shell(self, *args):
        return subprocess.check_output(self.command + ["shell", *map(str, args)], timeout=30).decode("utf-8").strip()

    def nodes(self):
        path = "/sdcard/framecut-recording-guide-test.xml"
        self.shell("uiautomator", "dump", "--windows", path)
        return [n.attrib for n in ET.fromstring(self.shell("cat", path)).iter("node")
                if n.attrib.get("bounds") != "[0,0][0,0]"]

    def find(self, label):
        for node in self.nodes():
            if label in (node["text"], node["content-desc"]):
                l, t, r, b = map(int, re.findall(r"-?\d+", node["bounds"]))
                return (l+r)//2, (t+b)//2
        raise AssertionError("Missing control: " + label)

    def click(self, label):
        self.shell("input", "tap", *self.find(label))

    def swipe(self, x, y, dx, dy):
        self.shell("input", "swipe", x, y, x+dx, y+dy, 430)
        time.sleep(.24)

    def screen(self):
        data = subprocess.check_output(self.command + ["exec-out", "screencap", "-p"])
        return np.array(Image.open(BytesIO(data)).convert("RGB"), dtype=np.int16)

    def outline(self, x, y, w, h):
        image = self.screen()
        for col, row in [(x-1,y+h//2), (x+w,y+h//2), (x+w//2,y-1), (x+w//2,y+h)]:
            r,g,b = image[row,col]
            assert g>115 and g>r+32 and g>b+15, ("Missing exterior edge", col, row, (r,g,b))
        assert image[y:y+h,x:x+w,1].max()<35, "Guide covers the live selection"

    def record(self, kind, odd, folder):
        # ShareSink also hosts the obstacle fixture. Start a new instance so the
        # old activity cannot keep its previous layout when it receives a new intent.
        self.shell("am", "start", "-S", "-n", "app.framecut.validation/.ShareSink", "--ez", "recordingBands", "true")
        time.sleep(.6)
        width = self.screen().shape[1]
        assert width>=640, "Use a portrait emulator at least 640 pixels wide"
        self.click("打开中转站")
        self.click("制作 GIF" if kind=="gif" else "区域录屏")
        time.sleep(.5)
        x,y,w,h = 80,360,180+odd,120+odd
        self.swipe(x,y,w,h)
        start = next(n["text"] for n in self.nodes() if n["text"].startswith("开始"))
        self.click(start)
        time.sleep(.85)
        self.outline(x,y,w,h)
        self.shell("input", "tap", x+w//2,y+h//2)
        self.find("Fixture tapped")
        dx=width//2+40-x
        self.swipe(*self.find("移动录制范围"),dx,35); x+=dx; y+=35
        self.outline(x,y,w,h)
        self.swipe(x+w+7,y+h//2,60,0); w+=60
        self.outline(x,y,w,h)
        self.swipe(x+w+5,y+h+5,-130,85); w-=130; h+=85
        self.outline(x,y,w,h)
        self.swipe(*self.find("移动录制范围"),35-dx,30); x+=35-dx; y+=30
        self.outline(x,y,w,h)
        self.click("停止录制")
        remote="/sdcard/"+("Pictures" if kind=="gif" else "Movies")+"/FrameCut"
        time.sleep(1)
        name=next(n for n in self.shell("ls","-t",remote).splitlines()
                  if n.endswith((".gif",) if kind=="gif" else (".mp4",".mkv")))
        path=folder/name
        subprocess.run(self.command+["pull",remote+"/"+name,str(path)],check=True)
        return path


def decode(path, w, h):
    raw=subprocess.check_output(["ffmpeg","-v","error","-threads","1","-i",str(path),
                                 "-vf","settb=1/30,setpts=N","-enc_time_base","1:30","-vsync","0","-an","-pix_fmt","rgb24","-f","rawvideo","-"])
    frames=np.frombuffer(raw,np.uint8).reshape(-1,h,w,3).astype(np.int16)
    phases=set()
    for i,frame in enumerate(frames):
        assert frame[:,:,1].max()<65, ("Controls in saved frame", i)
        content=frame[:,:,0]+frame[:,:,2]>135
        ys,xs=np.nonzero(content)
        assert xs.size, ("Blank frame",i)
        l,r,t,b=xs.min(),xs.max()+1,ys.min(),ys.max()+1
        assert abs(l-(w-r))<=3 and abs(t-(h-b))<=3, ("Asymmetric padding",i)
        assert content[t+2:b-2,l+2:r-2].all(), ("Pixels missing in crop",i)
        red=frame[h//2,w//2,0]>frame[h//2,w//2,2]
        if l<2 and t<2: phases.add("red" if red else "blue")
        if t>8: phases.add("wide")
        if l>8: phases.add("tall-red" if red else "tall-blue")
    assert {"red","blue","wide","tall-red","tall-blue"}<=phases, phases
    print(f"PASS {path.suffix} with {len(frames)} decoded {w}x{h} frames; exterior guide visible and absent from output")


if __name__=="__main__":
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb",default="adb")
    parser.add_argument("--serial",required=True)
    parser.add_argument("--kind",choices=["video","gif"],default="video")
    parser.add_argument("--odd",action="store_true")
    args=parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        saved=RecordingCheck(args.adb,args.serial).record(args.kind,int(args.odd),Path(tmp))
        decode(saved,180+args.odd,120+args.odd)
