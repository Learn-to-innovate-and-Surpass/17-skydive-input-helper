#if TESTS
using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.IO;
using Map=System.Collections.Generic.Dictionary<string,object>;
namespace InputDeck {
    internal static partial class Tests {
        static void ViewRoutes() {
            var t=new MemoryTarget();
            var packets=t.Memory.list;
            var trace=new List<string>();
            var codes=new[]{Keys.NumPad4,Keys.NumPad6,Keys.NumPad8,Keys.NumPad2,Keys.Left,Keys.Right,Keys.Up,Keys.Down};
            var expected=new[]{new Point(-1,0),new Point(1,0),new Point(0,-1),new Point(0,1)};
            using(var w=new ControlDeck(1,new Profile(),t,null)){
                w.TestLog=trace.Add;
                try{
                    w.OpenSession(false);
                    Expect(t.routes.Keys.Distinct().Count()==25 && codes.All(k=>t.routes.ContainsKey(k)) &&
                        !t.routes.Keys.Any(k=>k>=Keys.D0 && k<=Keys.D9),"主键盘 0–9 没有被助手注册；两组视角键都在表中");
                    for(int i=0;i<codes.Length;i++){
                        Keys key=codes[i];Point wanted=expected[i%4];packets.Clear();trace.Clear();
                        t.Memory.pressed.Add(key);t.Trigger(w,key);Pump(145);
                        t.Memory.pressed.Clear();int n=packets.Count;Pump(80);
                        bool ok=n>=3 && packets.Count==n && packets.All(evt=>evt.type==0 &&
                            evt.data.mouse.flags==(Win.Move|Win.NoCoalesce) && evt.data.mouse.data==0 &&
                            Math.Sign(evt.data.mouse.dx)==wanted.X && Math.Sign(evt.data.mouse.dy)==wanted.Y);
                        Expect(ok&&w.Idle&&!w.Visible,KeyMap.Name(key)+" 只发送正确方向的相对位移，松开后无新包，无键盘、点击、滚轮");
                        Expect(trace.Any(s=>s.Contains("WM_HOTKEY 键="+KeyMap.Name(key))) &&
                               trace.Any(s=>s.Contains("转向结束")&&s.Contains("原因=已松开")&&s.Contains("成功包="+n)),
                               KeyMap.Name(key)+" 的热键来源、结束原因与成功包数可追踪");
                    }
                    packets.Clear();trace.Clear();t.Memory.busy=Keys.LMenu;
                    t.Trigger(w,Keys.NumPad6);w.Pad.CheckGesture(new Point(50,32),new Point(160,32));Pump(60);
                    Expect(packets.Count==0 && trace.Any(s=>s.Contains("Alt 按住")) &&
                           trace.Any(s=>s.Contains("松开修饰键")),"Alt 按住时，方向热键入口与面板滑动入口均拒绝且给出原因");
                    t.Memory.busy=Keys.None;
                    packets.Clear();trace.Clear();t.Memory.covered=true;t.Trigger(w,Keys.Left);Pump(30);
                    Expect(packets.Count==0 && trace.Any(s=>s.Contains("无法定位")),"转向准备阶段指针被遮挡，不再静默失败");
                    t.Memory.covered=false;
                    packets.Clear();trace.Clear();t.Memory.pressed.Add(Keys.Right);t.Trigger(w,Keys.Right);Pump(75);
                    t.Memory.focus=false;int prev=packets.Count;Pump(60);
                    t.Memory.pressed.Clear();t.Memory.focus=true;Pump(75);
                    Expect(prev==packets.Count && w.Idle && trace.Any(s=>s.Contains("目标暂停")||s.Contains("已暂停"))&&
                           trace.Any(s=>s.Contains("转向结束")),"按住方向键失焦，停止、记录、恢复后不补发");
                    packets.Clear();trace.Clear();t.Memory.sendLimit=t.Memory.attempts;
                    t.Memory.pressed.Add(Keys.Up);t.Trigger(w,Keys.Up);Pump(30);t.Memory.pressed.Clear();Pump(40);
                    Expect(packets.Count==0 && trace.Any(s=>s.Contains("Windows 拒绝输入")) &&
                        trace.Any(s=>s.Contains("成功包=0")),"模拟系统拒绝，诊断显示成功 0 包和原因");
                    t.Memory.sendLimit=9999;trace.Clear();packets.Clear();
                    t.Trigger(w,Keys.OemOpenBrackets);Pump(190);
                    Expect(packets.Count==2&&packets[0].data.mouse.flags==Win.LDown&&packets[1].data.mouse.flags==Win.LUp&&
                        trace.Any(s=>s.Contains("鼠标左键")&&s.Contains("80 ms")),"英文 [ 记录为鼠标左键 80 ms，无视角位移");
                    packets.Clear();trace.Clear();t.Trigger(w,Keys.OemCloseBrackets);Pump(190);
                    Expect(packets.Count==2&&packets[0].data.mouse.flags==Win.RDown&&packets[1].data.mouse.flags==Win.RUp&&
                           trace.Any(s=>s.Contains("鼠标右键")&&s.Contains("80 ms")),"英文 ] 记录为鼠标右键 80 ms，无视角位移");
                }catch(Exception err){fail++;Info("FAIL   "+err);}
                finally{w.Shutdown();}
            }
            t=new MemoryTarget{conflict=Keys.NumPad4};
            using(var w=new ControlDeck(1,new Profile(),t,null)){
                w.TestLog=trace.Add;trace.Clear();
                try{
                    w.OpenSession(false);w.HandleHot(KeyMap.StartId+Array.IndexOf(KeyMap.Shortcuts,Keys.NumPad4));
                    Expect(t.routes.Count==24&&!t.routes.ContainsKey(Keys.NumPad4)&&trace.Any(s=>s.Contains("注册失败 键=NumPad4"))&&
                           t.Memory.list.Count==0,"单键注册失败可定位，过期事件不发送");
                    t.Trigger(w,Keys.Left);Pump(30);
                    Expect(t.Memory.list.Count==1 && t.SumX<0,"小键盘 4 被占用时，普通 Left 仍然可用");
                } finally{w.Shutdown();}
            }
            var f=new Fake();var profile=new Profile();var e=new Engine(f,false);var hold=new HoldLook(f,profile,e);
            f.pressed.Add(Keys.Right);hold.Trigger(KeyMap.Source(Keys.Right),0);hold.Tick(10);
            f.pressed.Add(Keys.NumPad6);hold.Trigger(KeyMap.Source(Keys.NumPad6),11);hold.Tick(20);
            f.pressed.Remove(Keys.Right);hold.Tick(30);
            bool positive=hold.Active&&hold.Current.X==41&&hold.Current.Packets==4;
            f.pressed.Clear();hold.Tick(40);
            Expect(positive&&!hold.Active,"普通 Right 和小键盘 6 同时按不加倍，松开其一仍持续");
            f.list.Clear();f.pressed.Add(Keys.NumPad4);hold.Trigger(KeyMap.Source(Keys.NumPad4),50);
            f.pressed.Add(Keys.Right);hold.Trigger(KeyMap.Source(Keys.Right),51);hold.Tick(70);
            int count=f.list.Count;f.pressed.Remove(Keys.NumPad4);hold.Tick(90);
            Expect(count==1&&f.list.Count==2&&f.list[1].data.mouse.dx>0,"两组来源反向抵消，释放后保留另一方向");
            f.pressed.Clear();hold.Tick(100);
            foreach(Keys k in codes){
                f.list.Clear();f.pressed.Add(k);
                int bit=KeyMap.Source(k);hold.Trigger(bit,200);for(int i=210;i<600;i+=10)hold.Tick(i);
                f.pressed.Clear();hold.Tick(600);int n=f.list.Count;hold.Tick(1500);
                int deltaX=f.list.Sum(q=>q.data.mouse.dx),deltaY=f.list.Sum(q=>q.data.mouse.dy);
                Expect(n==40 && n==f.list.Count && ((Math.Abs(deltaX)==387 && deltaY==0)||(Math.Abs(deltaY)==278&&deltaX==0)),
                    KeyMap.Name(k)+" 模拟 400 ms 每 10 ms 采样，合计 ("+deltaX+","+deltaY+")");
            }
            bool called=false;
            var api=new LocalApi("game",profile,e,()=>true,()=>false,c=>{called=true;return true;},e.Cancel,true);
            var denied=Wire.Parse(api.Handle(Wire.Request("wheel",new Map{{"session",api.Session},{"direction","up"}})));
            Expect(!called && Wire.Str(denied,"code")=="NATIVE_WHEEL","游戏目标的 MCP/命令行滚轮请求在发送前直接拒绝");
        }
    }
}
#endif
