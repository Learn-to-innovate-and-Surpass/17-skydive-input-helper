#if TESTS
using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Linq;
using System.Runtime.InteropServices;

namespace InputDeck {
    internal static partial class Tests {
        sealed class Fake:IOutput {
            public bool focus=true,covered=false;
            public Keys busy=Keys.None;
            public bool Front {get{return focus;}}
            public HashSet<Keys> pressed=new HashSet<Keys>();
            public bool Down(Keys k){return k==busy || pressed.Contains(k);}
            public bool Prepare(bool turn){return focus&&!covered;}
            public bool UnderPointer(){return !covered;}
            public int sendLimit=999,attempts;
            public List<Win.Packet> list=new List<Win.Packet>();
            public bool Send(Win.Packet packet){if(++attempts>sendLimit)return false;list.Add(packet);return true;}
        }
        static readonly string dir=AppDomain.CurrentDomain.BaseDirectory;
        static StreamWriter log;
        static int pass,fail;
        static void Info(string s) {log.WriteLine(s);}
        static void Expect(bool good,string text) {
            if(good)pass++;else fail++;
            Info((good?"PASS   ":"FAIL   ")+text);
        }
        static void Logic() {
            Expect(Win.PacketSize==40 && Win.HeaderSize==24 && Win.RawSize==48,"x64 INPUT / RAWINPUTHEADER / RAWINPUT 结构尺寸");
            var settings=new Profile();
            Expect(settings.Gain==1.5 && settings.Scale(100,-50)==new Point(150,-75),"默认 1.5×，横滑 100 → 150，上滑 50 → -75");
            settings.InvertY=true;
            Expect(settings.Scale(-100,-50)==new Point(-150,75),"反转 Y 不影响左右方向");
            settings.GainIndex=Profile.Gains.Length-1;
            Expect(settings.Scale(1000,1000)==new Point(960,-960),"极端位移限幅");
            bool sumOk=true,flagOk=true;
            var random=new Random(831);
            for(int i=0;i<12000;i++){
                Point aim=new Point(random.Next(-960,961),random.Next(-960,961));
                var m=new Motion(aim,random.Next(0,361));Point net=new Point();
                while(!m.Complete){Point s=m.Next();net.Offset(s);if(Math.Abs(s.X)>48||Math.Abs(s.Y)>48)sumOk=false;}
                if(net!=aim||m.Steps>24||!m.Next().IsEmpty)sumOk=false;
            }
            Expect(sumOk,"12000 组有符号二维相对位移，分段和与请求一致，最大步幅 48");
            var x1=new Motion(new Point(96,0),96);var x15=new Motion(new Point(144,0),96);
            Expect(x1.Steps==8 && x1.Steps==x15.Steps,"同一次右转 1× 与 1.5× 均为 8 段，增加 50% 位移");
            Fake f=new Fake(); Engine eg=new Engine(f);
            eg.Start(Command.Turn(new Point(144,-60),96),0);
            for(int s=0;s<8;s++)eg.Tick(10*s);
            int x=0,y=0;
            foreach(var ev in f.list){if(ev.type!=0 || ev.data.mouse.flags!=(Win.Move|Win.NoCoalesce))flagOk=false;
                x+=ev.data.mouse.dx;y+=ev.data.mouse.dy;}
            Expect(flagOk && x==144 && y==-60,"仅使用相对 MOUSEEVENTF_MOVE，不发送绝对转向");
            f=new Fake();eg=new Engine(f);f.focus=false;
            Expect(!eg.Start(Command.Mouse(0,80),0)&&!eg.Start(Command.Key("W",500),0)&&
                !eg.Start(Command.Scroll(1),0)&&!eg.Start(Command.Turn(new Point(1,0)),0)&&f.list.Count==0,"非目标前台拒发全部动作");
            f.focus=true;f.covered=true;
            Expect(!eg.Start(Command.Mouse(1,80),0)&&!eg.Start(Command.Scroll(-1),0)&&f.list.Count==0,"指针处被遮挡时不点击、不滚动");
            f.covered=false;f.busy=Keys.W;
            Expect(!eg.Start(Command.Key("W",500),0)&&f.list.Count==0,"已按住的用户按键不接管");
            f.busy=Keys.LWin;
            Expect(!eg.Start(Command.Key("R",60),0)&&f.list.Count==0,"系统修饰键已按下则取消新动作");
            f.busy=Keys.None;eg.Start(Command.Key("W",500),0);eg.Start(Command.Mouse(1,500),0);
            eg.Start(Command.Turn(new Point(-120,30)),0);eg.Tick(5);f.focus=false;eg.Tick(10);
            Expect(eg.Active==0&&!eg.Moving&&f.list.Count==5&&f.list[3].data.mouse.flags==Win.RUp&&
                (f.list[4].data.keyboard.flags&Win.KeyUp)!=0,"失焦取消剩余位移，先后松开右键与 W");
            eg.Tick(20);f.focus=true;eg.Tick(600);
            Expect(f.list.Count==5,"恢复焦点后不重放旧动作");
            f=new Fake();eg=new Engine(f);
            eg.Start(Command.Mouse(0,8000),0);eg.Tick(1999);int held=eg.Active;eg.Tick(2000);
            Expect(held==1&&eg.Active==0&&f.list.Count==2,"鼠标超长按住封顶 2 秒且只发一次按下和抬起");
            f=new Fake();eg=new Engine(f);
            eg.Start(Command.Key("Space",80),0);eg.Tick(25);eg.Tick(90);
            Expect(f.list.Count==2&&f.list[0].data.keyboard.scan==0x39&&f.list[0].data.keyboard.flags==8&&
                f.list[1].data.keyboard.flags==10,"空格按下和松开使用扫描码 0x39，单次不双跳");
            f=new Fake();eg=new Engine(f);
            eg.Start(Command.Key("2",80,true),0);eg.Tick(91);
            Expect(f.list.Count==4 && f.list[0].data.keyboard.scan==0x38 && f.list[1].data.keyboard.scan==3 &&
                f.list[2].data.keyboard.scan==3 && f.list[3].data.keyboard.scan==0x38,"Alt + 2 按顺序按下、逆序释放");
            f=new Fake();eg=new Engine(f); f.busy=Keys.D2;
            bool refused=!eg.Start(Command.Key("2",85,true),0);
            Expect(refused&&f.list.Count==2&&eg.Active==0&&(f.list[1].data.keyboard.flags&2)!=0,"组合键第二键冲突，回滚 Alt");
            f=new Fake();eg=new Engine(f);
            eg.Start(Command.Scroll(1),0);eg.Start(Command.Scroll(-1),0);
            Expect(f.list.Count==2 && (int)f.list[0].data.mouse.data==120 && (int)f.list[1].data.mouse.data==-120,"滚轮正负 120");
            f=new Fake();eg=new Engine(f);eg.Start(Command.Turn(new Point(-240,0)),0);
            eg.Tick(0);f.busy=Keys.Escape;eg.Tick(12);
            Expect(!eg.Moving&&f.list.Count==1,"Esc 中止尚未发出的转向段");
            f=new Fake();eg=new Engine(f);eg.Start(Command.Turn(new Point(-240,0)),0);eg.Tick(999);
            Expect(!eg.Moving&&f.list.Count==0,"过期动作取消，避免卡顿后突然转向");
            f=new Fake();eg=new Engine(f);f.sendLimit=0;
            Expect(!eg.Start(Command.Key("Q",90),0)&&eg.Active==0&&eg.Error.Length>0,"SendInput 失败不会被记为按住");
            f=new Fake();eg=new Engine(f);f.sendLimit=1;eg.Start(Command.Key("E",100),0);eg.Dispose();
            Expect(eg.Fault && f.attempts==5 && !eg.Start(Command.Key("E",80),90),"模拟抬起失败，有限重试后禁用");
            bool rejected=false;
            try{Command.Key("F4",90,true);}catch(ArgumentException){rejected=true;}
            Expect(rejected,"组合键白名单拒绝 Alt + F4");
            string[] available={"A","Z","W","0","1","5","Ctrl","Shift","E","Q","R","F","Space","Tab","X","M","F1","F10"};
            Expect(available.All(k=>KeyDef.All.ContainsKey(k)),"移动、空格、技能和快捷键映射");
            HoldTests();
        }
        static void HoldTests(){
            var p=new Profile();var f=new Fake();var e=new Engine(f);var held=new HoldLook(f,p,e);
            HoldStats done=null;held.Stopped=h=>done=h;
            f.pressed.Add(Keys.Right);held.Trigger(2,0);
            for(int i=10;i<1000;i+=10)held.Tick(i);
            f.pressed.Clear();held.Tick(1000);int n=f.list.Count;
            Expect(!held.Active && done!=null && done.Ms==1000 && done.HighSamples==100 && done.X>=950 && done.X<=975 && done.Y==0,
                   "模拟高位持续 1000 ms / 右转 Δx="+done.X+"  包="+n);
            for(int i=1010;i<=4000;i+=10)held.Tick(i);
            Expect(f.list.Count==n && !e.Moving,"模拟松开后再采样 3 秒，新增 0 包，无延迟队列");
            f.pressed.Add(Keys.Left);held.Trigger(1,4100);
            for(int i=4110;i<4600;i+=10)held.Tick(i);
            f.pressed.Clear();held.Tick(4600);
            Expect(done.Ms==500 && done.X< -475 && done.X> -490 && done.Packets==50,"模拟高位持续 500 ms / 左转 Δx="+done.X+"  包="+done.Packets);
            held.Trigger(8,4900);held.Tick(5000);
            Expect(!held.Active && done.HighSamples==0 && done.Packets==1 && done.Y>0,"仅收到热键通知但无持续按下状态时只移动一步");
            f.pressed.Add(Keys.Up);held.Trigger(4,5200);held.Tick(5220);f.pressed.Add(Keys.Right);held.Trigger(2,5221);held.Tick(5240);
            var diag=f.list.Last().data.mouse;
            Expect(diag.dx>0 && diag.dy<0,"两个方向同时按下，斜向转动");
            f.pressed.Remove(Keys.Up);held.Tick(5260);
            Expect(f.list.Last().data.mouse.dx>0 && f.list.Last().data.mouse.dy==0,"松开一个方向后只保留另一轴");
            f.pressed.Add(Keys.Left);held.Trigger(1,5270);n=f.list.Count;held.Tick(5280);held.Tick(5290);
            Expect(n==f.list.Count,"相反方向抵消，不产生漂移");
            f.pressed.Remove(Keys.Right);held.Tick(5300);
            Expect(f.list.Last().data.mouse.dx<0,"反向释放后继续左转");
            f.focus=false;n=f.list.Count;held.Tick(5320);f.focus=true;held.Tick(5340);held.Trigger(1,5341);
            Expect(!held.Active&&n==f.list.Count,"失焦立即停止，未松开时不自动恢复");
            f.pressed.Clear();held.Tick(5350);f.pressed.Add(Keys.Down);held.Trigger(8,5400);
            f.covered=true;n=f.list.Count;held.Tick(5420);
            Expect(!held.Active && n==f.list.Count,"遮挡时取消持续动作");
            f.covered=false;f.pressed.Clear();held.Tick(5440);f.pressed.Add(Keys.Down);held.Trigger(8,5500);n=f.list.Count;
            held.Tick(6200);Expect(!held.Active && n==f.list.Count,"计时器长时间卡顿时中止，不追赶发送");
            f.pressed.Clear();held.Tick(6210);f.pressed.Add(Keys.Left);held.Trigger(1,6300);n=f.list.Count;
            f.pressed.Add(Keys.Escape);held.Tick(6310);Expect(!held.Active && n==f.list.Count,"持续按键时 Esc 立即停转");
            f.pressed.Clear();held.Tick(6320);p.InvertY=true;f.pressed.Add(Keys.Up);held.Trigger(4,6400);
            Expect(f.list.Last().data.mouse.dy>0,"持续转向同样遵守反转 Y");
            f.pressed.Clear();held.Tick(6440);f.pressed.Add(Keys.Right);held.Trigger(2,6500);
            p.GainIndex=Profile.Gains.Length-1;held.Tick(6530);
            Expect(f.list.Last().data.mouse.dx>120,"按住时改变灵敏度，每帧立即生效");
            n=f.list.Count;held.Cancel(6540,"结束");held.Tick(6560);
            Expect(n==f.list.Count&&!held.Active,"手动取消与接口 release_all 可停止持续位移");
            Expect(p.Hidden && p.Shortcuts && !p.ApiEnabled,"默认收起面板、保持快捷键、关闭程序接口");
            bool scaleTest=true;
            foreach(int tick in new[]{7,10,15,16,20,25,32}) {
                var backend=new Fake();var motor=new Engine(backend);var c=new HoldLook(backend,new Profile(),motor);
                backend.busy=Keys.Right;c.Trigger(2,0);
                for(int j=tick;j<1000;j+=tick)c.Tick(j);
                if(Math.Abs(c.Current.X-960)>27)scaleTest=false;
                backend.busy=Keys.None;c.Tick(1000);if(c.Active)scaleTest=false;
            }
            Expect(scaleTest,"7 至 32 ms 不同时钟间隔下按时间累计，每秒位移相近");
        }
        static ControlDeck deck;
        static Home home;
        static DemoWindow demo;
        static Target t;
        static void CheckFocus(){
            if(!t.Front || deck==null||deck.IsDisposed)throw new InvalidOperationException("目标离开前台，本地测试已安全中止");
        }
        static async Task<bool> Until(Func<bool> ok,int timeout) {
            var sw=Stopwatch.StartNew();do{await Task.Delay(15);if(ok())return true;}while(sw.ElapsedMilliseconds<timeout);return false;
        }
        static async Task Act(string label,int ms=1200) {
            CheckFocus();var b=deck.FindButton(label);
            if(b==null)throw new InvalidOperationException("找不到按钮 "+label);
            b.TestAction();
            bool done=await Until(()=>deck.Idle,ms);await Task.Delay(55);
            if(!done)throw new InvalidOperationException("按钮超时 "+label);
            CheckFocus();
        }
        static void SaveCanvas(Control v,string name) {
            using(var bmp=new Bitmap(v.Width,v.Height)) {
                v.DrawToBitmap(bmp,new Rectangle(0,0,v.Width,v.Height));
                bmp.Save(Path.Combine(dir,name),ImageFormat.Png);
            }
        }
        static void PairImage(){
            using(var a=new Bitmap(demo.Width,demo.Height))
            using(var b=new Bitmap(deck.Width,deck.Height))
            using(var all=new Bitmap(a.Width+b.Width+48,Math.Max(a.Height,b.Height)+32)){
                demo.DrawToBitmap(a,new Rectangle(Point.Empty,a.Size));
                deck.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                using(var g=Graphics.FromImage(all)){
                    g.Clear(Ink.C(0x080E18));g.DrawImageUnscaled(a,16,(all.Height-a.Height)/2);g.DrawImageUnscaled(b,32+a.Width,(all.Height-b.Height)/2);
                }
                all.Save(Path.Combine(dir,"测试台与控制面板.png"),ImageFormat.Png);
            }
        }
        static async Task Real() {
            if(Win.Elevated)throw new InvalidOperationException("请用普通权限执行测试。");
            if(!await Until(()=>Win.GetForegroundWindow()==home.Handle,18000))throw new InvalidOperationException("等待测试台前台超时。");
            await Task.Delay(700);
            if(Win.GetForegroundWindow()!=home.Handle)throw new InvalidOperationException("测试启动前失焦。");
            SaveCanvas(home,"助手主页.png");
            Point previous;Win.GetCursorPos(out previous);
            home.StartDemo(false);
            deck=home.Deck;demo=home.Demo;t=Target.ForDemo(demo);
            try {
                if(!await Until(()=>t.Front && deck.HotCount>0,1900))throw new InvalidOperationException("测试台未就绪。");
                Expect(demo.Bound,"真实 Windows 测试台注册前台原始鼠标");
                Expect(deck.HotCount==25,"25 个会话快捷键注册，实际 "+deck.HotCount);
                await Act("右转");Expect(demo.XTotal==144 && demo.YTotal==0 && demo.RawCount==8,
                    "1.5× 右转实际 WM_INPUT Δx="+demo.XTotal+" Δy="+demo.YTotal+"，共 "+demo.RawCount+" 包");
                await Act("左转");Expect(demo.XTotal==0 && demo.RawCount==16,"反向左转实际 Δx=-144，合计回到零");
                await Act("−");await Act("−");int startCount=demo.RawCount;
                await Act("右转");
                Expect(demo.XTotal==96 && demo.RawCount-startCount==8,"1× 右转实际 Δx="+demo.XTotal+"，共 "+(demo.RawCount-startCount)+" 包");
                await Act("1×");await Act("上看");Expect(demo.YTotal==-84,"点倍率恢复 1.5×，向上实际 Δy="+demo.YTotal);
                await Act("下看");Expect(demo.YTotal==0,"下看实际 Δy=+84");
                await Act("右微调");Expect(demo.XTotal==129,"微调实际 Δx=+33");
                await Act("左大转");Expect(demo.XTotal==-246,"大转实际 Δx=-375");
                await Act("鼠标左键");await Act("鼠标右键");await Act("中键");
                Expect(demo.LeftCount==1 && demo.RightCount==1 && demo.MidCount==1 &&
                    demo.LReleases==1 && demo.RReleases==1 && demo.MReleases==1,
                    "真实下压和抬起，左 "+demo.LeftCount+"/"+demo.LReleases+"，右 "+demo.RightCount+"/"+demo.RReleases+"，中 "+demo.MidCount+"/"+demo.MReleases);
                await Act("上滚");await Act("下滚");
                Expect(demo.WheelUp==1&&demo.WheelDown==1,"WM_MOUSEWHEEL 上下各一格，实际 "+demo.WheelUp+"/"+demo.WheelDown);
                foreach(var k in new[]{"W","A","S","D","E","Q","R","F","Shift","1","4","X"})await Act(k);
                Expect(new[]{"W","A","S","D","E","Q","R","F","Shift","1","4","X"}.All(k=>demo.Seen.Contains(k)),
                    "窗口按键事件 "+String.Join(" ",demo.Seen.ToArray()));
                await Act("空格 · 跳跃 / 滑翔");await Act("空格 · 跳跃 / 滑翔");
                Expect(demo.Spaces==2 && demo.Pressed.Count==0 && demo.KeyDowns==demo.KeyUps,
                    "两次空格分别按下与抬起，累计键盘 "+demo.KeyDowns+"/"+demo.KeyUps);
                await Act("右大转");await Act("上滚");PairImage();
                await Act("切换键盘");await Act("Z");await Act("切换键盘");await Act("Alt + 2");
                Expect(demo.Seen.Contains("Z") && demo.Seen.Contains("Alt") && demo.Seen.Contains("2") && demo.Pressed.Count==0,
                    "更多键盘，Z 与 Alt+2 的按下和抬起");
                await Act("切换键盘");await Act("快捷键  开");Expect(deck.HotCount==2,"关闭快捷键时只保留 F8 / F9");
                await Act("快捷键  关");Expect(deck.HotCount==25,"开启快捷键重新注册");
                deck.ToggleFocus(); await Task.Delay(100);
                Expect(Win.GetForegroundWindow()==deck.Handle,"面板可取回焦点");
                if(Win.GetForegroundWindow()!=deck.Handle)throw new InvalidOperationException("面板取回失败");
                int x=demo.XTotal;
                deck.FindButton("右转").TestAction();await Task.Delay(420);
                Expect(t.Front && demo.XTotal-x==144,"从面板操作后返回测试台，实际位移 +144");
                CheckFocus();deck.FindButton("W").TestAction();await Task.Delay(140);
                bool held=deck.Motor.Active==1;
                deck.ToggleFocus();await Task.Delay(75);
                Expect(held && deck.Motor.Active==0 && !Win.Down(Keys.W),"按住 W 期间取回面板会提前释放");
                if(Win.GetForegroundWindow()==deck.Handle)deck.ToggleFocus();await Task.Delay(75);
                CheckFocus();
                using(var blocker=new Form{Text="测试用非目标窗口",StartPosition=FormStartPosition.CenterScreen,Size=new Size(260,160)}) {
                    blocker.Show();blocker.Activate();await Task.Delay(120);int was=demo.RawCount;
                    bool lost=Win.GetForegroundWindow()==blocker.Handle;
                    if(lost)deck.Turn(96,0);
                    await Task.Delay(150);
                    Expect(lost && deck.HotCount==0 && was==demo.RawCount && deck.Idle,"切到第三个本地窗口后，热键撤销且转向被拦截");
                    blocker.Close();
                }
                await Task.Delay(80);
                if(t.Front) {
                    await Act("右转");Expect(demo.RawCount>0,"重新聚焦后可再次发送新动作");
                }
                Info("本轮输入全部来自测试代码调用面板按钮。未向任何游戏或 Skydive 发出按键。");
            } finally {
                if(t.Front && t.PointerInClient())Win.SetCursorPos(previous.X,previous.Y);
                home.StopSession();Expect(deck.HotCount==0 && deck.Motor.Active==0,"停止后无残留热键和按住状态");
            }
        }
        static void LayoutPreview(CanvasForm f,string file) {
            var size=f.ClientSize;
            using(var bmp=new Bitmap(size.Width,size.Height))
            using(var g=Graphics.FromImage(bmp)){
                g.Clear(f.BackColor);
                f.PaintLayout(g);
                foreach(Control item in f.Controls){
                    using(var face=new Bitmap(item.Width,item.Height)){
                        item.DrawToBitmap(face,new Rectangle(0,0,face.Width,face.Height));
                        g.DrawImageUnscaled(face,item.Left,item.Top);
                    }
                }
                bmp.Save(Path.Combine(dir,file),ImageFormat.Png);
            }
        }
        static void Snapshots(){
            // Render controls to memory only. No window is shown and no OS input device is registered.
            using(var v=new Home()){LayoutPreview(v,"主页布局.png");}
            using(var v=new Home())using(var small=new Compact(v)){LayoutPreview(small,"待机方块.png");}
            using(var d=new DemoWindow(1,false){OfflinePreview=true})
            using(var panel=new ControlDeck(1,new Profile(),null,d)){
                LayoutPreview(panel,"面板布局.png");panel.Shutdown();
            }
        }
        static void Done() {
            Info(String.Format("合计 {0} 项通过，{1} 项失败。",pass,fail));
            log.Dispose();Environment.ExitCode=fail==0?0:1;
        }
        [STAThread]
        public static void Main(string[] args) {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--hotkeys"){
                int failures;var report=KeyMap.Probe(out failures);
                File.WriteAllText(Path.Combine(dir,"Windows热键检查.txt"),report,new UTF8Encoding(true));
                Environment.ExitCode=failures==0?0:1;return;
            }
            if(args.Length==2 && args[0]=="--sim-server"){Simulator.Run(args[1]);return;}
            if(args.Length==1 && args[0]=="--preview"){Snapshots();return;}
            if(args.Length==1 && args[0]=="--hidden"){Hidden();return;}
            bool offline=!(args.Length==1 && args[0]=="--interactive");
            log=new StreamWriter(Path.Combine(dir,offline?"逻辑测试.txt":"Windows 输入测试.txt"),false,new UTF8Encoding(true)){AutoFlush=true};
            Info("本地键鼠测试    "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"    Windows "+Environment.OSVersion.Version);
            Logic();
            if(offline){Done();return;}
            if(MessageBox.Show("这将在前台打开本地测试台，并向它发送鼠标位移、点击、滚轮和键盘动作，约 12 秒。请先退出其他助手会话并确保可以短暂使用前台。继续吗？","本地输入验证",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){Info("用户取消前台测试。");Done();return;}
            home=new Home();home.profile.Hidden=false;home.testRun=true;home.Text="本地输入验证 · 仅测试本程序";
            home.Shown+=async delegate {
                try {await Real();} catch(Exception ex){fail++;Info("中止   "+ex.ToString());}
                finally {home.StopSession();Done();home.Close();}
            };
            Application.Run(home);
        }
    }
}
#endif
