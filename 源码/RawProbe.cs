#if RAWPROBE
using System;
using System.Drawing;
using System.Windows.Forms;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Collections.Generic;
namespace InputDeck {
    class DemoWindow:Form {
        readonly Timer timer=new Timer{Interval=130};
        Target target; Engine engine;
        Point before;
        int n, wait;
        [STAThread] static void Main() {
            Console.SetOut(new System.IO.StreamWriter(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"位移探针.txt"),false,new System.Text.UTF8Encoding(true)){AutoFlush=true});
            Application.EnableVisualStyles();Application.Run(new DemoWindow());
        }
        public DemoWindow() {
            Text="本地相对位移测试";ClientSize=new Size(620,270); StartPosition=FormStartPosition.CenterScreen;
            Font=new Font("Microsoft YaHei UI",14f);BackColor=Color.FromArgb(23,34,49);ForeColor=Color.White;
            Controls.Add(new Label{Dock=DockStyle.Top,Height=65,Text="  正在校验本地鼠标位移 …",TextAlign=ContentAlignment.MiddleLeft});
            Shown+=delegate{
                Win.GetCursorPos(out before);target=Target.ForDemo(this);
                engine=new Engine(new WindowsOutput(target));
                Console.WriteLine("sizes "+Win.PacketSize+" "+Win.RawSize+" "+Win.HeaderSize+" raw on "+Win.RawDevice(Handle,true));
                Activate();timer.Start();
            };
            timer.Tick+=delegate {
                if(!target.Front && n==0 && ++wait<200)return;
                if(!target.Front) {Console.WriteLine("No focus, abort");Close();return;}
                n++;
                if(n==1)Console.WriteLine("ready "+target.PreparePointer(true));
                if(n==2)Console.WriteLine("move "+engine.Start(Command.Turn(new Point(12,-7)),0));
                if(n==3)Console.WriteLine("move "+engine.Start(Command.Turn(new Point(-12,7)),130));
                engine.Tick(130*Math.Max(n-2,0));
                if(n>=6)Close();
            };
            FormClosing+=delegate {
                timer.Stop();if(engine!=null)engine.Dispose();Win.RawDevice(Handle,false);
                if(target!=null && target.Front && target.PointerInClient())Win.SetCursorPos(before.X,before.Y);
            };
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==Win.Raw) {
                Win.RawPacket p;
                if(Win.ReadMouse(m.LParam,out p))Console.WriteLine("raw "+n+" flags="+p.mouse.flags+" dev="+p.header.device+" extra="+p.mouse.extra+" tag="+Win.GetMessageExtraInfo()+" dx="+p.mouse.x+" dy="+p.mouse.y);
            }
            if(m.Msg==0x200)Console.WriteLine("move msg "+n+" "+Win.GetMessageExtraInfo()+" "+(short)m.LParam.ToInt64()+" "+(short)(m.LParam.ToInt64()>>16));
            base.WndProc(ref m);
        }
    }
}
#endif
