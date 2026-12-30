using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Diagnostics;

namespace InputDeck {
    // Only enabled by the explicit diagnosis choice. Always create a unique file, never
    // overwrite or append to a path somebody else supplied, even when the game requires elevation.
    internal sealed class SessionLog:IDisposable {
        StreamWriter output;
        public string FilePath {get;private set;}
        public bool Good {get{return output!=null;}}
        public SessionLog(string directory,bool game=false) {
            try{
                if(!Directory.Exists(directory))Directory.CreateDirectory(directory);
                var dest=new DirectoryInfo(directory);
                for(var p=dest;p!=null;p=p.Parent){
                    if((p.Attributes&FileAttributes.ReparsePoint)!=0)return;
                }
                FilePath=Path.Combine(directory,(game?"原神视角诊断_":"按住诊断_")+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N").Substring(0,8)+".txt");
                var file=new FileStream(FilePath,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
                output=new StreamWriter(file,new UTF8Encoding(true)){AutoFlush=true};
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public void Write(long elapsed,string msg){
            if(output==null)return;
            try{output.WriteLine("[{0,6} ms] {1}",elapsed,msg);}
            catch(IOException){Dispose();}catch(UnauthorizedAccessException){Dispose();}
        }
        public void Dispose(){if(output!=null){try{output.Dispose();}catch(IOException){}output=null;}}
    }
    internal sealed class DemoWindow:CanvasForm {
        public const int W=720,H=668;
        public int XTotal,YTotal,RawCount,WheelUp,WheelDown;
        public int LeftCount,RightCount,MidCount,KeyDowns,KeyUps,Spaces;
        public int LReleases,RReleases,MReleases;
        public bool Bound;
        public readonly HashSet<int> Pressed=new HashSet<int>();
        public readonly List<Point> Moves=new List<Point>();
        public readonly List<string> Seen=new List<string>();
        public readonly List<string> Transitions=new List<string>();
        string lastKey="—",lastButton="—", lastWheel="—";
        string lastTurn="等待输入";
        HoldStats audit;
        long auditAt;
        int baselineX,baselineY,baselinePackets,atQuiet=-1;
        string lastHold="";
        public void StartHold(HoldStats h) {
            if(audit!=null)AuditHold(true);
            baselineX=XTotal;baselineY=YTotal;baselinePackets=RawCount;
            lastHold="";Log("按住开始 / "+h.Direction);
        }
        public void UpdateHold(HoldStats h) {
            lastTurn=h.Direction+"   "+h.Ms+" ms   ·   "+h.Packets+" 包";
            Invalidate(At(20,370,675,58));
        }
        public void FinishHold(HoldStats h){
            audit=h;auditAt=clock.ElapsedMilliseconds;atQuiet=-1;
            lastTurn=h.Direction+"  "+h.Ms+" ms   "+(h.HighSamples==0?"仅点按":h.Reason);
            Invalidate();
        }
        public void AuditHold(bool interrupt=false) {
            if(audit==null)return;
            long gap=clock.ElapsedMilliseconds-auditAt;
            if(atQuiet<0&&gap>=60)atQuiet=RawCount;
            if(gap<360 && !interrupt)return;
            int after=atQuiet<0?-1:RawCount-atQuiet, dx=XTotal-baselineX,dy=YTotal-baselineY;
            bool stable=!interrupt&&after==0;
            lastHold=String.Format("实收 Δx {0}，Δy {1}    ·    {2}",dx,dy,interrupt?"观察被打断":stable?"松开后计数稳定":"请复查停止状态");
            Log(String.Format("按住结果 / 方向={0} 按下采样={1} 持续={2}ms 结束={3} 发送=({4},{5}) 收到=({6},{7}) 包={8} 释放后60至360ms新增={9}",
                audit.Direction,audit.HighSamples,audit.Ms,audit.Reason,audit.X,audit.Y,dx,dy,RawCount-baselinePackets,interrupt?"未完整观察":after.ToString()));
            audit=null;Invalidate();
        }
        int startX,startY;
        bool inMotion;
        readonly bool record;
        public bool Recording {get{return record;}}
        SessionLog diagnostic;
        public bool OfflinePreview {get;set;}
        readonly Stopwatch clock=Stopwatch.StartNew();
        public Action EndSession=delegate{};
        public Action TogglePanel=delegate{};
        DeckButton showPanel;
        string gain="1.5×", api="接口关", hotError="";
        bool panelHidden=true;
        public void Hud(bool hidden,string multiplier,string access,string issue) {
            panelHidden=hidden;gain=multiplier;api=access;hotError=issue;
            if(showPanel!=null)showPanel.Text=hidden?"显示面板  F9":"隐藏面板  F9";
            Invalidate();
        }
        public DemoWindow(float z,bool save):base(W,H,z,"Skydive 键鼠助手 · 本地测试台") {
            record=save;
            Add(26,600,150,42,"清零",Tone.Plain,Reset);
            showPanel=Add(255,600,207,42,"显示面板  F9",Tone.Teal,delegate {TogglePanel();});
            Add(535,600,158,42,"结束测试",Tone.Muted,delegate {EndSession();});
            MinimizeBox=false;
        }
        public void Reset() {
            XTotal=YTotal=RawCount=WheelUp=WheelDown=LeftCount=RightCount=MidCount=0;
            KeyDowns=KeyUps=Spaces=LReleases=RReleases=MReleases=0;
            audit=null;lastHold="";inMotion=false; startX=startY=0; Moves.Clear(); Seen.Clear(); Transitions.Clear(); Pressed.Clear();
            lastKey=lastButton=lastWheel="—";lastTurn="等待输入";Log("计数清零");Invalidate();
        }
        public void Log(string msg) {
            if(record && diagnostic!=null)diagnostic.Write(clock.ElapsedMilliseconds,msg);
        }
        public void Plan(Command c,string source) {
            Log("操作 / "+source+" / "+c.Label);
            if(c.Kind==Kind.Move){AuditHold(true);lastHold="";startX=XTotal;startY=YTotal;inMotion=true;}
        }
        public void EndMove() {
            if(!inMotion)return; inMotion=false;
            lastTurn=String.Format("Δx  {0:+#;-#;0}     Δy  {1:+#;-#;0}",XTotal-startX,YTotal-startY);
            Log("WM_INPUT 合计 / "+lastTurn);Invalidate();
        }
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            if(OfflinePreview)return;
            if(record&&diagnostic==null)diagnostic=new SessionLog(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"验证"));
            Bound=Win.RawDevice(Handle,true);
            Log("本地测试台 / "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" / Raw Input 注册 "+Bound);
            Invalidate();
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            if(e.Cancel)return;
            AuditHold(true);
            if(Bound)Win.RawDevice(Handle,false);Bound=false;
            Log(String.Format("结束 / WM_INPUT {0} 包 / 左 {1} 右 {2} / 上滚 {3} 下滚 {4} / 空格 {5}",RawCount,LeftCount,RightCount,WheelUp,WheelDown,Spaces));
        }
        protected override void Dispose(bool disposing){
            if(disposing && diagnostic!=null){diagnostic.Dispose();diagnostic=null;}
            base.Dispose(disposing);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==Win.Raw && Bound) {
                Win.RawPacket p;
                if(Win.ReadMouse(m.LParam,out p) && p.mouse.extra==Win.Mark && (p.mouse.flags&1)==0 &&
                    (p.mouse.x!=0 || p.mouse.y!=0)) {
                    XTotal+=p.mouse.x;YTotal+=p.mouse.y;RawCount++;
                    if(Moves.Count<2048)Moves.Add(new Point(p.mouse.x,p.mouse.y));
                    // A local mouse-look target often recenters the cursor. Never touch another window here.
                    if(Win.GetForegroundWindow()==Handle) {
                        Point center=PointToScreen(new Point(ClientSize.Width/2,ClientSize.Height/2));
                        if(Win.GetAncestor(Win.WindowFromPoint(center),2)==Handle)Win.SetCursorPos(center.X,center.Y);
                    }
                    Invalidate(At(20,72,680,355));
                }
            }
            if(((m.Msg>=0x100 && m.Msg<=0x105) || (m.Msg>=0x201 && m.Msg<=0x20a)) &&
                Win.GetMessageExtraInfo().ToInt64()==Win.Mark) {
                string eventName=null;
                if(m.Msg==0x100||m.Msg==0x104||m.Msg==0x101||m.Msg==0x105) {
                    int vk=(int)m.WParam;
                    string key=((Keys)vk).ToString();
                    if(key.Length==2 && key[0]=='D' && Char.IsDigit(key[1]))key=key.Substring(1);
                    if(key=="ShiftKey")key="Shift";
                    if(key=="ControlKey")key="Ctrl";
                    if(key=="Menu")key="Alt";
                    if(m.Msg==0x100 || m.Msg==0x104) {
                        lastKey=key;KeyDowns++;Pressed.Add(vk);
                        if(vk==(int)Keys.Space)Spaces++;
                        eventName=key+" 按下";Seen.Add(key);
                    } else { KeyUps++;Pressed.Remove(vk);eventName=key+" 松开"; }
                    // Do not let the demo trigger a window menu on simulated Alt or F10.
                    if(m.Msg==0x104 || m.Msg==0x105) {
                        AddEvent(eventName);m.Result=IntPtr.Zero;return;
                    }
                } else {
                    switch(m.Msg) {
                        case 0x201:case 0x203:LeftCount++;lastButton="左键";eventName="左键 按下";break;
                        case 0x202:LReleases++;eventName="左键 松开";break;
                        case 0x204:case 0x206:RightCount++;lastButton="右键";eventName="右键 按下";break;
                        case 0x205:RReleases++;eventName="右键 松开";break;
                        case 0x207:case 0x209:MidCount++;lastButton="中键";eventName="中键 按下";break;
                        case 0x208:MReleases++;eventName="中键 松开";break;
                        case 0x20a:
                        short d=(short)((long)m.WParam>>16);
                        if(d>0)WheelUp++;else WheelDown++;
                        lastWheel=d>0?"上滚":"下滚";eventName="滚轮 "+d; break;
                    }
                }
                if(eventName!=null)AddEvent(eventName);
            }
            base.WndProc(ref m);
        }
        void AddEvent(string e) {
            if(Transitions.Count>=256)Transitions.RemoveAt(0);Transitions.Add(e);
            Log("窗口收到 / "+e);Invalidate(At(0,414,W,240));
        }
        static float Wrap(double n) {return (float)(((n%360)+540)%360-180);}
        static float Ridge(double a,int layer) {
            return (float)(Math.Sin(a*3+layer*1.9)*28+Math.Sin(a*9+layer)*17+
                Math.Sin(a*23+layer*1.7)*8+Math.Sin(a*47)*3+Math.Cos(a*73+layer)*2);
        }
        void Horizon(Graphics g) {
            var state=g.Save(); g.TranslateTransform(26,83);
            const int w=668,h=285;
            using(var path=Ink.Shape(0,0,w,h,16))g.SetClip(path);
            using(var brush=new LinearGradientBrush(new Rectangle(0,0,w,h),Ink.C(0x14233F),Ink.C(0x5188A0),90f))
                g.FillRectangle(brush,0,0,w,h);
            float yaw=Wrap(XTotal*.135); float pitch=(float)Math.Max(-60,Math.Min(60,-YTotal*.135));
            float horizon=160+pitch*1.7f;
            var rand=new Random(482);
            for(int i=0;i<290;i++) {
                float x=w/2+Wrap(rand.NextDouble()*360-yaw)*6;
                float y=(float)(rand.NextDouble()*160+horizon-212);
                if(x>=0 && x<w)Ink.Dot(g,Ink.Fade(Ink.White,rand.Next(60,200)),x,y,(float)rand.NextDouble()+.4f);
            }
            float moon=w/2+Wrap(32-yaw)*6;
            for(int i=7;i>0;i--)Ink.Dot(g,Ink.Fade(Ink.Amber,8),moon,horizon-79,17+i*5);
            Ink.Dot(g,Ink.C(0xFFE1A2),moon,horizon-79,16);
            Color[] colors={Ink.C(0x425F81),Ink.C(0x284969),Ink.C(0x192E4C)};
            for(int k=0;k<3;k++) {
                var ridge=new List<PointF>(); ridge.Add(new PointF(0,h));
                for(int i=0;i<=w+4;i+=3) {
                    double angle=(yaw+(i-w/2)/6.0)*Math.PI/180;
                    ridge.Add(new PointF(i,horizon-28+k*25+Ridge(angle,k)));
                }
                ridge.Add(new PointF(w,h));
                using(var b=new SolidBrush(colors[k]))g.FillPolygon(b,ridge.ToArray());
            }
            float floor=Math.Max(130,Math.Min(275,horizon+44));
            using(var b=new LinearGradientBrush(new RectangleF(0,floor,w,h-floor+1),Ink.C(0x163851),Ink.C(0x0D1B32),90f))
                g.FillRectangle(b,0,floor,w,h-floor+1);
            for(int i=0;i<17;i++) {
                float y=floor+(float)(Math.Pow(i/16.0,2)*(h-floor));
                Ink.LineTo(g,Ink.Fade(Ink.Mint,30),0,y,w,y);
            }
            for(int i=0;i<36;i++){
                float x=w/2+Wrap(i*10-yaw)*6;
                Ink.LineTo(g,Ink.Fade(Ink.Mint,35),x,floor,w/2+(x-w/2)*2.4f,h);
            }
            for(int i=0;i<12;i++){
                float x=w/2+Wrap(i*30-yaw)*6; if(x< -45 || x>w+45)continue;
                float y=horizon-20;
                Ink.LineTo(g,Ink.Fade(Ink.White,135),x,y,x,floor,1.5f);
                Ink.Box(g,i==0?Ink.Mint:Ink.C(0xCBD4EA),x-21,y-17,42,26,6);
                Ink.Mid(g,(i*30)+"°",x-21,y-17,42,26,12,Ink.Deep,true);
            }
            Ink.Box(g,Ink.Fade(Ink.Base,155),0,0,w,42,0);
            for(int i=0;i<72;i++){
                float x=w/2+Wrap(i*5-yaw)*6; if(x<0 || x>w)continue;
                Ink.LineTo(g,Ink.Fade(Ink.White,140),x,40,x,i%3==0?30:35);
                if(i%3==0)Ink.Mid(g,(i*5).ToString(),x-20,4,40,24,12,Ink.White,true);
            }
            Ink.LineTo(g,Ink.Mint,w/2,29,w/2,45,2);
            float cx=w/2,cy=h/2;
            using(var pen=new Pen(Ink.Fade(Ink.White,190),1.6f))g.DrawEllipse(pen,cx-12,cy-12,24,24);
            foreach(int v in new[]{-1,1}){
                Ink.LineTo(g,Ink.White,cx+v*7,cy,cx+v*20,cy,2);Ink.LineTo(g,Ink.White,cx,cy+v*7,cx,cy+v*20,2);
            }
            Ink.Dot(g,Ink.Mint,cx,cy,2.5f);
            Ink.Box(g,Ink.Fade(Ink.Base,210),14,242,263,30,8);
            Ink.Mid(g,String.Format("演示角度     水平 {0:+0.0;-0.0;0}°     俯仰 {1:+0.0;-0.0;0}°",yaw,pitch),14,242,263,30,13,Ink.White,true);
            g.Restore(state);
        }
        void Metric(Graphics g,int x,string name,string value,string hint,Color c) {
            Ink.Box(g,Ink.Card,x,435,216,114,12);
            Ink.Text(g,name,x+15,446,190,24,13,Ink.Dim);
            Ink.Text(g,value,x+14,467,190,42,23,c,true);
            Ink.Text(g,hint,x+15,508,195,28,13,Ink.Dim);
        }
        protected override void Render(Graphics g) {
            Ink.Mark(g,26,22,41);
            Ink.Text(g,"本地测试台",80,18,260,33,22,Ink.White,true);
            var state=record?(diagnostic!=null && diagnostic.Good?"诊断保存中":"只显示，写入失败"):"未连接游戏";
            Ink.Text(g,state+"   /   灵敏度 "+gain+"   /   "+api+"   /   F8 结束",81,46,445,22,13,Ink.Dim);
            Ink.Dot(g,Bound?Ink.Mint:Ink.Rose,558,42,4);
            Ink.Text(g,Bound?"原始输入就绪":"注册失败",570,26,136,32,14,Bound?Ink.Mint:Ink.Rose,true);
            Horizon(g);
            Ink.Text(g,"最近转向",26,375,90,46,14,Ink.Dim,true);
            Ink.Text(g,lastTurn,113,375,300,46,17,Ink.Mint,true);
            Ink.Text(g,"WM_INPUT    "+RawCount+" 包",420,375,270,46,14,Ink.Dim,false,StringAlignment.Far);
            Metric(g,26,"键盘",lastKey,"空格 "+Spaces+" 次   ·   松开 "+KeyUps+" 次",Ink.Mint);
            Metric(g,252,"上次鼠标点击",lastButton,"左 "+LeftCount+"    右 "+RightCount+"    中 "+MidCount,Ink.Purple);
            Metric(g,478,"滚轮",lastWheel,"上滚 "+WheelUp+" 格    下滚 "+WheelDown+" 格",Ink.Amber);
            string hint=panelHidden?"视角用 ← → ↑ ↓ 或小键盘 4 / 6 / 8 / 2    ·    [ ] 才是鼠标左右键    ·    滚轮留给游戏":
                "拖动右侧滑动区，松开后观察水平角度。演示角度只供测试。";
            if(lastHold.Length>0)hint=lastHold;
            Ink.Text(g,hotError==""?hint:hotError,26,553,667,39,14,hotError==""?Ink.Dim:Ink.Amber);
        }
    }
}
