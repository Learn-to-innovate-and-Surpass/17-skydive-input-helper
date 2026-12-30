#if TESTS
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.Text;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace InputDeck {
    internal static partial class Tests {
        // Substitute the recipient, key state and hotkey registrar. No actual hotkeys are
        // registered. Events use the same internal routes and message pump as a real session.
        sealed class MemoryTarget:ISessionTarget {
            public readonly Fake Memory=new Fake();
            public readonly Dictionary<Keys,int> routes=new Dictionary<Keys,int>();
            readonly string name="InputDeck_Simulation_"+Guid.NewGuid().ToString("N");
            public string Channel {get{return name;}}
            public IOutput Output {get{return Memory;}}
            public bool Exists {get{return true;}}
            public bool Available {get{return true;}}
            public bool Front {get{return Memory.focus;}}
            public IntPtr Window {get{return IntPtr.Zero;}}
            public Keys conflict=Keys.None;
            public bool BindKey(IntPtr w,int id,Keys k){if(k==conflict)return false;routes.Add(k,id);return true;}
            public void FreeKey(IntPtr w,int id){routes.Remove(routes.Single(x=>x.Value==id).Key);}
            public void Trigger(ControlDeck control,Keys key){control.HandleHot(routes[key]);}
            public int SumX {get{return Memory.list.Where(e=>e.type==0).Sum(e=>e.data.mouse.dx);}}
            public int Wheel {get{return Memory.list.Where(e=>e.type==0&&(e.data.mouse.flags&Win.Wheel)!=0).Sum(e=>(int)e.data.mouse.data);}}
        }
        static void Pump(int delay) {
            var watch=Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<delay){Application.DoEvents();System.Threading.Thread.Sleep(2);}
            Application.DoEvents();
        }
        static Map PipeCall(MemoryTarget t,string method,Map parameters) {
            var res=Task.Run(()=>LocalPipe.Call(t.Channel,Wire.Request(method,parameters)));
            var sw=Stopwatch.StartNew();
            while(!res.IsCompleted && sw.ElapsedMilliseconds<1800)Pump(3);
            if(!res.IsCompleted)throw new TimeoutException();
            return Wire.Parse(res.Result);
        }
        static void Hidden(){
            log=new StreamWriter(Path.Combine(dir,"隐藏模式测试.txt"),false,new UTF8Encoding(true)){AutoFlush=true};
            Info("隐藏模式    "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"    Windows "+Environment.OSVersion.Version);
            Info("本进程真实创建不可见窗口，使用 WinForms 计时器与独立传输管道。按键状态、热键登记和目标输入使用内存替身。无桌面输入。");
            var receiver=new MemoryTarget();var data=receiver.Memory.list;
            var p=new Profile{ApiEnabled=true};
            using(var w=new ControlDeck(1,p,receiver,null)) {
                try {
                    w.OpenSession(false);Pump(70);
                    Expect(w.IsHandleCreated && !w.Visible && !Win.IsWindowVisible(w.Handle) && w.HiddenMode,"真实窗口句柄已创建，系统确认不可见");
                    Expect(w.HotCount==25 && receiver.routes.Count==25,"隐藏时 25 个快捷键分发表项保留（模拟注册）");
                    w.Pad.CheckGesture(new Point(70,45),new Point(170,48));Pump(345);
                    Expect(w.Idle && receiver.SumX==150 && data.Sum(v=>v.data.mouse.dy)==0,"滑动事件函数 / 右滑 100，抑制 3 单位纵向抖动，输出 +150");
                    w.Pad.CheckGesture(new Point(220,80),new Point(120,40));Pump(340);
                    Expect(w.Idle && receiver.SumX==0 && data.Sum(v=>v.data.mouse.dy)==-60,"滑动事件函数 / 斜向左上移动，输出 (−150, −60)");
                    data.Clear();
                    w.Pad.CheckGesture(new Point(176,52),new Point(177,53));Pump(75);
                    Expect(data.Count==0,"滑动事件函数 / 中心误触不转动");
                    using(var pad=new SwipePad(1.5f){Size=new Size(531,159)}) {
                        Point amt=Point.Empty;pad.OnSwipe=value=>amt=value;
                        pad.CheckGesture(new Point(36,50),new Point(186,50));
                        Expect(amt.X==100 && amt.Y==0,"滑动事件函数 / 150% 缩放归一化");
                    }
                    var status=PipeCall(receiver,"input_status",new Map());
                    string sid=Wire.Str(status,"session");
                    Expect(sid!=null && sid.Length==32 && Wire.Str(status,"target")=="simulation","面板不可见时，本地命名管道与界面线程往返");
                    var call=PipeCall(receiver,"look",new Map{{"session",sid},{"dx",100},{"dy",-50}});
                    Pump(350);
                    Expect(Object.Equals(Wire.Get(call,"ok"),true) && receiver.SumX==150 && w.Idle,
                        "隐藏窗口后台 look 请求转发到模拟端 Δx="+receiver.SumX);
                    data.Clear();
                    receiver.Memory.pressed.Add(Keys.Right);
                    receiver.Trigger(w,Keys.Right);Pump(450);int n=data.Count;int x=receiver.SumX;
                    receiver.Memory.pressed.Clear();Pump(490);
                    Expect(n>=5 && x>200 && data.Count==n && w.Idle,"隐藏计时器持续转向 / 约 450 ms 共 "+n+" 包，松开后约 490 ms 新增 "+(data.Count-n)+" 包");
                    data.Clear();
                    receiver.Memory.pressed.Add(Keys.Left);receiver.Trigger(w,Keys.Left);Pump(140);
                    var cancel=PipeCall(receiver,"release_all",new Map{{"session",sid}});n=data.Count;Pump(65);
                    Expect(Wire.Str(cancel,"state")=="released" && w.Idle && n==data.Count && receiver.SumX<0,"接口 release_all 中止持续左转，无尾部位移");
                    receiver.Memory.pressed.Clear();Pump(40);
                    foreach(var key in new[]{Keys.Insert,Keys.OemPipe,Keys.NumPad0}) {
                        data.Clear();receiver.Trigger(w,key);Pump(220);
                        Expect(data.Count==2&&data[0].type==1&&data[0].data.keyboard.scan==0x39&&
                            data[1].data.keyboard.flags==(Win.Scan|Win.KeyUp)&&w.Idle,key+" 各自稳定触发单次空格按下与抬起");
                    }
                    foreach(var key in new[]{Keys.OemOpenBrackets,Keys.OemCloseBrackets}){
                        data.Clear();receiver.Trigger(w,key);Pump(225);
                        uint down=key==Keys.OemOpenBrackets?Win.LDown:Win.RDown;
                        Expect(data.Count==2 && data[0].data.mouse.flags==down&&data[1].data.mouse.flags==(down<<1),"隐藏快捷键 "+key+" 点击与释放");
                    }
                    data.Clear();
                    Expect(!receiver.routes.ContainsKey(Keys.PageUp)&&!receiver.routes.ContainsKey(Keys.PageDown),
                        "不注册 Page Up / Page Down，二者不再发送滚轮");
                    w.Submit(Command.Scroll(1),"测试直接调用");Pump(70);
                    Expect(data.Count==0 && !w.Motor.Start(Command.Scroll(-1),0),"非演示会话禁止界面及引擎的滚轮合成");
                    data.Clear();w.Submit(Command.Key("W",500),"失焦模拟");Pump(125);
                    bool heldW=w.Motor.Active==1;
                    receiver.Memory.focus=false;Pump(70);
                    Expect(w.HotCount==0&&receiver.routes.Count==0&&heldW&&w.Idle&&data.Count==2 && data[0].data.keyboard.scan==17,"隐藏时模拟失焦释放 W 并撤销映射");
                    var refused=PipeCall(receiver,"mouse_click",new Map{{"session",sid},{"button","left"}});
                    Expect(Wire.Str(refused,"code")=="NOT_FOREGROUND" && data.Count==2,"隐藏且失焦时接口拒绝点击");
                    receiver.Memory.focus=true;Pump(55);
                    Expect(!w.Visible && w.HotCount==25&&data.Count==2,"恢复焦点后不弹出面板、不重发旧动作");
                    receiver.Trigger(w,Keys.Oemplus);var high=p.Gain;
                    receiver.Trigger(w,Keys.OemMinus);
                    Expect(high==2 && p.Gain==1.5,"保持隐藏时可调倍率");
                    receiver.Trigger(w,Keys.F8);Pump(50);
                    Expect(w.HotCount==0 && !w.Visible && w.Idle && receiver.routes.Count==0,"模拟 F8 清理计时器、快捷键、后台接口");
                } catch(Exception e) {fail++;Info("FAIL   "+e);}
                finally {w.Shutdown();}
            }
            ViewRoutes();
            string testPath=Path.Combine(dir,"诊断文件校验");
            using(var file=new SessionLog(testPath)) {
                file.Write(1,"本条只验证新建与读取，并非游戏数据。");
                bool canRead=false;
                if(file.Good)using(var stream=new FileStream(file.FilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                    using(var reader=new StreamReader(stream,Encoding.UTF8))canRead=reader.ReadToEnd().Contains("验证新建");
                Expect(file.Good && canRead,"诊断以唯一新文件写入，同步可读");
                using(var other=new SessionLog(testPath)){
                    Expect(other.Good&&other.FilePath!=file.FilePath,"连续两次诊断文件名不同，不覆盖");
                    var path=other.FilePath;other.Dispose();if(path!=null)File.Delete(path);
                }
                var first=file.FilePath;file.Dispose();if(first!=null)File.Delete(first);
            }
            if(Directory.Exists(testPath)&&!Directory.EnumerateFileSystemEntries(testPath).Any())Directory.Delete(testPath);
            Done();
        }
    }
}
#endif
