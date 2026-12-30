#if VIEWBENCH
using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text;
using System.Linq;

namespace InputDeck {
    // This executable is not the production helper. Native inputs in this test are limited
    // to the eight view keys, with a foreground check before each press, always followed by up.
    internal sealed class ViewBench:Form {
        DemoWindow preview;
        ControlDeck control;
        Target own;
        bool interrupted;
        KeyDef held;
        readonly List<string> lines=new List<string>();
        readonly Stopwatch watch=Stopwatch.StartNew();
        readonly Button start=new Button(),cancel=new Button();
        readonly Label header=new Label(),guide=new Label();
        string file;
        int passed;
        public ViewBench() {
            Text="视角按键验证 · 仅本地测试台";
            StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;BackColor=Ink.Base;ForeColor=Ink.White;
            Font=new Font("Microsoft YaHei UI",10);
            ClientSize=new Size(620,300);
            header.Text="四向视角按键实测";header.Font=new Font(Font,FontStyle.Bold);
            header.ForeColor=Ink.Mint;header.SetBounds(26,20,560,32);Controls.Add(header);
            guide.SetBounds(26,62,565,152);
            guide.Text="本次只向自带的前台测试窗口发送方向键扫描码。依次检查右、左、上、下和小键盘 4 / 6 / 8 / 2，并读取实际相对位移。\\n\\n约需 12 秒。请先关闭助手、停止其他输入操作并保持本窗口在前台。过程中请勿操作键鼠，按 Esc 可中断。不会切换 NumLock 或启动游戏。".Replace("\\n","\n");
            Controls.Add(guide);
            start.Text="开始本地实测";start.SetBounds(292,226,166,46);start.ForeColor=Ink.Deep;start.BackColor=Ink.Mint;start.FlatStyle=FlatStyle.Flat;start.FlatAppearance.BorderSize=0;
            cancel.Text="取消";cancel.SetBounds(470,226,126,46);cancel.ForeColor=Ink.White;cancel.BackColor=Ink.Raised;cancel.FlatStyle=FlatStyle.Flat;cancel.FlatAppearance.BorderSize=0;
            Controls.Add(start);Controls.Add(cancel);
            cancel.Click+=delegate{Close();};
            start.Click+=async delegate{await RunChecks();};
            FormClosing+=delegate{interrupted=true;Release();};
        }
        void Log(string msg) {lines.Add("["+watch.ElapsedMilliseconds.ToString().PadLeft(6)+" ms] "+msg);}
        void Guard(){
            if(interrupted||own==null||!own.Front||preview.IsDisposed||control.IsDisposed||control.Visible||
               control.HotCount!=KeyMap.Shortcuts.Length||Win.Down(Keys.Escape)||Win.Down(Keys.LButton)||Win.Down(Keys.RButton)||
               Win.Down(Keys.LMenu)||Win.Down(Keys.RMenu)||Win.Down(Keys.LControlKey)||Win.Down(Keys.RControlKey)||
               Win.Down(Keys.LShiftKey)||Win.Down(Keys.RShiftKey)||Win.Down(Keys.LWin)||Win.Down(Keys.RWin))
                throw new InvalidOperationException("焦点、热键或输入状态有变化。未继续测试。");
        }
        static Win.Packet KeyPacket(KeyDef key,bool up) {
            var pkt=Win.KeyEvent(key,up);
            // Use a test label distinct from the application's output marker.
            pkt.data.keyboard.extra=(UIntPtr)0x564B5453u;return pkt;
        }
        void Release(){
            if(held==null)return;
            if(Win.Send(KeyPacket(held,true))){held=null;return;}
            interrupted=true;Log("停止，系统未确认测试键松开。请手动按下再松开 "+held.Name);
        }
        async Task Case(Keys key,int duration) {
            Guard();
            if(!control.Idle || KeyMap.Sampling(own.Output)!=0)throw new InvalidOperationException("已有方向键输入或助手尚忙。");
            int k=Array.IndexOf(KeyMap.ViewKeys,key);
            if(k<0)throw new InvalidOperationException("输入不在视角键集合。");
            if(k>=4 && !Win.NumLock)throw new InvalidOperationException("NumLock 未开，未切换系统设置，已停止数字小键盘测试。");
            int[] codes={0x4B,0x4D,0x48,0x50};
            var testKey=new KeyDef(KeyMap.Name(key),key,codes[k%4],k<4);
            int ax=preview.XTotal,ay=preview.YTotal,ac=preview.RawCount;
            Log("测试键="+testKey.Name+" 计划="+duration+"ms");
            var sw=Stopwatch.StartNew();
            if(!Win.Send(KeyPacket(testKey,false)))throw new InvalidOperationException("测试键按下未得到系统确认。");
            held=testKey;
            try {
                while(sw.ElapsedMilliseconds<duration){
                    await Task.Delay(12);Guard();
                    if(KeyMap.Sampling(own.Output)!=(1<<k))throw new InvalidOperationException("测试键状态不符合预期，停止。");
                }
            } finally{Release();}
            long elapsed=sw.ElapsedMilliseconds;
            await Task.Delay(80);Guard();
            int after=preview.RawCount;
            await Task.Delay(390);Guard();
            int dx=preview.XTotal-ax,dy=preview.YTotal-ay,count=preview.RawCount-ac;
            bool dir=k%4==0?dx<0 && dy==0:k%4==1?dx>0 && dy==0:k%4==2?dy<0&&dx==0:dy>0&&dx==0;
            bool stable=after==preview.RawCount && !Win.Down(key) && control.Idle;
            bool ok=dir&&stable&&count>3 && preview.LeftCount==0 && preview.RightCount==0 && preview.MidCount==0 &&
                      preview.KeyDowns==0 && preview.WheelUp==0 && preview.WheelDown==0;
            Log((ok?"PASS":"FAIL")+"  "+testKey.Name+" 实际按住="+elapsed+"ms WM_INPUT 包="+count+
                " dx="+dx+" dy="+dy+" 松开后80至470ms新增="+(preview.RawCount-after)+" 隐藏="+!control.Visible);
            if(!ok)throw new InvalidOperationException("该轮未通过，已停止后续测试。");
            passed++;
        }
        async Task RunChecks() {
            start.Enabled=false;cancel.Enabled=false;Point before;
            Win.GetCursorPos(out before);
            try {
                if(Win.Elevated)throw new InvalidOperationException("请使用普通权限运行本地验证。");
                if(Process.GetProcessesByName("Skydive 键鼠助手").Length!=0)throw new InvalidOperationException("旧助手还在运行。请先退出以释放热键。");
                if(Win.GetForegroundWindow()!=Handle)throw new InvalidOperationException("验证窗口不在前台。");
                string directory=AppDomain.CurrentDomain.BaseDirectory;
                file=Path.Combine(directory,"方向键实测_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N").Substring(0,6)+".txt");
                watch.Restart();Log("Windows 本地前台测试 2.2 / "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" NumLock="+Win.NumLock);
                Log("测试程序产生键盘扫描码，真实 Windows 热键与 SendInput，前台自建窗口实收 WM_INPUT。未使用 Skydive 或游戏。");
                preview=new DemoWindow(Ink.Fit(730,715),false);
                preview.Center();preview.FormClosing+=delegate(object s,FormClosingEventArgs a){if(!interrupted){interrupted=true;Release();a.Cancel=true;}};
                preview.EndSession=delegate{interrupted=true;Release();};
                Hide();preview.Show();preview.Activate();
                own=Target.ForDemo(preview);
                control=new ControlDeck(1,new Profile{Hidden=true},own,preview);
                control.TestLog=Log;
                control.ExitSession=delegate{interrupted=true;Release();};
                control.OpenSession(false);
                await Task.Delay(600);Guard();
                if(!preview.Bound)throw new InvalidOperationException("本机没有注册原始鼠标接收器。");
                foreach(var kv in new[]{Tuple.Create(Keys.Right,400),Tuple.Create(Keys.Right,1000),Tuple.Create(Keys.Left,600),
                    Tuple.Create(Keys.Up,300),Tuple.Create(Keys.Down,300),Tuple.Create(Keys.NumPad4,400),Tuple.Create(Keys.NumPad6,400),
                    Tuple.Create(Keys.NumPad8,400),Tuple.Create(Keys.NumPad2,400)})await Case(kv.Item1,kv.Item2);
                Log("完成，左键="+preview.LeftCount+" 右键="+preview.RightCount+" 滚轮="+(preview.WheelUp+preview.WheelDown)+" 其他键盘输出="+preview.KeyDowns);
                using(var b=new Bitmap(preview.Width,preview.Height)){
                    preview.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));b.Save(Path.ChangeExtension(file,"png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            } catch(Exception ex) {Log("未完成 / "+ex.Message);}
            finally{
                interrupted=true;Release();
                if(control!=null){control.Shutdown();control.Dispose();}
                if(own!=null && own.Front && own.PointerInClient())Win.SetCursorPos(before.X,before.Y);
                if(preview!=null && !preview.IsDisposed){preview.Close();preview.Dispose();}
                Log("通过 "+passed+" / 9。只针对本机测试台。");
                if(file!=null)try{using(var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(true)))foreach(string s in lines)writer.WriteLine(s);}catch(Exception){file=null;}
                if(!IsDisposed){
                    header.Text=passed==9?"本地按键验证通过":"本地按键验证已停止";
                    guide.Text=String.Join("\r\n",lines.Skip(Math.Max(0,lines.Count-3)).ToArray())+"\r\n"+(file==null?"未保存文件":Path.GetFileName(file));
                    start.Visible=false;cancel.Text="关闭";cancel.Enabled=true;Show();
                }
            }
        }
        [STAThread]
        public static void Main() {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ViewBench());
        }
    }
}
#endif
