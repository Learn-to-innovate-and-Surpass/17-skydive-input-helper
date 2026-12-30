using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

[assembly: System.Reflection.AssemblyTitle("键鼠助手本地接口")]
[assembly: System.Reflection.AssemblyDescription("本地命令行和标准输入输出 MCP 适配器")]
[assembly: System.Reflection.AssemblyProduct("Skydive 键鼠助手 · 非官方")]
[assembly: System.Reflection.AssemblyVersion("2.2.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("2.2.0.0")]

namespace InputDeck {
    internal static class Client {
        static string pipe=LocalPipe.Standard;
        const string Modern="2026-07-28", Legacy="2025-11-25", Prefix="io.modelcontextprotocol/";
        static readonly string[] LegacyVersions={Legacy,"2025-06-18","2025-03-26","2024-11-05"};
        static bool initialized,ready;
        static readonly object info=new{name="input-deck-local",version="2.2.0"};
        static readonly object caps=new{tools=new{listChanged=false}};
        const string Instructions="Use input_status first. Verify the target and foreground state. Get explicit user authorization before sending one input. Never replay failed or uncertain actions, switch tasks, close a game, select another target or attempt to bypass restrictions.";
        static object IntProp(int min,int max,string d){return new{type="integer",minimum=min,maximum=max,description=d};}
        static object Choice(string[] values){return new{type="string",@enum=values};}
        static object Tool(string name,string description,Map properties,params string[] required) {
            bool status=name=="input_status";
            var props=new Map();
            var req=new List<string>();
            if(!status){props.Add("session",new{type="string",pattern="^[0-9a-f]{32}$",description="Exact current session from input_status. Check the selected target first."});req.Add("session");}
            foreach(var q in properties)props.Add(q.Key,q.Value);
            req.AddRange(required);
            return new{name=name,description=description,
                inputSchema=new{type="object",properties=props,required=req.ToArray(),additionalProperties=false},
                annotations=new{readOnlyHint=status,destructiveHint=!status && name!="release_all",
                    idempotentHint=status||name=="release_all",openWorldHint=false}};
        }
        static readonly object[] tools={
            Tool("input_status","Read selected target, session, sensitivity, focus, and busy state. No input. No screenshot.",new Map()),
            Tool("look","Request one relative mouse movement. Positive dx is right, positive dy is down before optional inversion. User gain applies. Not degrees. No aiming or target detection.",
                new Map{{"dx",IntProp(-640,640,"Horizontal units")},{"dy",IntProp(-640,640,"Vertical units")}},"dx","dy"),
            Tool("key_press","Press one allowlisted game key and release automatically. Space only once per call. Alt+1 to Alt+4 have a 180 ms maximum.",
                new Map{{"key",Choice(ApiKeys.Names)},{"ms",IntProp(40,1800,"Optional hold time, milliseconds")}},"key"),
            Tool("mouse_click","One mouse button press and release in the selected foreground target. No arbitrary coordinates.",
                new Map{{"button",Choice(new[]{"left","right","middle"})},{"ms",IntProp(40,1500,"Optional hold time, milliseconds")}},"button"),
            Tool("wheel","Demo or simulation only. Disabled for game targets. Never use this for camera movement.",
                new Map{{"direction",Choice(new[]{"up","down"})}},"direction"),
            Tool("release_all","Cancel remaining motion and release only buttons held by this session.",new Map())
        };
        static object Error(object id,int code,string message){
            return new{jsonrpc="2.0",id=id,error=new{code=code,message=message}};
        }
        static object Result(object id,object value) {return new{jsonrpc="2.0",id=id,result=value};}
        static Map Complete(bool modern) {
            var m=new Map();
            if(modern){m["resultType"]="complete";m["_meta"]=new Map{{Prefix+"serverInfo",info}};}
            return m;
        }
        static object Mcp(string line) {
            Map request;
            try{request=Wire.Parse(line);}catch{return Error(null,-32700,"Parse error");}
            object id=Wire.Get(request,"id");
            var method=Wire.Str(request,"method");
            if(Wire.Str(request,"jsonrpc")!="2.0" || String.IsNullOrEmpty(method))return Error(null,-32600,"Invalid Request");
            if(!request.ContainsKey("id")){
                if(method=="notifications/initialized" && initialized)ready=true;
                return null;
            }
            if(!(id is string || id is int || id is long))return Error(null,-32600,"Invalid request id");
            var p=Wire.Obj(request,"params")??new Map();
            var meta=Wire.Obj(p,"_meta");var v=Wire.Str(meta,Prefix+"protocolVersion");
            bool modern=v==Modern;
            if(v!=null && !modern)return new{jsonrpc="2.0",id=id,error=new{code=-32022,message="Unsupported protocol version",
                data=new{supported=new[]{Modern,Legacy},requested=v}}};
            if(modern && (Wire.Obj(meta,Prefix+"clientInfo")==null || Wire.Obj(meta,Prefix+"clientCapabilities")==null))
                return Error(id,-32602,"Missing client metadata");
            if(method=="initialize") {
                string version=Wire.Str(p,"protocolVersion");
                if(version==null)return Error(id,-32602,"Missing protocolVersion");
                initialized=true;ready=false;
                return Result(id,new{protocolVersion=LegacyVersions.Contains(version)?version:Legacy,
                    capabilities=caps,serverInfo=info,instructions=Instructions});
            }
            var result=Complete(modern);
            if(method=="server/discover" && modern) {
                result["supportedVersions"]=new[]{Modern}.Concat(LegacyVersions).ToArray();
                result["capabilities"]=caps;result["instructions"]=Instructions;
                result["ttlMs"]=60000;result["cacheScope"]="private";
                return Result(id,result);
            }
            if(method=="ping")return Result(id,result);
            if(!ready && !modern)return Error(id,-32002,"Initialize first");
            if(method=="tools/list"){
                result["tools"]=tools;
                if(modern){result["ttlMs"]=60000;result["cacheScope"]="private";}
                return Result(id,result);
            }
            if(method!="tools/call")return Error(id,-32601,"Method not found");
            string name=Wire.Str(p,"name");
            if(!ApiKeys.Tools.Contains(name))return Error(id,-32602,"Unknown tool");
            var a=Wire.Obj(p,"arguments");
            if(p.ContainsKey("arguments") && a==null)return Error(id,-32602,"Expected an arguments object");
            string answer=LocalPipe.Call(pipe,Wire.Request(name,a??new Map()));
            var data=Wire.Parse(answer);
            result["isError"]=!Object.Equals(Wire.Get(data,"ok"),true);
            result["content"]=new[]{new{type="text",text=answer}};
            result["structuredContent"]=data;
            return Result(id,result);
        }
        static string BoundedLine(TextReader r) {
            var b=new StringBuilder();int c;
            while((c=r.Read())!=-1 && c!='\n'){
                if(b.Length>=32768)throw new InvalidDataException();
                if(c!='\r')b.Append((char)c);
            }
            return c<0 && b.Length==0?null:b.ToString();
        }
        static int Main(string[] argv){
            Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
            // Dedicated simulation namespace. This selector cannot be used for a production pipe name.
            if(argv.Length>=2 && argv[0]=="--test-channel") {
                Guid tag;
                if(!Guid.TryParseExact(argv[1],"N",out tag))return 2;
                pipe="InputDeck_Simulation_"+tag.ToString("N");argv=argv.Skip(2).ToArray();
            }
            if(argv.Length==1 && argv[0]=="--mcp") {
                using(var r=new StreamReader(Console.OpenStandardInput(),Wire.Utf,false))
                using(var w=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){NewLine="\n",AutoFlush=true}){
                    try{
                        string line;while((line=BoundedLine(r))!=null) {
                            if(String.IsNullOrWhiteSpace(line))continue;
                            object reply;
                            try{reply=Mcp(line);}catch{reply=Error(null,-32603,"Internal error. Do not replay the action.");}
                            if(reply!=null)w.WriteLine(Wire.Stringify(reply));
                        }
                    } catch(IOException){return 0;} catch(Exception){return 3;}
                }
                return 0;
            }
            if(argv.Length==1 && argv[0]=="status")argv=new[]{"input_status"};
            if(argv.Length<1||argv.Length>2||!ApiKeys.Tools.Contains(argv[0])) {
                Console.Error.WriteLine("本机接口 2.0  |  --mcp  /  status  /  <工具名> <JSON 对象>");
                Console.Error.WriteLine(String.Join("  ",ApiKeys.Tools));return 2;
            }
            try{
                var arg=argv.Length==1?new Map():Wire.Parse(argv[1]);
                string answer=LocalPipe.Call(pipe,Wire.Request(argv[0],arg));
                Console.WriteLine(answer);
                return Object.Equals(Wire.Get(Wire.Parse(answer),"ok"),true)?0:1;
            }catch{Console.WriteLine(Wire.Deny("INVALID","参数应为一个 JSON 对象。"));return 2;}
        }
    }
}
