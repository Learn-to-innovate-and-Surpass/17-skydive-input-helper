using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace InputDeck {
    internal static class Ink {
        public static readonly Color Base=C(0x0D1421), Card=C(0x141F31), Raised=C(0x1F2E43),
            Line=C(0x314158), White=C(0xF2F6FD), Dim=C(0xAFBED3), Ghost=C(0x8295AF),
            Mint=C(0x6EE6CB), Deep=C(0x0C2C2B), Green=C(0x183D40), Purple=C(0xC6BDFF),
            Violet=C(0x333258), Rose=C(0xFFB7B6), Warn=C(0x452A35), Amber=C(0xF4CE88);
        public static Color C(int rgb){return Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255);}
        public static Color Fade(Color c,int alpha){return Color.FromArgb(Math.Min(255,Math.Max(0,alpha)),c);}
        public static void Setup(Graphics g) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }
        public static GraphicsPath Shape(float x,float y,float w,float h,float r) {
            var p=new GraphicsPath(); float d=Math.Min(2*r,Math.Min(w,h));
            if(d<1){p.AddRectangle(new RectangleF(x,y,w,h));return p;}
            p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
        }
        public static void Box(Graphics g,Color c,float x,float y,float w,float h,float r=10) {
            using(var b=new SolidBrush(c))using(var p=Shape(x,y,w,h,r))g.FillPath(b,p);
        }
        public static void Frame(Graphics g,Color c,float x,float y,float w,float h,float r=10,float t=1) {
            using(var pen=new Pen(c,t))using(var p=Shape(x,y,w,h,r))g.DrawPath(pen,p);
        }
        public static void LineTo(Graphics g,Color c,float x1,float y1,float x2,float y2,float t=1) {
            using(var p=new Pen(c,t))g.DrawLine(p,x1,y1,x2,y2);
        }
        public static void Dot(Graphics g,Color c,float x,float y,float r) {
            using(var b=new SolidBrush(c))g.FillEllipse(b,x-r,y-r,r*2,r*2);
        }
        public static void Text(Graphics g,string text,float x,float y,float w,float h,float px,Color c,
                                bool strong=false,StringAlignment align=StringAlignment.Near,string face="Microsoft YaHei UI") {
            if(String.IsNullOrEmpty(text))return;
            using(var font=new Font(face,px,strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
            using(var brush=new SolidBrush(c))
            using(var fmt=new StringFormat {Alignment=align,LineAlignment=StringAlignment.Center,
                    FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter}) {
                g.DrawString(text,font,brush,new RectangleF(x,y,w,h),fmt);
            }
        }
        public static void Mid(Graphics g,string t,float x,float y,float w,float h,float px,Color c,bool bold=false) {
            Text(g,t,x,y,w,h,px,c,bold,StringAlignment.Center);
        }
        public static void Mark(Graphics g,float x,float y,float size) {
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/40f,size/40f);
            Box(g,Mint,0,0,40,40,12);
            using(var p=new Pen(Deep,2.4f)){
                g.DrawEllipse(p,9,9,22,22);
                g.DrawLine(p,20,5,20,12);g.DrawLine(p,20,28,20,35);
                g.DrawLine(p,5,20,12,20);g.DrawLine(p,28,20,35,20);
            }
            Dot(g,Deep,20,20,3);g.Restore(state);
        }
        public static float Fit(int width,int height) {
            float dpi=1;
            using(var g=Graphics.FromHwnd(IntPtr.Zero))dpi=g.DpiX/96f;
            Rectangle area=Screen.PrimaryScreen.WorkingArea;
            return Math.Max(.58f,Math.Min(Math.Min((area.Width-48f)/width,(area.Height-64f)/height),Math.Min(1.75f,dpi)));
        }
    }
    internal enum Tone { Plain, Teal, Purple, Main, Muted, Stop }
    internal sealed class DeckButton:Button {
        readonly float zoom,px;
        bool over,pressed;
        Tone tone;
        public Tone StyleTone {get{return tone;}set{tone=value;Invalidate();}}
        public DeckButton(float scale,string label,float font,Tone style,Action click) {
            zoom=scale;px=font;tone=style;
            Text=label;
            FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            SetStyle(ControlStyles.Selectable,false);
            TabStop=false;Cursor=Cursors.Hand;
            AccessibleRole=AccessibleRole.PushButton;
            ForeColor=Ink.White;BackColor=Ink.Card;UseVisualStyleBackColor=false;
            Click+=delegate{click();};
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);over=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);over=false;pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
#if TESTS
        public void TestAction(){if(Enabled)OnClick(EventArgs.Empty);}
#endif
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g=e.Graphics;Ink.Setup(g);g.Clear(Parent.BackColor);g.ScaleTransform(zoom,zoom);
            float w=Width/zoom,h=Height/zoom;
            Color bg=Ink.Raised,fg=Ink.White;
            switch(tone){
                case Tone.Teal:bg=Ink.Green;fg=Ink.Mint;break;
                case Tone.Purple:bg=Ink.Violet;fg=Ink.Purple;break;
                case Tone.Main:bg=Ink.Mint;fg=Ink.Deep;break;
                case Tone.Muted:bg=Ink.Card;fg=Ink.Dim;break;
                case Tone.Stop:bg=Ink.Warn;fg=Ink.Rose;break;
            }
            if(!Enabled){bg=Ink.Card;fg=Ink.Ghost;}
            Ink.Box(g,bg,0,0,w,h,8);
            if(over && Enabled)Ink.Box(g,Ink.Fade(pressed?Color.Black:Color.White,pressed?44:16),0,0,w,h,8);
            if(tone!=Tone.Main)Ink.Frame(g,over&&Enabled?Ink.Mint:Ink.Fade(fg,26),.6f,.6f,w-1.2f,h-1.2f,8);
            Ink.Mid(g,Text,1,pressed?1:0,w-2,h,px,fg,true);
        }
    }
    internal abstract class CanvasForm:Form {
        public readonly float Zoom;
        public readonly int CW,CH;
        public int Sc(float n){return (int)Math.Round(n*Zoom);}
        public Rectangle At(float x,float y,float w,float h){return Rectangle.FromLTRB(Sc(x),Sc(y),Sc(x+w),Sc(y+h));}
        protected CanvasForm(int w,int h,float scale,string title,bool floating=false) {
            Zoom=scale;CW=w;CH=h;
            AutoScaleMode=AutoScaleMode.None;
            Text=title; AccessibleName=title; BackColor=Ink.Base;ForeColor=Ink.White;
            FormBorderStyle=floating?FormBorderStyle.None:FormBorderStyle.FixedSingle;
            StartPosition=FormStartPosition.Manual;MaximizeBox=false;MinimizeBox=!floating;
            ClientSize=new Size(Sc(w),Sc(h));DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw,true);
            try{Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
        }
        protected DeckButton Add(float x,float y,float w,float h,string title,Tone t,Action click,float font=14) {
            var b=new DeckButton(Zoom,title,font,t,click);
            b.Bounds=At(x,y,w,h);Controls.Add(b);return b;
        }
        public DeckButton FindButton(string text) {
            foreach(Control c in Controls) if(c is DeckButton && c.Visible && c.Text==text)return (DeckButton)c;
            return null;
        }
        public void Center() {
            Rectangle r=Screen.PrimaryScreen.WorkingArea;Location=new Point(r.Left+(r.Width-Width)/2,r.Top+(r.Height-Height)/2);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var state=e.Graphics.Save();Ink.Setup(e.Graphics);e.Graphics.ScaleTransform(Zoom,Zoom);
            Render(e.Graphics);e.Graphics.Restore(state);base.OnPaint(e);
        }
        protected abstract void Render(Graphics g);
#if TESTS
        public void PaintLayout(Graphics canvas) {
            var state=canvas.Save();Ink.Setup(canvas);canvas.ScaleTransform(Zoom,Zoom);Render(canvas);canvas.Restore(state);
        }
#endif
    }
    internal sealed class SwipePad:Control {
        readonly float zoom;
        bool dragging; Point start,current;
        public Action<Point> OnSwipe=delegate{};
        public SwipePad(float z) {
            zoom=z;DoubleBuffered=true;BackColor=Ink.Base;Cursor=Cursors.Cross;
            AccessibleName="滑动区，按住左键拖动并松开来转视角"; AccessibleRole=AccessibleRole.Pane;
            SetStyle(ControlStyles.Selectable,false);
        }
        public void ResetPad(){dragging=false;Capture=false;Invalidate();}
#if TESTS
        public void CheckGesture(Point first,Point last) {
            start=first;dragging=true;
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,last.X,last.Y,0));
        }
#endif
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
            start=current=e.Location;dragging=true;Capture=true;Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e); if(dragging){current=e.Location;Invalidate();}
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e); if(!Capture && dragging){dragging=false;Invalidate();}
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(!dragging || e.Button!=MouseButtons.Left){base.OnMouseUp(e);return;}
            var p=e.Location;dragging=false;Capture=false;Invalidate();base.OnMouseUp(e);
            int dx=(int)Math.Round((p.X-start.X)/zoom),dy=(int)Math.Round((p.Y-start.Y)/zoom);
            if(Math.Abs(dx)+Math.Abs(dy)<4) {
                dx=(int)Math.Round((p.X-Width/2f)/zoom);
                dy=(int)Math.Round((p.Y-Height/2f)/zoom);
                if(Math.Abs(dx)+Math.Abs(dy)<8)return;
            }
            if(Math.Abs(dy)*7<Math.Abs(dx))dy=0;
            if(Math.Abs(dx)*7<Math.Abs(dy))dx=0;
            OnSwipe(new Point(Math.Min(360,Math.Max(-360,dx)),Math.Min(200,Math.Max(-200,dy))));
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;Ink.Setup(g);g.ScaleTransform(zoom,zoom);
            float w=Width/zoom,h=Height/zoom;
            Ink.Box(g,Ink.C(0x112936),0,0,w,h,12);
            for(int i=-11;i<=11;i++)for(int j=-3;j<=3;j++)Ink.Dot(g,Ink.C(0x28505A),w/2+i*14,h/2+j*14,.92f);
            Ink.Frame(g,dragging?Ink.Mint:Ink.C(0x285659),.6f,.6f,w-1.2f,h-1.2f,12);
            if(!dragging) {
                Ink.Mid(g,"滑动区",0,h/2-29,w,30,18,Ink.Mint,true);
                Ink.Mid(g,"按住左键拖动，松开转向",0,h/2+3,w,24,13,Ink.Dim);
                foreach(int sign in new[]{-1,1}) {
                    float x=w/2+sign*(w/2-23),y=h/2;
                    Ink.LineTo(g,Ink.Mint,x,y,x-sign*9,y-8,2);
                    Ink.LineTo(g,Ink.Mint,x,y,x-sign*9,y+8,2);
                    Ink.LineTo(g,Ink.Mint,x,y,x-sign*32,y,2);
                }
            } else {
                float x=start.X/zoom,y=start.Y/zoom,x2=current.X/zoom,y2=current.Y/zoom;
                Ink.LineTo(g,Ink.Mint,x,y,x2,y2,2.5f);Ink.Dot(g,Ink.Mint,x,y,3);Ink.Dot(g,Ink.White,x2,y2,5);
            }
        }
    }
}
