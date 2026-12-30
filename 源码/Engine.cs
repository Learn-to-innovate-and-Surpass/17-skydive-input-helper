using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace InputDeck {
    internal sealed class KeyDef {
        public readonly string Name;
        public readonly Keys Virtual;
        public readonly ushort Scan;
        public readonly bool Extended;
        public KeyDef(string n, Keys v, int s, bool ext=false) {Name=n; Virtual=v; Scan=(ushort)s; Extended=ext;}
        public static readonly Dictionary<string,KeyDef> All=Build();
        static Dictionary<string,KeyDef> Build() {
            var keys=new Dictionary<string,KeyDef>(StringComparer.OrdinalIgnoreCase);
            int[] codes={0x1e,0x30,0x2e,0x20,0x12,0x21,0x22,0x23,0x17,0x24,0x25,0x26,0x32,
                         0x31,0x18,0x19,0x10,0x13,0x1f,0x14,0x16,0x2f,0x11,0x2d,0x15,0x2c};
            for(int i=0;i<26;i++) {
                string n=((char)('A'+i)).ToString(); keys.Add(n,new KeyDef(n,Keys.A+i,codes[i]));
            }
            for(int i=0;i<10;i++) {
                string n=i.ToString();keys.Add(n,new KeyDef(n,Keys.D0+i,i==0?11:i+1));
            }
            for(int i=1;i<=12;i++) {
                string n="F"+i;keys.Add(n,new KeyDef(n,Keys.F1+i-1,i<=10?0x3a+i:0x57+i-11));
            }
            keys.Add("Space",new KeyDef("Space",Keys.Space,0x39));
            keys.Add("Shift",new KeyDef("Shift",Keys.LShiftKey,0x2a));
            keys.Add("Ctrl",new KeyDef("Ctrl",Keys.LControlKey,0x1d));
            keys.Add("Alt",new KeyDef("Alt",Keys.LMenu,0x38));
            keys.Add("Tab",new KeyDef("Tab",Keys.Tab,0x0f));
            keys.Add("Enter",new KeyDef("Enter",Keys.Return,0x1c));
            keys.Add("Left",new KeyDef("Left",Keys.Left,0x4b,true));
            keys.Add("Right",new KeyDef("Right",Keys.Right,0x4d,true));
            keys.Add("Up",new KeyDef("Up",Keys.Up,0x48,true));
            keys.Add("Down",new KeyDef("Down",Keys.Down,0x50,true));
            return keys;
        }
    }
    internal sealed class Profile {
        public static readonly double[] Gains={.25,.5,.75,1,1.25,1.5,2,2.5,3,4,5,6,8};
        public const int DefaultGain=5;
        public static readonly int[] Holds={200,500,1000,1800};
        public static readonly int[] Clicks={80,350,800,1500};
        public int GainIndex=DefaultGain, HoldIndex=1, ClickIndex=0;
        public bool InvertY=false, Shortcuts=true, Hidden=true, ApiEnabled=false;
        public double Gain {get{return Gains[GainIndex];}}
        public int Hold {get{return Holds[HoldIndex];}}
        public int Click {get{return Clicks[ClickIndex];}}
        public string GainLabel { get{return Gain.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture)+"×";} }
        public Point Scale(int x,int y) {
            return new Point(Limit(x*Gain),Limit(y*Gain*(InvertY?-1:1)));
        }
        static int Limit(double d) {return (int)Math.Round(Math.Max(-960,Math.Min(d,960)),MidpointRounding.AwayFromZero);}
    }
    internal sealed class Motion {
        public readonly Point Total;
        public readonly int Steps;
        int at;
        Point last;
        public Motion(Point delta,int basis=0) {
            Total=delta;
            int magnitude=Math.Max(Math.Abs(delta.X),Math.Abs(delta.Y));
            // Keep the duration tied to the gesture, not the gain. Limit each step at very high gains.
            int span=basis<=0?magnitude:Math.Min(960,basis);
            Steps=Math.Max(1,Math.Min(magnitude,Math.Min(24,Math.Max((magnitude+47)/48,(span+11)/12))));
        }
        public bool Complete { get {return at>=Steps;} }
        public Point Next() {
            if(Complete) return Point.Empty;
            at++;
            var now=new Point((int)Math.Round(Total.X*at/(double)Steps),(int)Math.Round(Total.Y*at/(double)Steps));
            var step=new Point(now.X-last.X,now.Y-last.Y); last=now; return step;
        }
    }
    internal enum Kind { Move, Key, Button, Wheel }
    internal sealed class Command {
        public Kind Kind;
        public string Name;
        public Point Delta;
        public int Duration, Value, Basis;
        public bool Alt;
        public static Command Turn(Point p,int basis=0) {
            return new Command{Kind=Kind.Move,Name="转向",Delta=p,Basis=basis};
        }
        public static Command Key(string key,int ms,bool alt=false) {
            if(!KeyDef.All.ContainsKey(key) || (alt && !(key=="1"||key=="2"||key=="3"||key=="4")))
                throw new ArgumentException("不支持的按键");
            return new Command{Kind=Kind.Key,Name=key,Duration=Math.Min(2000,Math.Max(40,ms)),Alt=alt};
        }
        public static Command Mouse(int button,int ms) {
            if(button<0 || button>2)throw new ArgumentOutOfRangeException();
            return new Command{Kind=Kind.Button,Name=new[]{"鼠标左键","鼠标右键","鼠标中键"}[button],Value=button,Duration=Math.Min(2000,Math.Max(40,ms))};
        }
        public static Command Scroll(int sign) {
            if(sign==0)throw new ArgumentOutOfRangeException();
            return new Command{Kind=Kind.Wheel,Name=sign>0?"上滚":"下滚",Value=sign>0?120:-120};
        }
        public string Label {
            get {
                if(Kind==Kind.Move)return String.Format("位移  {0:+#;-#;0} , {1:+#;-#;0}",Delta.X,Delta.Y);
                if(Kind==Kind.Wheel)return Name+"  1 格";
                return (Alt?"Alt + ":"")+Name+"  "+Duration+" ms";
            }
        }
    }

    internal interface IOutput {
        bool Front {get;}
        bool Down(Keys key);
        bool Prepare(bool turn);
        bool UnderPointer();
        bool Send(Win.Packet packet);
    }
    internal sealed class WindowsOutput:IOutput {
        readonly Target t;
        public WindowsOutput(Target tt){t=tt;}
        public bool Front {get{return t.Front;}}
        public bool Down(Keys key){return Win.Down(key);}
        public Action<string> PointerTrace=delegate{};
        public bool Prepare(bool turn){
            string msg;
            bool ok=t.PreparePointer(turn,out msg);
            PointerTrace(msg);return ok;
        }
        public bool UnderPointer(){return t.PointerInClient();}
        public bool Send(Win.Packet packet){
            if(!t.Demo && packet.type==0 && (packet.data.mouse.flags&Win.Wheel)!=0)return false;
            return Win.Send(packet);
        }
    }
    // Single UI thread. At most one motion in progress, no command script or automatic repeats.
    // Key/button releases are always attempted, even if focus has already left the window.
    internal sealed class Engine {
        sealed class Held {
            public Keys Key; public Win.Packet Release; public long End; public int Retries;
        }
        readonly IOutput output;
        readonly List<Held> held=new List<Held>();
        Motion motion;
        long moveExpiry, nextStep;
        public string Error="";
        public int Active {get{return held.Count;}}
        public bool Moving {get{return motion!=null;}}
        public bool Fault {get;private set;}
        public Action<string> Trace=delegate{};
        readonly bool allowWheel;
        public Engine(IOutput o,bool wheel=true){output=o;allowWheel=wheel;}
        bool Owns(Keys v) {return held.Exists(h=>h.Key==v);}
        bool ModifiersDown() {
            foreach(Keys k in new[]{Keys.LMenu,Keys.RMenu,Keys.LControlKey,Keys.RControlKey,Keys.LShiftKey,Keys.RShiftKey,Keys.LWin,Keys.RWin}) {
                if(output.Down(k) || Owns(k))return true;
            }
            return false;
        }
        bool Fail(string text) {Error=text; Trace("拒绝  "+text);return false;}
        bool GuardSend(Win.Packet p) {
            if(!output.Front)return Fail("目标不在前台");
            if(!output.Send(p))return Fail("Windows 拒绝输入，请检查权限");
            return true;
        }
        bool Press(Keys k,Win.Packet down,Win.Packet up,long end) {
            if(Owns(k) || output.Down(k))return Fail("该键已按下");
            if(!GuardSend(down))return false;
            held.Add(new Held{Key=k,Release=up,End=end});
            return true;
        }
        bool PressKey(KeyDef k,long end) {
            return Press(k.Virtual,Win.KeyEvent(k,false),Win.KeyEvent(k,true),end);
        }
        public bool Start(Command c,long now) {
            Error="";
            if(c.Kind==Kind.Wheel && !allowWheel)return Fail("游戏滚轮保留原生用途");
            if(Fault)return Fail("已停用，请检查按键是否松开");
            if(!output.Front)return Fail("请先回到目标窗口");
            if(output.Down(Keys.Escape))return Fail("已取消");
            if(ModifiersDown())return Fail("请先松开修饰键");
            if(c.Kind==Kind.Key) {
                if(c.Name=="Alt" && held.Count>0)return Fail("请先松开其他按键");
                if(c.Alt) {
                    if(held.Count>0 || output.Down(Keys.Tab) || output.Down(Keys.F4))return Fail("请先松开其他按键");
                    if(!PressKey(KeyDef.All["Alt"],now+c.Duration))return false;
                }
                if(!PressKey(KeyDef.All[c.Name],now+c.Duration)) {
                    if(c.Alt)Cancel();
                    return false;
                }
            } else {
                bool turn=c.Kind==Kind.Move;
                if(turn && (c.Delta.IsEmpty || Math.Abs((long)c.Delta.X)>960 || Math.Abs((long)c.Delta.Y)>960))
                    return Fail("位移无效");
                if(turn && motion!=null)return Fail("上次转向尚未结束");
                if(!output.Prepare(turn) || !output.UnderPointer())return Fail("请让目标窗口中心露出");
                if(turn) {
                    motion=new Motion(c.Delta,c.Basis); moveExpiry=now+800; nextStep=now;
                } else if(c.Kind==Kind.Wheel) {
                    if(!GuardSend(Win.MouseEvent(Win.Wheel,0,0,c.Value)))return false;
                } else {
                    uint down=c.Value==0?Win.LDown:c.Value==1?Win.RDown:Win.MDown;
                    Keys key=c.Value==0?Keys.LButton:c.Value==1?Keys.RButton:Keys.MButton;
                    if(!Press(key,Win.MouseEvent(down,0,0,0),Win.MouseEvent(down<<1,0,0,0),now+c.Duration))return false;
                }
            }
            Trace("开始  "+c.Label);
            return true;
        }
        void Release(long now,bool all) {
            for(int i=held.Count-1;i>=0;i--) {
                Held h=held[i]; if(!all && h.End>now)continue;
                if(output.Send(h.Release)){
                    if(h.Key==Keys.LButton || h.Key==Keys.RButton || h.Key==Keys.MButton)Trace("已发鼠标抬起 "+h.Key);
                    held.RemoveAt(i);continue;
                }
                // A blocked key-up is reported, never silently ignored.
                h.End=0; h.Retries++;
                if(h.Retries>=4) {Fault=true; Error="释放失败，请手动松开按键";held.RemoveAt(i);Trace(Error);}
            }
        }
        public void Tick(long now) {
            if(!output.Front || output.Down(Keys.Escape) || Fault){Cancel();return;}
            Release(now,false);
            if(motion==null || now<nextStep || Fault)return;
            if(ModifiersDown()){motion=null;Fail("分段位移取消，修饰键按住");return;}
            if(now>moveExpiry || !output.UnderPointer()) {
                motion=null; Fail("转向中止，目标超时或被遮挡");return;
            }
            Point d=motion.Next();
            if(!GuardSend(Win.MouseEvent(Win.Move|Win.NoCoalesce,d.X,d.Y,0))) {Cancel();return;}
            nextStep=now+7;
            if(motion.Complete){
                Trace("分段位移提交完毕 dx="+motion.Total.X+" dy="+motion.Total.Y+" 包="+motion.Steps);
                motion=null;
            }
        }
        public void CancelMotion(){motion=null;}
        public bool Immediate(int dx,int dy){
            Error="";
            if(Fault || Math.Abs((long)dx)>180 || Math.Abs((long)dy)>180 || (dx==0&&dy==0))return false;
            return GuardSend(Win.MouseEvent(Win.Move|Win.NoCoalesce,dx,dy,0));
        }
        public void Cancel(){motion=null;Release(0,true);}
        public void Dispose(){for(int i=0;i<4;i++)Cancel();}
    }
}
