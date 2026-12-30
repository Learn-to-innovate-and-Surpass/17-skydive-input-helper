#if TESTS
using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.IO.Pipes;
namespace InputDeck {
    internal static class Simulator {
        sealed class Sink:IOutput {
            public bool Front {get{return true;}}
            public bool Down(Keys key){return false;}
            public bool Prepare(bool turn){return true;}
            public bool UnderPointer(){return true;}
            public int X,Y,N,KeyDowns,KeyUps,Clicks,Releases,Delta,LastScan,LastButton;
            public bool Send(Win.Packet p){
                if(p.type==1){
                    LastScan=p.data.keyboard.scan;
                    if((p.data.keyboard.flags&Win.KeyUp)!=0)KeyUps++;else KeyDowns++;
                } else {
                    var m=p.data.mouse;
                    if((m.flags&Win.Move)!=0){X+=m.dx;Y+=m.dy;N++;}
                    if((m.flags&Win.Wheel)!=0)Delta+=(int)m.data;
                    if((m.flags&(Win.LDown|Win.RDown|Win.MDown))!=0){Clicks++;LastButton=(int)m.flags;}
                    if((m.flags&(Win.LUp|Win.RUp|Win.MUp))!=0)Releases++;
                }
                return true;
            }
        }
        public static void Run(string id) {
            Guid tag;if(!Guid.TryParseExact(id,"N",out tag))return;
            var sink=new Sink();var e=new Engine(sink);var p=new Profile();long time=0;
            bool front=true;
            var api=new LocalApi("simulation",p,e,()=>front,()=>e.Moving||e.Active>0,delegate(Command c){
                if(!e.Start(c,time))return false;
                for(int i=0;i<220 && (e.Moving || e.Active>0);i++){time+=10;e.Tick(time);}
                return true;
            },e.Cancel,true);
            string name="InputDeck_Simulation_"+tag.ToString("N");
            using(var pipe=new PipeHost(name,delegate(string json){
                string value=api.Handle(json);
                var map=Wire.Parse(value);
                map["capture"]=new{dx=sink.X,dy=sink.Y,packets=sink.N,downs=sink.KeyDowns,ups=sink.KeyUps,
                    clicks=sink.Clicks,releases=sink.Releases,wheel=sink.Delta,scan=sink.LastScan,button=sink.LastButton};
                return Wire.Stringify(map);
            })) {
                using(var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true})
                using(var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false))) {
                    output.WriteLine("READY");
                    var watch=Stopwatch.StartNew();
                    while(watch.ElapsedMilliseconds<90000 && pipe.Running){
                        var read=input.ReadLineAsync();
                        if(!read.Wait(60000))break;
                        var v=read.Result;
                        if(v==null||v=="stop")break;
                        if(v=="background")front=false;
                        if(v=="foreground")front=true;
                        output.WriteLine(front?"FRONT":"AWAY");
                    }
                    output.WriteLine("STOPPED");
                }
            }
            e.Dispose();
        }
    }
}
#endif
