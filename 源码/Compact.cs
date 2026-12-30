using System;
using System.Drawing;
using System.Windows.Forms;

namespace InputDeck {
    // Visible only while idle. During an active session only the notification area icon remains.
    internal sealed class Compact:CanvasForm {
        readonly ContextMenuStrip menu;
        readonly Home main;
        readonly ToolTip tip;
        bool moved,drag;
        Point origin,anchor;
        public Compact(Home home):base(62,66,Ink.Fit(62,66),"键鼠助手 · 待机",true) {
            main=home;TopMost=true;ShowInTaskbar=false;Cursor=Cursors.Hand;
            var r=Screen.PrimaryScreen.WorkingArea;
            Location=new Point(r.Right-Width-18,r.Top+Sc(84));
            tip=new ToolTip{InitialDelay=350,ReshowDelay=200};
            tip.SetToolTip(this,"键鼠助手 · 单击选择目标，按住拖动");
            AccessibleRole=AccessibleRole.PushButton;AccessibleName="键鼠助手待机，单击选择目标";
            menu=new ContextMenuStrip();
            menu.Font=new Font("Microsoft YaHei UI",10f);
            menu.Items.Add("打开本地测试台",null,delegate{main.StartDemo(false);});
            menu.Items.Add("本地按住诊断（保存记录）",null,delegate{main.StartDemo(true);});
            menu.Items.Add("检查并连接原神",null,delegate{main.Connect();});
            menu.Items.Add("原神视角诊断（保存记录）",null,delegate{main.Connect(true);});
            menu.Items.Add("检查热键占用（不发输入）",null,delegate{
                int failures;string detail=KeyMap.Probe(out failures);
                MessageBox.Show(this,detail,"热键占用检查",MessageBoxButtons.OK,failures==0?MessageBoxIcon.Information:MessageBoxIcon.Warning);
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("展开设置与接口",null,delegate{main.ShowOptions();});
            menu.Items.Add("退出助手",null,delegate{main.Close();});
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void Render(Graphics g) {
            Ink.Box(g,Ink.Card,0,0,CW,CH,0);Ink.Frame(g,Ink.Line,.5f,.5f,CW-1,CH-1,0);
            Ink.Mark(g,14,7,34);Ink.Mid(g,"待机 2.2",0,42,CW,21,11,Ink.White,true);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);origin=Cursor.Position;anchor=Location;drag=true;moved=false;Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);if(!drag||!Capture)return;
            var p=Cursor.Position;var diff=new Size(p.X-origin.X,p.Y-origin.Y);
            if(Math.Abs(diff.Width)+Math.Abs(diff.Height)>5)moved=true;
            if(moved)Location=anchor+diff;
        }
        protected override void OnMouseUp(MouseEventArgs e){
            base.OnMouseUp(e);drag=false;Capture=false;
            if(!moved){Activate();menu.Show(this,new Point(CW/2,Height));}else FitScreen();
        }
        public void FitScreen() {
            var a=Screen.FromControl(this).WorkingArea;
            Location=new Point(Math.Max(a.Left,Math.Min(Left,a.Right-Width)),Math.Max(a.Top,Math.Min(Top,a.Bottom-Height)));
        }
        protected override void OnFormClosing(FormClosingEventArgs e){
            if(!main.IsDisposed && !main.Disposing && e.CloseReason==CloseReason.UserClosing) {
                e.Cancel=true;BeginInvoke(new Action(main.Close));return;
            }
            base.OnFormClosing(e);
        }
        protected override void Dispose(bool release) {
            if(release){if(menu!=null)menu.Dispose();if(tip!=null)tip.Dispose();}
            base.Dispose(release);
        }
    }
}
