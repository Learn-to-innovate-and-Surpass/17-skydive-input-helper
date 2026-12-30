using System;
using System.Drawing;
using System.Windows.Forms;

namespace InputDeck {
    // The WM_HOTKEY event starts a direction. Subsequent samples use only the high bit of
    // GetAsyncKeyState. There is no delayed movement queue for a held key.
    internal sealed class HoldStats {
        public long Start,End;
        public int Packets,X,Y,Mask,HighSamples,SourceMask,Attempts;
        public string Reason="";
        public long Ms {get{return Math.Max(0,End-Start);}}
        public string Direction {get{return KeyMap.Arrow(Mask);}}
    }
    internal sealed class HoldLook {
        readonly IOutput output;
        readonly Profile profile;
        readonly Engine engine;
        int armed;
        bool block;
        long last;
        double fracX,fracY;
        public HoldStats Current {get;private set;}
        public bool Active {get{return Current!=null;}}
        public Action<HoldStats> Started=delegate{};
        public Action<HoldStats> Updated=delegate{};
        public Action<HoldStats> Stopped=delegate{};
        public Action<string> Declined=delegate{};
        public HoldLook(IOutput o,Profile p,Engine motor){output=o;profile=p;engine=motor;}
        int Physical() {return KeyMap.Sampling(output);}
        string Gate() {
            if(!output.Front)return "目标不在前台";
            if(engine.Fault)return "输入引擎已停用";
            if(output.Down(Keys.Escape))return "Esc 取消";
            if(output.Down(Keys.LMenu)||output.Down(Keys.RMenu))return "Alt 按住";
            if(output.Down(Keys.LControlKey)||output.Down(Keys.RControlKey))return "Ctrl 按住";
            if(output.Down(Keys.LWin)||output.Down(Keys.RWin))return "Win 按住";
            return "";
        }
        public void Finish(long now,string reason) {
            armed=0;fracX=fracY=0;
            var item=Current;Current=null;
            if(item!=null){item.End=now;item.Reason=reason;Stopped(item);}
        }
        public void Cancel(long now,string reason) {
            if(Active)block=true;
            Finish(now,reason);
        }
        public void Trigger(int bit,long now) {
            if(bit<1 || bit>128 || (bit&(bit-1))!=0){Declined("未定义的方向来源");return;}
            if(block){Declined("上次中止后，请先松开方向键");return;}
            string gate=Gate();if(gate.Length!=0){Declined(gate);return;}
            int held=Physical();
            bool tap=(held&bit)==0;
            if(!Active) {
                engine.CancelMotion();
                if(!output.Prepare(true)){Declined("无法定位到目标客户区，请检查遮挡与焦点");return;}
                if(!output.UnderPointer()){Declined("指针未命中目标客户区");return;}
                gate=Gate();if(gate.Length!=0){Declined(gate);return;}
                Current=new HoldStats{Start=now,End=now,Mask=KeyMap.Directions(bit),SourceMask=bit};
                last=now;Started(Current);
            }
            if(tap && armed!=0){Declined("另一方向尚未松开，本次短按未叠加");return;}
            armed|=bit;
            Current.SourceMask|=bit;
            Current.Mask|=KeyMap.Directions(bit);
            if(Current.Packets==0){
                // If key-up arrived before WM_HOTKEY was processed, emit at most one tap step.
                if(!tap)Current.HighSamples++;
                Step(tap?bit:held&armed,13,now,tap);
                if(tap && Active)Finish(now,"短按");
            }
        }
        public void Tick(long now) {
            if(block){if(output.Front && Physical()==0)block=false;return;}
            if(!Active)return;
            string gate=Gate();if(gate.Length!=0){Cancel(now,gate);return;}
            int state=Physical()&armed;armed=state;
            if(state==0){Finish(now,"已松开");return;}
            long elapsed=now-last;
            if(elapsed<6)return;
            if(elapsed>260){Cancel(now,"响应超时，松开后重试");return;}
            last=now;Current.HighSamples++;
            Step(state,(int)Math.Min(elapsed,32),now,false);
        }
        void Step(int sources,int ms,long now,bool tap) {
            int bits=KeyMap.Directions(sources);
            int sx=((bits&2)!=0?1:0)-((bits&1)!=0?1:0);
            int sy=((bits&8)!=0?1:0)-((bits&4)!=0?1:0);
            Current.End=now;
            if(sx==0 && sy==0){fracX=fracY=0;Updated(Current);return;}
            double scale=ms*.001*profile.Gain*(sx!=0&&sy!=0?.7071067811865475:1);
            fracX=sx==0?0:fracX+sx*640*scale;
            fracY=sy==0?0:fracY+sy*(profile.InvertY?-1:1)*460*scale;
            int dx=(int)Math.Round(fracX),dy=(int)Math.Round(fracY);
            fracX-=dx;fracY-=dy;
            if(dx==0&&dy==0)return;
            string gate=Gate();if(gate.Length!=0){Cancel(now,gate);return;}
            if(!output.UnderPointer()){Cancel(now,"指针离开目标客户区或窗口被遮挡");return;}
            // Check again *after* pointer validation: a key-up must not enqueue any tail.
            int actual=tap?sources:(Physical()&armed);
            if(!tap && actual!=sources) {
                armed=actual;
                fracX=fracY=0;
                if(armed==0)Finish(now,"已松开");
                return;
            }
            Current.Attempts++;
            if(!engine.Immediate(dx,dy)){Cancel(now,engine.Error.Length==0?"输入失败":engine.Error);return;}
            Current.Packets++; Current.X+=dx; Current.Y+=dy;Updated(Current);
        }
    }
}
