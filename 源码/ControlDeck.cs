using System;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.IO;

namespace InputDeck {
    internal sealed class ControlDeck:CanvasForm {
        public const int W=386,H=704;
        readonly Profile options;
        readonly ISessionTarget target;
        readonly IOutput output;
        readonly DemoWindow demo;
        public readonly Engine Motor;
        readonly HoldLook heldLook;
        public readonly SwipePad Pad;
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly Timer timer=new Timer {Interval=10};
        readonly List<DeckButton> layout=new List<DeckButton>();
        readonly List<int> registered=new List<int>();
        readonly List<string> missing=new List<string>();
        readonly Keys[] hotkeys=KeyMap.Shortcuts;
        SessionLog gameLog;
        internal Action<string> TestLog=null;
        int lastKeys,lastModifiers;
        bool firstState=true;
        bool Diagnostics {get{return gameLog!=null || (demo!=null && demo.Recording) || TestLog!=null;}}
        void Record(string value) {
            if(gameLog!=null)gameLog.Write(clock.ElapsedMilliseconds,value);
            if(demo!=null && !demo.IsDisposed)demo.Log(value);
            if(TestLog!=null)TestLog(value);
        }
        int Mods(){
            return ((output.Down(Keys.LMenu)||output.Down(Keys.RMenu))?1:0) |
                   ((output.Down(Keys.LControlKey)||output.Down(Keys.RControlKey))?2:0) |
                   ((output.Down(Keys.LShiftKey)||output.Down(Keys.RShiftKey))?4:0) |
                   ((output.Down(Keys.LWin)||output.Down(Keys.RWin))?8:0);
        }
        static string ModNames(int mask) {
            if(mask==0)return "无";
            return ((mask&1)!=0?"Alt ":"")+((mask&2)!=0?"Ctrl ":"")+((mask&4)!=0?"Shift ":"")+((mask&8)!=0?"Win":"");
        }
        void ObserveViewState(){
            if(!Diagnostics || !active || !options.Shortcuts)return;
            int keys=KeyMap.Sampling(output);
            int mods=Mods();
            if(keys!=lastKeys || (keys!=0 && mods!=lastModifiers)){
                Record("按下状态="+(keys==0?"方向全松":KeyMap.Sources(keys))+"  修饰键="+ModNames(mods));
            }
            lastKeys=keys;lastModifiers=mods;
        }
        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        PipeHost pipe;
        LocalApi api;
        bool panelHidden;
        public string StartupError="";
        public bool HiddenMode {get{return panelHidden;}}
        DeckButton focusButton, hotButton, invertButton, duration, clickTime, gainButton;
        Command pending;
        long due,deadline,reportUntil;
        string status="",source="";
        bool active, panelFocus, finished, alert, awaitingLastRaw;
        int page;
        public Action ExitSession=delegate{};
        public int HotCount {get{return registered.Count;}}
        public bool Idle { get{return pending==null && Motor.Active==0 && !Motor.Moving && !heldLook.Active;} }
        public string LastStatus {get{return status;}}
        public bool Editing {get{return panelFocus;}}
        public ControlDeck(float z,Profile p,ISessionTarget t,DemoWindow d):base(W,H,z,"Skydive 键鼠助手 · 视角控制",true) {
            options=p;target=t;demo=d;
            output=target==null?null:target.Output;
            Motor=new Engine(output,demo!=null);
            var live=output as WindowsOutput;
            if(live!=null)live.PointerTrace=Record;
            heldLook=new HoldLook(output,options,Motor);
            heldLook.Declined=delegate(string reason){Report("视角未发送  "+reason,true);};
            heldLook.Started=delegate(HoldStats v){
                Record("转向开始 来源="+KeyMap.Sources(v.SourceMask)+" 方向="+v.Direction+" 倍率="+options.GainLabel+" 反转Y="+options.InvertY);
                if(demo!=null)demo.StartHold(v);
            };
            heldLook.Updated=delegate(HoldStats v){if(demo!=null)demo.UpdateHold(v);};
            heldLook.Stopped=delegate(HoldStats v){
                if(demo!=null && !demo.IsDisposed)demo.FinishHold(v);
                Record("转向结束 来源="+KeyMap.Sources(v.SourceMask)+" 时长="+v.Ms+"ms 高位采样="+v.HighSamples+
                    " 成功包="+v.Packets+" 尝试步="+v.Attempts+" dx="+v.X+" dy="+v.Y+" 原因="+v.Reason);
                if(!finished)Report("视角"+v.Direction+" "+v.Ms+" ms · "+v.Packets+"包 · "+v.Reason,v.Packets==0);
            };
            Motor.Trace=delegate(string s){Record("引擎 "+s);};
            TopMost=true;ShowInTaskbar=true;
            Add(222,13,70,34,"隐藏 F9",Tone.Plain,TogglePanel,12);
            Add(298,13,73,34,"结束 F8",Tone.Stop,Stop,12);
            focusButton=Add(16,58,171,34,"取回面板  F7",Tone.Plain,ToggleFocus,13);
            hotButton=Add(195,58,175,34,"快捷键  开",Tone.Teal,ToggleKeys,13);
            Add(95,103,34,32,"−",Tone.Plain,delegate {Gain(-1);},19);
            gainButton=Add(135,103,65,32,options.GainLabel,Tone.Teal,delegate{options.GainIndex=Profile.DefaultGain;RefreshLabels();});
            Add(206,103,34,32,"+",Tone.Plain,delegate{Gain(1);},18);
            invertButton=Add(249,103,121,32,"反转 Y  关",Tone.Muted,delegate{options.InvertY=!options.InvertY;RefreshLabels();},13);
            Pad=new SwipePad(z); Pad.Bounds=At(16,144,354,106);Controls.Add(Pad);
            Pad.OnSwipe=delegate(Point a){Turn(a.X,a.Y,"滑动区");};
            Add(16,259,84,38,"左微调",Tone.Teal,delegate{Turn(-22,0);});
            Add(106,259,84,38,"左转",Tone.Main,delegate{Turn(-96,0);},16);
            Add(196,259,84,38,"右转",Tone.Main,delegate{Turn(96,0);},16);
            Add(286,259,84,38,"右微调",Tone.Teal,delegate{Turn(22,0);});
            Add(16,303,84,35,"左大转",Tone.Plain,delegate{Turn(-250,0);},13);
            Add(106,303,84,35,"上看",Tone.Plain,delegate{Turn(0,-56);},13);
            Add(196,303,84,35,"下看",Tone.Plain,delegate{Turn(0,56);},13);
            Add(286,303,84,35,"右大转",Tone.Plain,delegate{Turn(250,0);},13);
            duration=Add(202,350,168,30,"",Tone.Muted,delegate{options.HoldIndex=(options.HoldIndex+1)%Profile.Holds.Length;RefreshLabels();},12);
            Add(83,350,111,30,"切换键盘",Tone.Purple,delegate{page=(page+1)%3;BuildLayout();},13);
            clickTime=Add(194,523,176,30,"",Tone.Muted,delegate {options.ClickIndex=(options.ClickIndex+1)%Profile.Clicks.Length;RefreshLabels();},12);
            string[] m=demo==null?new[]{"鼠标左键","鼠标右键","鼠标中键"}:new[]{"鼠标左键","鼠标右键","中键","上滚","下滚"};
            int width=360/m.Length;
            for(int i=0;i<m.Length;i++){
                int id=i;
                Add(16+i*width,560,width-6,40,m[i],i<2?Tone.Purple:Tone.Plain,delegate{
                    Submit(id<3?Command.Mouse(id,options.Click):Command.Scroll(id==3?1:-1),"面板");
                },m.Length>3?12:14);
            }
            BuildLayout();RefreshLabels();
            timer.Tick+=delegate {Tick();};
            FormClosed+=delegate{Shutdown();};
        }
        public void OpenSession(bool withTray=true,bool diagnoseGame=false) {
            if(finished)return;
            var h=Handle;
            panelHidden=options.Hidden;
            if(diagnoseGame && demo==null && target is Target) {
                gameLog=new SessionLog(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"验证"),true);
                if(!gameLog.Good)StartupError="视角诊断文件创建失败，请先结束并检查验证文件夹是否可写。";
            }
            Record("键鼠助手 2.2 / "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+" / "+
               (demo!=null?"本地测试":target is Target?"原神诊断":"模拟接收器")+" 隐藏="+panelHidden+
               " 快捷键="+options.Shortcuts+" 倍率="+options.GainLabel+" NumLock="+(Win.NumLock?"开":"关"));
            Record("成功包指已提交至系统输入流的段数，无法证明游戏采用了输入。仅检测方向键、助手动作和目标状态。");
            if(withTray) {
                trayMenu=new ContextMenuStrip();
                trayMenu.Items.Add("显示 / 隐藏面板    F9",null,delegate {TogglePanel();});
                trayMenu.Items.Add("结束本次会话    F8",null,delegate {Stop();});
                tray=new NotifyIcon {Icon=Icon??SystemIcons.Application,ContextMenuStrip=trayMenu,Visible=true};
                tray.DoubleClick+=delegate{TogglePanel();};
            }
            if(!panelHidden)Show();
            if(demo!=null)demo.TogglePanel=TogglePanel;
            if(options.ApiEnabled) {
                try{
                    bool simulated=!(target is Target);
                    api=new LocalApi(simulated?"simulation":demo==null?"game":"demo",options,Motor,()=>!finished&&target.Front,
                         ()=>!Idle,StartFromApi,CancelInput,simulated);
                    pipe=new PipeHost(target.Channel,DispatchApi);
                } catch(Exception){api=null;StartupError+="本地接口启动失败，未开启。仅可使用快捷键或面板。";}
            }
            timer.Start();Tick();RefreshHud();
        }
        string DispatchApi(string request) {
            var response=new TaskCompletionSource<string>();
            long requested=clock.ElapsedMilliseconds;
            if(finished || !IsHandleCreated)return Wire.Deny("CLOSED","会话已关闭。");
            try{
                BeginInvoke(new Action(delegate{
                    if(finished || api==null || clock.ElapsedMilliseconds-requested>350)
                        response.TrySetResult(Wire.Deny("EXPIRED","请求已过期，未发送。"));
                    else response.TrySetResult(api.Handle(request));
                }));
            }catch(InvalidOperationException){return Wire.Deny("CLOSED","会话已关闭。");}
            return response.Task.Wait(780)?response.Task.Result:Wire.Deny("UNKNOWN","未收到及时确认，请勿重放动作。");
        }
        bool StartFromApi(Command c){
            if(finished||!target.Front||!Idle)return false;
            Record("入口=本地接口 "+c.Label);
            long now=clock.ElapsedMilliseconds;
            if(!Motor.Start(c,now))return false;
            if(demo!=null)demo.Plan(c,"本地接口");
            if(c.Kind==Kind.Move) {
                Motor.Tick(now);
                if(!Motor.Moving && demo!=null)awaitingLastRaw=true;
                if(Motor.Error.Length!=0)return false;
            }
            Report("接口    "+c.Label);return true;
        }
        public void TogglePanel() {
            if(finished)return;
            panelHidden=!panelHidden;
            if(panelHidden) {
                bool hadFocus=Win.GetForegroundWindow()==Handle;
                Hide();if(hadFocus && target.Available)Win.SetForegroundWindow(target.Window);
            } else {Show();ClampToScreen();}
            Record("面板="+(panelHidden?"隐藏":"显示"));RefreshHud();Tick();
        }
        void RefreshHud() {
            if(finished)return;
            bool online=pipe!=null && pipe.Running;
            string access=online?"接口已开":(options.ApiEnabled?"接口故障":"接口关");
            string state=active?"就绪":panelFocus?"取回中":"暂停";
            if(tray!=null)tray.Text="键鼠助手 2.2 · "+state+" · "+options.GainLabel+" · "+access+
                (gameLog!=null?(gameLog.Good?" · 诊断中":" · 日志失败"):"")+(missing.Count>0?" · 热键冲突":"")+" · F9 面板 / F8 结束";
            if(demo!=null)demo.Hud(panelHidden,options.GainLabel,access,missing.Count>0?"冲突 "+String.Join(" ",missing.ToArray()):"");
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void WndProc(ref Message m) {
            if(m.Msg==Win.MouseActivate){m.Result=(IntPtr)3;return;} // MA_NOACTIVATE
            if(m.Msg==Win.Hot){HandleHot((int)m.WParam);m.Result=IntPtr.Zero;return;}
            if(m.Msg==0x7E && IsHandleCreated && timer!=null)BeginInvoke(new Action(ClampToScreen));
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button==MouseButtons.Left && e.Y<Sc(55) && e.X<Sc(278)) {
                Win.ReleaseCapture();Win.SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero);ClampToScreen();
            }
        }
        public void ClampToScreen(){
            var r=Screen.FromControl(this).WorkingArea;
            Location=new Point(Math.Max(r.Left,Math.Min(r.Right-Width,Left)),Math.Max(r.Top,Math.Min(r.Bottom-Height,Top)));
        }
        void KeyAt(float x,float y,float w,float h,string text,string key,Tone t=Tone.Plain,float sz=14,bool alt=false) {
            layout.Add(Add(x,y,w,h,text,t,delegate{
                int time=(key.Length==1 && "WASD".Contains(key))?options.Hold:85;
                Submit(Command.Key(key,time,alt),"面板");
            },sz));
        }
        void LineOfKeys(int y,string[] names) {
            float cell=360f/names.Length;
            for(int i=0;i<names.Length;i++)KeyAt(16+i*cell,y,cell-6,36,names[i],names[i],Tone.Plain,names.Length>9?12:13);
        }
        void BuildLayout() {
            SuspendLayout();
            foreach(var b in layout){Controls.Remove(b);b.Dispose();}layout.Clear();
            if(page==0) {
                string[] first={"W","A","S","D","Shift"};
                for(int i=0;i<5;i++)KeyAt(16+i*72,387,66,37,first[i],first[i],i<4?Tone.Teal:Tone.Plain);
                KeyAt(16,430,162,37,"空格 · 跳跃 / 滑翔","Space",Tone.Purple,13);
                string[] second={"E","Q","R","F"};
                for(int i=0;i<4;i++)KeyAt(184+i*48,430,42,37,second[i],second[i]);
                LineOfKeys(473,new[]{"1","2","3","4","5","X","Tab","Ctrl"});
            } else if(page==1) {
                LineOfKeys(387,new[]{"Q","W","E","R","T","Y","U","I","O","P"});
                LineOfKeys(430,new[]{"A","S","D","F","G","H","J","K","L"});
                LineOfKeys(473,new[]{"Z","X","C","V","B","N","M","Space"});
            } else {
                LineOfKeys(387,new[]{"1","2","3","4","5","6","7","8","9","0"});
                // F7/F8/F9 are reserved by the session, and F11 may toggle a display mode.
                LineOfKeys(430,new[]{"F1","F2","F3","F4","F5","F6","F10","Tab"});
                for(int i=0;i<4;i++)KeyAt(16+i*90,473,84,36,"Alt + "+(i+1),(i+1).ToString(),Tone.Purple,13,true);
            }
            ResumeLayout();Invalidate();
        }
        void RefreshLabels() {
            hotButton.Text=options.Shortcuts?"快捷键  开":"快捷键  关";
            hotButton.StyleTone=options.Shortcuts?Tone.Teal:Tone.Muted;
            invertButton.Text="反转 Y  "+(options.InvertY?"开":"关");
            gainButton.Text=options.GainLabel;
            duration.Text="WASD    "+options.Hold+" ms   ›";
            clickTime.Text="按住时长    "+options.Click+" ms   ›";
            RefreshHud();
            Invalidate();
        }
        void Gain(int d){options.GainIndex=Math.Max(0,Math.Min(Profile.Gains.Length-1,options.GainIndex+d));RefreshLabels();Report("灵敏度  "+options.GainLabel+"    ·    点倍率恢复 1.5×");}
        void ToggleKeys(){CancelInput();options.Shortcuts=!options.Shortcuts;Unbind();if(active||panelFocus)Bind();RefreshLabels();Record("快捷键启用="+options.Shortcuts);}
        const int BaseId=KeyMap.StartId;
        void Bind() {
            if(registered.Count>0 || finished)return;
            missing.Clear();
            for(int i=0;i<hotkeys.Length;i++){
                if(!options.Shortcuts && hotkeys[i]!=Keys.F8 && hotkeys[i]!=Keys.F9)continue;
                if(target.BindKey(Handle,BaseId+i,hotkeys[i]))registered.Add(BaseId+i);
                else {
                    int code=target is Target?Marshal.GetLastWin32Error():-1;
                    missing.Add(KeyMap.Name(hotkeys[i]));
                    Record("注册失败 键="+KeyMap.Name(hotkeys[i])+" 错误码="+code);
                }
            }
            Record("热键已注册="+registered.Count+" 失败="+missing.Count+" NumLock="+(Win.NumLock?"开":"关"));
            if(missing.Count>0)Report("热键不可用  "+String.Join(" ",missing.ToArray()),true);
            Invalidate();
        }
        void Unbind() {
            if(IsHandleCreated)foreach(int i in registered)target.FreeKey(Handle,i);
            if(registered.Count>0)Record("已注销本组热键 "+registered.Count);
            registered.Clear();missing.Clear();
            lastKeys=lastModifiers=0;
        }
        internal void HandleHot(int id) {
            int i=id-BaseId;
            if(finished||i<0||i>=hotkeys.Length)return;
            Keys k=hotkeys[i];
            if(!registered.Contains(id)){Record("丢弃未注册或过期的热键 "+KeyMap.Name(k));return;}
            Record("WM_HOTKEY 键="+KeyMap.Name(k)+" 动作="+KeyMap.Describe(k)+" 前台="+target.Front+
                " 修饰键="+ModNames(Mods()));
            if(k==Keys.F8){Stop();return;}
            if(!target.Front && Win.GetForegroundWindow()!=Handle){Report("已暂停，目标不在前台",true);return;}
            if(k==Keys.F9){TogglePanel();return;}
            if(!options.Shortcuts)return;
            int sourceBit=KeyMap.Source(k);
            if(sourceBit!=0){
                if(!target.Front && Win.GetForegroundWindow()==Handle && target.Available)Win.SetForegroundWindow(target.Window);
                if(!target.Front){Report("目标未获得焦点，视角未发送",true);return;}
                if(pending!=null && pending.Kind==Kind.Move)pending=null;
                if(Motor.Moving || awaitingLastRaw) {
                    Motor.CancelMotion();awaitingLastRaw=false;
                    if(demo!=null)demo.EndMove();
                }
                heldLook.Trigger(sourceBit,clock.ElapsedMilliseconds);
                return;
            }
            string via="快捷键 "+KeyMap.Name(k);
            switch(k){
                case Keys.F7:ToggleFocus();break;
                case Keys.Oemcomma:Turn(-22,0,via);break;
                case Keys.OemPeriod:Turn(22,0,via);break;
                case Keys.Home:Turn(-250,0,via);break;
                case Keys.End:Turn(250,0,via);break;
                case Keys.OemMinus:Gain(-1);break;
                case Keys.Oemplus:Gain(1);break;
                case Keys.NumPad5:Submit(Command.Key("S",options.Hold),via);break;
                case Keys.NumPad0:case Keys.OemPipe:case Keys.Insert:Submit(Command.Key("Space",85),via);break;
                case Keys.OemOpenBrackets:case Keys.NumPad1:Submit(Command.Mouse(0,options.Click),via);break;
                case Keys.OemCloseBrackets:case Keys.NumPad3:Submit(Command.Mouse(1,options.Click),via);break;
            }
        }
        void Report(string s,bool warn=false) {
            if(warn)Record("提示 "+s);
            status=s;alert=warn;reportUntil=clock.ElapsedMilliseconds+(warn?4900:2700);
            Invalidate(At(0,604,W,H-604));
        }
        public void ToggleFocus() {
            if(finished)return;
            CancelInput();
            if(target.Front) {
                if(panelHidden){panelHidden=false;Show();ClampToScreen();RefreshHud();}
                Win.SetForegroundWindow(Handle);
                if(Win.GetForegroundWindow()!=Handle)Report("未能取回面板，请手动切换窗口",true);
            } else if(target.Available) {
                Win.SetForegroundWindow(target.Window);
                if(!target.Front)Report("请手动切回目标窗口",true);
            } else Report("请先还原目标窗口",true);
            Tick();
        }
        public void Turn(int x,int y,string via="面板") { Submit(Command.Turn(options.Scale(x,y),Math.Max(Math.Abs(x),Math.Abs(y))),via); }
        public void Submit(Command c,string via) {
            if(finished)return;
            Record("请求 入口="+via+" 动作="+c.Label+" 修饰键="+ModNames(Mods()));
            if(c.Kind==Kind.Wheel && demo==null){Report("滚轮留给游戏使用",true);return;}
            if(c.Kind==Kind.Move && Mods()!=0){Report("请松开修饰键后再滑动",true);return;}
            if(c.Kind==Kind.Move && heldLook.Active){Report("请先松开方向键",true);return;}
            if(!target.Available) {Report("请先还原目标窗口",true);return;}
            if(pending!=null){Report("正在处理上一个动作",true);return;}
            bool hadPanel=Win.GetForegroundWindow()==Handle;
            if(!target.Front && !hadPanel){Report("已暂停，请先点“回到目标”",true);return;}
            if(hadPanel && !target.Front) {
                Win.SetForegroundWindow(target.Window);
                if(!target.Front){Report("没有拿到焦点，本次未发送",true);return;}
            }
            long now=clock.ElapsedMilliseconds;
            // Let the original UI mouse-up finish before checking the pointer or dispatching a click.
            due=now+(hadPanel?110:28);deadline=now+460;
            pending=c;source=via;
        }
        public void CancelInput() {CancelBecause("已取消");}
        void CancelBecause(string why){
            if(pending!=null || Motor.Moving || Motor.Active!=0 || heldLook.Active)Record("中止 "+why);
            pending=null;heldLook.Cancel(clock.ElapsedMilliseconds,why);Motor.Cancel();if(demo!=null)demo.EndMove();Pad.ResetPad();
        }
        public void Tick() {
            if(finished)return;
            if(!target.Exists){Stop();return;}
            if(awaitingLastRaw && demo!=null){awaitingLastRaw=false;demo.EndMove();}
            bool front=target.Front;
            bool inside=Win.GetForegroundWindow()==Handle;
            if(firstState||inside!=panelFocus || front!=active){
                firstState=false;
                panelFocus=inside;active=front;
                string why=front?"目标前台":inside?"面板焦点，目标暂停":target.Available?"已暂停，其他窗口前台":"已暂停，目标最小化、不可见或被禁用";
                Record("状态="+why+" 隐藏面板="+panelHidden);
                if(!active)CancelBecause(why);
                if(active||inside)Bind();else Unbind();
                focusButton.Text=active?(options.Shortcuts?"取回面板  F7":"取回面板"):"回到目标";
                RefreshHud();
                Invalidate();
            }
            if((front || inside) && output.Down(Keys.Escape)){Stop();return;}
            long now=clock.ElapsedMilliseconds;
            ObserveViewState();
            heldLook.Tick(now);
            if(demo!=null)demo.AuditHold();
            if(!front && pending!=null){CancelInput();Report("焦点已改变，操作已取消",true);}
            if(front && pending!=null && now>=due) {
                Command c=pending;pending=null;
                if(now>deadline){Report("指令超时，已丢弃",true);}
                else if(Motor.Start(c,now)) {
                    if(demo!=null)demo.Plan(c,source);
                    Report("已发送    "+c.Label);
                } else Report(Motor.Error,true);
            }
            if(Motor.Moving || Motor.Active>0) {
                bool moving=Motor.Moving;
                Motor.Tick(now);
                if(moving && !Motor.Moving && demo!=null)awaitingLastRaw=true;
                if(Motor.Error.Length>0 && !alert)Report(Motor.Error,true);
            }
            if(Motor.Fault){Stop();return;}
            if(status.Length>0 && now>reportUntil){status="";alert=false;Invalidate(At(0,605,W,H-605));}
        }
        public void Shutdown() {
            if(finished)return;
            finished=true;timer.Stop();timer.Dispose();Unbind();pending=null;
            heldLook.Cancel(clock.ElapsedMilliseconds,"会话结束");Motor.Dispose();
            if(pipe!=null){pipe.Dispose();pipe=null;}api=null;
            if(tray!=null){tray.Visible=false;tray.Dispose();tray=null;}
            if(trayMenu!=null){trayMenu.Dispose();trayMenu=null;}
            if(demo!=null && !demo.IsDisposed)demo.EndMove();
            Record("会话已结束，滚轮未绑定到视角");
            if(gameLog!=null){gameLog.Dispose();gameLog=null;}
        }
        public void Stop() {if(finished)return;Shutdown();ExitSession();}
        protected override void OnFormClosing(FormClosingEventArgs e) {
            if(!finished){e.Cancel=true;BeginInvoke(new Action(Stop));return;}
            base.OnFormClosing(e);
        }
        protected override void Render(Graphics g) {
            Ink.Frame(g,Ink.Line,.5f,.5f,W-1,H-1,0);
            Ink.Mark(g,16,14,32);Ink.Text(g,"视角控制",55,10,86,38,17,Ink.White,true);
            string tag=panelFocus?"操作中":active?(demo==null?"原神":"测试台"):"已暂停";
            Ink.Dot(g,active?Ink.Mint:Ink.Amber,147,30,3.5f);
            Ink.Text(g,tag,157,14,62,32,12,active?Ink.Mint:Ink.Amber,true);
            Ink.Text(g,"灵敏度",16,102,79,34,14,Ink.Dim,true);
            Ink.Text(g,new[]{"常用键","字母键","组合键"}[page],16,347,70,36,14,Ink.Dim,true);
            Ink.Text(g,demo==null?"鼠标 · 滚轮留给游戏":"鼠标 · 仅本地测试",16,520,173,36,13,Ink.Dim,true);
            Ink.LineTo(g,Ink.Line,16,614,W-16,614);
            string msg=status;
            if(String.IsNullOrEmpty(msg)) {
                if(missing.Count>0)msg="热键冲突  "+String.Join(" ",missing.ToArray());
                else if(panelFocus)msg="滑动或点按后自动回到目标窗口";
                else if(!active)msg="已暂停  ·  请先回到目标窗口";
                else msg=demo!=null?"仅操作本地测试台":"仅在原神前台发送输入";
            }
            Ink.Text(g,msg,16,618,355,30,14,alert||missing.Count>0?Ink.Amber:Ink.Mint,true);
            Ink.Text(g,options.Shortcuts?"视角    ← → ↑ ↓    或    小键盘 4 / 6 / 8 / 2":"快捷键已关闭，F8、F9 仍可用",
                16,648,357,22,12,Ink.Dim);
            Ink.Text(g,"F8 或 Esc 结束    ·    − / = 调节灵敏度    ·    F9 隐藏",16,670,357,23,12,Ink.Ghost);
        }
    }
}
