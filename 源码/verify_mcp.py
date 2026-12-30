"""Client black-box tests. Local simulation-only named pipe, no OS keyboard or mouse output."""
import asyncio
import datetime
import importlib.metadata
import json
from pathlib import Path
import subprocess
import sys
import uuid

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client
import jsonschema

root = Path(__file__).resolve().parent.parent
out = root / "验证"
api = (out if "--staging" in sys.argv else root / "接口") / "InputDeck-api.exe"
tester = out / "InputCheck.exe"
token = uuid.uuid4().hex
args = ["--test-channel", token]
records = []
flags = dict(creationflags=subprocess.CREATE_NO_WINDOW, encoding="utf-8")
def line(s):
    records.append(s)
    print(s, flush=True)
def check(ok, label):
    if not ok:
        line("FAIL   "+label)
        raise AssertionError(label)
    line("PASS   "+label)

def cli(name, d=None):
    result = subprocess.run([str(api), *args, name]+([] if d is None else [json.dumps(d)]),
                            capture_output=True, timeout=5, **flags)
    obj = json.loads(result.stdout)
    assert (result.returncode == 0) == obj["ok"]
    return obj
def switch(sim, msg):
    sim.stdin.write(msg+"\n")
    sim.stdin.flush()
    return sim.stdout.readline().strip()
def wire(lines):
    result = subprocess.run([str(api), *args, "--mcp"], input="\n".join(
        m if isinstance(m,str) else json.dumps(m) for m in lines)+"\n", capture_output=True,
        timeout=10, **flags)
    assert result.returncode == 0, result.stderr
    return [json.loads(s) for s in result.stdout.splitlines()]

async def exercise(sim):
    params = StdioServerParameters(command=str(api), args=args+["--mcp"])
    async with stdio_client(params) as (reader, writer):
        async with ClientSession(reader,writer) as client:
            init=await client.initialize()
            check(init.serverInfo.name=="input-deck-local", "MCP Python SDK 初始化成功，协商版本 "+init.protocolVersion)
            names=["input_status","look","key_press","mouse_click","wheel","release_all"]
            available=(await client.list_tools()).tools
            check([t.name for t in available]==names,"发现六个工具，顺序及名称正确")
            for spec in available:
                jsonschema.Draft202012Validator.check_schema(spec.inputSchema)
            check(all(t.inputSchema["additionalProperties"] is False for t in available),"六个输入 Schema 有效，不允许未声明参数")
            async def action(name,payload,bad=False):
                r=await client.call_tool(name,payload)
                result=json.loads(r.content[0].text)
                assert bool(r.isError)==bad,(name,r)
                assert result["ok"]!=bad and r.structuredContent==result
                return result
            status=await action("input_status",{})
            check(status["target"]=="simulation" and status["foreground"] and status["simulation"] and status["gain"]==1.5,
                "客户端读到独立测试会话与默认倍率，未连接真实输入设备")
            sid=status["session"]
            async def call(name,bad=False,**kwargs):
                return await action(name,{"session":sid,**kwargs},bad)
            status2=cli("status")
            check(status2["session"]==sid,"命令行与 MCP 访问同一个模拟接收器")
            turn=await call("look",dx=100,dy=-60)
            check(turn["capture"]["dx"]==150 and turn["capture"]["dy"]==-90 and turn["capture"]["packets"]==9,
                  "相对视角 (100,-60) 经 1.5× 输出 (150,-90)，9 段")
            check("模拟接收器" in turn["message"],"中文 UTF-8 响应完整")
            turn=await call("look",dx=-100,dy=60)
            check(turn["capture"]["dx"]==0 and turn["capture"]["dy"]==0,"反向移动净位移为零")
            for key,code in [("W",0x11),("A",0x1e),("S",0x1f),("D",0x20),("Space",0x39),("Space",0x39),
                             ("E",0x12),("F",0x21),("R",0x13),("Shift",0x2a),("1",2),("Alt+2",0x38)]:
                event=await call("key_press",key=key,ms=90)
                trace=event["capture"]
                assert trace["scan"]==code and trace["downs"]==trace["ups"],(key,trace)
            check(trace["ups"]==13,"12 次键盘调用，含跳跃和滑翔各一次空格、Alt+2，按下与松开各 13 个")
            for name,flag in [("left",2),("right",8),("middle",32)]:
                event=await call("mouse_click",button=name,ms=100)
                check(event["capture"]["button"]==flag and event["capture"]["clicks"]==event["capture"]["releases"],
                      "鼠标 "+name+" 按下与松开成对")
            up=await call("wheel",direction="up")
            down=await call("wheel",direction="down")
            check(up["wheel"]==120 and down["wheel"]==-120 and down["capture"]["wheel"]==0,"滚轮上下各 1 格")
            released=await call("release_all")
            check(released["state"]=="released","release_all 不生成额外按下事件")
            invalid=[("key_press",{"key":"Alt+F4"}),("key_press",{"key":"W","ms":9000}),
                     ("key_press",{"key":"Space","ms":0}),("mouse_click",{"button":"right","x":1}),
                     ("mouse_click",{"button":"unknown"}),("wheel",{"direction":"forward"}),
                     ("look",{"dx":0,"dy":0}),("look",{"dx":1.23,"dy":0}),("look",{"dx":-641,"dy":0}),
                     ("look",{"dx":15,"dy":False}),("look",{"dx":15,"dy":1,"pid":12})]
            before=(await action("input_status",{}))["started"]
            for name,payload in invalid:
                r=await call(name,bad=True,**payload)
                assert r["code"]=="INVALID",r
            check(True,"11 种越界、危险组合、额外参数、类型错误被拒绝")
            wrong=await action("look",{"session":"0"*32,"dx":1,"dy":2},True)
            check(wrong["code"]=="SESSION","过期或错误的会话标识被拒绝")
            assert switch(sim,"background")=="AWAY"
            for name,params in [("look",{"dx":10,"dy":10}),("key_press",{"key":"Space"}),
                                ("wheel",{"direction":"up"}),("mouse_click",{"button":"left"})]:
                assert (await call(name,bad=True,**params))["code"]=="NOT_FOREGROUND"
            assert switch(sim,"foreground")=="FRONT"
            check((await action("input_status",{}))["started"]==before,"四类失焦命令均拦截，恢复前台后无重放")
            for i in range(50):
                r=await call("look",dx=4 if i%2 else -4,dy=0)
                assert r["state"]=="simulated" and r["simulation"]
            check(r["capture"]["dx"]==0 and r["sequence"]==before+50,"连续 50 次请求跨进程往返，无丢包、无重复")
    proto="io.modelcontextprotocol/"
    def modern(i,method,version="2026-07-28",**kwargs):
        return {"jsonrpc":"2.0","method":method,"id":i,
                "params":{"_meta":{proto+"protocolVersion":version,proto+"clientInfo":{"name":"test","version":"1"},
                                  proto+"clientCapabilities":{}},**kwargs}}
    responses=wire([modern(1,"server/discover"),modern(2,"tools/list"),modern(3,"tools/call",name="input_status",arguments={}),
            modern(4,"tools/list",version="2099-01-01"),modern(5,"tools/call",name="run",arguments={}),"{bad",
            {"jsonrpc":"2.0","method":"tools/list","id":7}])
    check(responses[0]["result"]["supportedVersions"][0]=="2026-07-28" and
          len(responses[1]["result"]["tools"])==6 and responses[2]["result"]["structuredContent"]["session"]==sid,
          "另用 JSON-RPC 请求检查 server/discover、tools/list、tools/call（现代元数据形式）")
    check([r["error"]["code"] for r in responses[3:]]==[-32022,-32602,-32700,-32002],
          "未知协议、未知工具、畸形 JSON、缺少初始化时分别返回错误")
    check(cli("look",{"session":sid,"dx":2,"dy":0})["dx"]==3,"命令行用同一管道直接请求相对位移")

def main():
    line("后台接口独立验证    "+datetime.datetime.now().isoformat(timespec="seconds"))
    line("MCP Python SDK "+importlib.metadata.version("mcp")+"    仅隔离模拟管道，无系统键鼠输出。")
    check(cli("status").get("code")=="OFFLINE","未启动接口时默认关闭")
    sim=subprocess.Popen([str(tester),"--sim-server",token], stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                         stderr=subprocess.PIPE,**flags)
    try:
        check(sim.stdout.readline().strip()=="READY","模拟接收进程独立启动")
        asyncio.run(asyncio.wait_for(exercise(sim),timeout=38))
    finally:
        if sim.poll() is None:
            try:
                sim.communicate(input="stop\n",timeout=5)
            except subprocess.TimeoutExpired:
                sim.kill()
                sim.wait()
                raise
    check(sim.returncode==0 and cli("status").get("code")=="OFFLINE","测试进程正常退出，命名管道不再接受调用")
    line("合计 %s 项通过。仅验证助手接口与模拟接收，不表示 Skydive 或游戏接入成功。"%sum(x.startswith("PASS") for x in records))
if __name__=="__main__":
    try:
        main()
    finally:
        (out/"MCP与管道测试.txt").write_text("\n".join(records)+"\n",encoding="utf-8-sig")
