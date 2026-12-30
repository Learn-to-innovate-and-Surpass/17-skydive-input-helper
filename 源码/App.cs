using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Threading;
using System.Diagnostics;
using System.Reflection;

[assembly: AssemblyTitle("Skydive 键鼠助手")]
[assembly: AssemblyDescription("独立的 Windows 键鼠控制面板与本地输入测试台")]
[assembly: AssemblyProduct("Skydive 键鼠助手 · 非官方")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]

namespace InputDeck {
    internal static class App {
        public static Home Home;
        [STAThread]
        static void Main(string[] args) {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            bool created;
            using(var mutex=new Mutex(true,@"Local\InputDeck_673A5A_1_0",out created)){
                if(!created) {MessageBox.Show("助手已经打开，请使用已有窗口。","Skydive 键鼠助手");return;}
                try {
                    Application.ThreadException+=delegate(object s,ThreadExceptionEventArgs e){
                        if(Home!=null)Home.StopSession();
                        MessageBox.Show("已停止输入。请重新打开助手。\n"+e.Exception.Message,"运行出错",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        Application.Exit();
                    };
                    if(IntPtr.Size!=8 || Win.PacketSize!=40 || Win.RawSize!=48)throw new PlatformNotSupportedException("需要 64 位 Windows。");
                    Home=new Home();
                    using(var context=new ApplicationContext()){
                        Home.FormClosed+=delegate{context.ExitThread();};
                        Home.Launch(args);
                        Application.Run(context);
                    }
                } finally {
                    if(Home!=null && Home.Deck!=null)Home.Deck.Shutdown();
                    mutex.ReleaseMutex();
                }
            }
        }
    }
    internal sealed class Home:CanvasForm {
        public ControlDeck Deck;
        public DemoWindow Demo;
        Compact compact;
        internal readonly Profile profile=new Profile();
        internal bool testRun=false;
        readonly bool installed=File.Exists(Target.GamePath);
        readonly bool admin=Win.Elevated;
        string report="";
        bool stopping;
        readonly DeckButton copy,mode,apiButton;
        public Home():base(806,591,Ink.Fit(806,591),"Skydive 键鼠助手") {
            Center();
            Add(43,272,331,46,"打开本地测试台",Tone.Main,delegate {StartDemo(false);},16);
            Add(430,272,331,46,"检查并连接原神",Tone.Plain,Connect,16);
            mode=Add(26,352,211,40,"启动时隐藏面板  开",Tone.Teal,SwitchMode,14);
            apiButton=Add(245,352,198,40,"本地接口  关",Tone.Muted,SwitchApi,14);
            copy=Add(560,416,202,42,"复制测试指令",Tone.Teal,CopyPrompt,14);
            Add(493,516,135,42,"使用说明",Tone.Plain,Help,14);
            Add(637,516,139,42,"收起到方块",Tone.Teal,Standby,14);
            FormClosing+=delegate {if(Deck!=null)StopSession();};
            FormClosed+=delegate {if(compact!=null){compact.Dispose();compact=null;}};
        }
        public void Launch(string[] args){
            var unused=Handle;
            compact=new Compact(this);
            if(args.Length==1 && args[0]=="--settings")ShowOptions();
            else if(args.Length==1 && (args[0]=="--demo" || args[0]=="--check"))StartDemo(args[0]=="--check");
            else Standby();
        }
        public void ShowOptions(){if(compact!=null)compact.Hide();Show();Activate();}
        void Standby(){
            if(compact==null){if(!testRun){Show();Activate();}return;}
            Hide();compact.FitScreen();compact.Show();
        }
        public const string Prompt="只操作“Skydive 键鼠助手 · 本地测试台”，只发普通方向键。不要使用数字、鼠标、滚轮、Alt 或面板。先确认测试台在前台。按住 Right 约 0.4 秒后松开，等待 1 秒。再按住 Right 约 1 秒后松开，等待 1 秒。再按住 Left 约 0.6 秒后松开，等待 1 秒。逐次记录持续时间、方向和计数。若出现输入接管提示、失焦或画面暂停，请立即松键停止，不要重试。";
        void SwitchMode() {
            profile.Hidden=!profile.Hidden;
            if(profile.Hidden)profile.Shortcuts=true;
            mode.Text="启动时隐藏面板  "+(profile.Hidden?"开":"关");
            mode.StyleTone=profile.Hidden?Tone.Teal:Tone.Muted;
        }
        void SwitchApi() {
            if(!profile.ApiEnabled) {
                var choice=MessageBox.Show(this,"仅供具备 MCP 或程序调用能力的本机客户端使用。当前只会操作键鼠的 Skydive 不能调用这个接口。\n\n"+
                   "本次会话将允许相同 Windows 用户、登录会话和完整性级别的本地程序查询状态并申请单步键鼠动作。仅在目标位于前台时发出。不会开放网络端口。请确认本机程序可信。\n\n仅为下一次会话开启？",
                   "本地接口",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
                if(choice!=DialogResult.Yes)return;
            }
            profile.ApiEnabled=!profile.ApiEnabled;ApiLabel();
        }
        void ApiLabel(){
            apiButton.Text=profile.ApiEnabled?"本地接口  本次开":"本地接口  关";
            apiButton.StyleTone=profile.ApiEnabled?Tone.Purple:Tone.Muted;
        }
        void CopyPrompt() {
            try {Clipboard.SetText(Prompt);copy.Text="已复制测试指令";report="请在测试台打开后，把指令发给 Skydive。";}
            catch{report="剪贴板正忙，请查看随附的使用说明。";}
            Invalidate();
        }
        void Help() {
            MessageBox.Show(this,
                "1. 只会操作键鼠的 Skydive 可尝试发送快捷键，无法直接调用后台接口。无需按 Alt。\n\n"+
                "2. 按住 ← → ↑ ↓ 或小键盘 4、6、8、2，分别向左、右、上、下转，松开停止。Skydive 用普通方向键。主键盘数字不映射。滚轮留给游戏。\n\n"+
                "3. [ 是鼠标左键，] 是鼠标右键。按住时长默认 80 ms。反斜杠键 \\ 或 Insert 对应一次空格。跳跃和滑翔分两次触发。主键盘 − 和 = 调倍率。\n\n"+
                "4. F9 显示或隐藏面板，F7 取回面板。F8 或 Esc 结束。也可双击托盘图标。\n\n"+
                "5. 待机方块可选本地按住诊断或原神视角诊断。日志存入验证目录，游戏日志只确认助手发送过程。正常连接不写日志。\n\n"+
                "6. 本地接口可由支持命令或 MCP 的客户端使用。仅限获准场景，停止后接口自动关闭。\n\n"+
                "详细说明及测试记录见程序旁的文件。","使用说明",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        public void StartDemo(bool record) {
            if(Deck!=null)return;
            float z=Ink.Fit(DemoWindow.W+ControlDeck.W+44,ControlDeck.H);
            if(compact!=null)compact.Hide();
            Demo=new DemoWindow(z,record);
            var r=Screen.PrimaryScreen.WorkingArea;
            int gap=(int)Math.Round(14*z);
            Demo.Location=new Point(r.Left+(r.Width-Demo.Width-gap-(int)Math.Ceiling(ControlDeck.W*z))/2,
                                    r.Top+(r.Height-Demo.Height)/2);
            Hide();Demo.Show();Demo.Activate();
            Deck=new ControlDeck(z,profile,Target.ForDemo(Demo),Demo);
            Deck.Location=new Point(Demo.Right+gap,r.Top+(r.Height-Deck.Height)/2);
            Demo.EndSession=StopSession;
            Demo.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                if(!stopping && Deck!=null && e.CloseReason==CloseReason.UserClosing) {
                    e.Cancel=true;BeginInvoke(new Action(StopSession));
                }
            };
            Deck.ExitSession=StopSession;
            Deck.OpenSession(!testRun);Demo.Activate();
            if(Deck.StartupError!="")MessageBox.Show(Demo,Deck.StartupError,"本地接口");
            if(!Demo.Bound){StopSession();report="测试台无法注册原始鼠标输入。";Invalidate();}
        }
        public void Connect(){Connect(false);}
        public void Connect(bool diagnose) {
            if(Deck!=null)return;
            var owner=compact!=null&&compact.Visible?(Form)compact:this;
            string reason;Target t=Target.FindGame(out reason);
            if(t==null){report=reason;Invalidate();MessageBox.Show(owner,reason,"未连接",MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
            var ok=MessageBox.Show(owner,
               "米哈游对未授权第三方工具及模拟操作有限制，使用可能导致账号处罚。本工具未获米哈游或 OpenAI 认证。\n\n"+
               "仅在已获许可的情况下继续。游戏在前台时，按住方向键会持续发送位移，松开即停止。F8 或 Esc 结束。\n\n"+
               (diagnose?"本次开启视角诊断。验证文件夹会保存前台状态、热键注册、方向键和助手动作的时间、位移、发送结果及停止原因。不会记录屏幕、聊天内容或其他应用的输入。\n\n":"")+
               "已获许可并确认连接？","连接前确认",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
            if(ok!=DialogResult.Yes || !t.Available)return;
            if(!String.Equals(Target.GamePath,Win.ImagePath(t.Pid),StringComparison.OrdinalIgnoreCase)){report="目标已改变，未连接。";Invalidate();return;}
            float z=Ink.Fit(ControlDeck.W,ControlDeck.H);
            Deck=new ControlDeck(z,profile,t,null);
            var r=Screen.FromHandle(t.Window).WorkingArea;
            Deck.Location=new Point(r.Right-Deck.Width-18,r.Top+(r.Height-Deck.Height)/2);
            Deck.ExitSession=StopSession;
            if(compact!=null)compact.Hide();
            Hide();Deck.OpenSession(true,diagnose);
            if(Deck==null)return;
            if(Deck.StartupError!="")MessageBox.Show(Deck.StartupError,"会话提示");
            if(Deck==null)return;
            Win.SetForegroundWindow(t.Window);Deck.ClampToScreen();
        }
        public void StopSession() {
            if(stopping || Deck==null)return;
            stopping=true;
            var old=Deck;var test=Demo;Deck=null;Demo=null;
            old.Shutdown();bool fault=old.Motor.Fault;old.Close();old.Dispose();
            if(test!=null && !test.IsDisposed){test.Close();test.Dispose();}
            profile.ApiEnabled=false;ApiLabel();
            if(profile.Hidden)profile.Shortcuts=true;
            stopping=false;
            report=fault?"Windows 未确认所有抬起事件，请手动按下再松开相关按键。":"会话已结束，已注销本次快捷键。";
            if(!IsDisposed && !Disposing){Standby();Invalidate();}
            if(fault && !testRun)MessageBox.Show(report,"按键释放提示",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        protected override void Render(Graphics g) {
            Ink.Mark(g,28,26,54);
            Ink.Text(g,"Skydive 键鼠助手",98,23,500,38,26,Ink.White,true);
            Ink.Text(g,"2.2    /    Windows x64    /    独立助手，非官方插件",99,59,502,24,14,Ink.Dim);
            Ink.Box(g,Ink.Green,624,35,153,35,16);
            Ink.Dot(g,Ink.Mint,644,52,4);
            Ink.Text(g,admin?"管理员权限":"普通权限",658,35,112,35,14,Ink.Mint,true);
            Ink.Box(g,Ink.Card,25,107,367,232,14);
            Ink.Box(g,Ink.Card,412,107,367,232,14);
            Ink.Text(g,"01     本地验证",44,124,300,25,14,Ink.Mint,true);
            Ink.Text(g,"先试试转向",43,153,335,38,23,Ink.White,true);
            Ink.Text(g,"按住 ← → ↑ ↓ 或小键盘 4、6、8、2 转向。",43,199,338,26,15,Ink.Dim);
            Ink.Text(g,"松开停止，滚轮保留游戏原有功能。",43,225,338,26,15,Ink.Dim);
            Ink.Text(g,"02     原神  PC",431,124,300,25,14,Ink.Purple,true);
            Ink.Text(g,"连接已打开的游戏",430,153,335,38,23,Ink.White,true);
            Ink.Text(g,installed?"已找到本机 YuanShen.exe":"未找到本机预设的游戏文件",430,199,338,26,15,Ink.Dim);
            Ink.Text(g,admin?"仅限已获许可的场景，绝不后台操作。":"游戏要求管理员权限，助手不会自动提权。",430,225,338,26,15,Ink.Amber);
            Ink.Text(g,"本地接口仅供支持 MCP 或命令的客户端使用",457,350,325,44,13,Ink.Dim);
            Ink.Box(g,Ink.C(0x122B32),25,405,754,65,12);
            Ink.Text(g,"Skydive 快捷键模式",43,411,475,26,16,Ink.Mint,true);
            Ink.Text(g,"直接发普通方向键即可。不要用主键盘数字、Alt 或鼠标点击转向。",43,437,507,23,13,Ink.Dim);
            Ink.Text(g,"米哈游限制未授权的第三方模拟操作，使用存在账号风险。",28,478,743,27,14,Ink.Amber);
            Ink.Text(g,report==""?"按住方向键转向    ·    F9 显示面板    ·    F8 或 Esc 结束":report,28,518,452,37,13,Ink.Dim);
        }
    }
}
