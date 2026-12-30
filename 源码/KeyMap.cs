using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;

namespace InputDeck {
    // Physical source identity is separate from movement direction. Both key groups can
    // be held, but holding two aliases never doubles the requested speed.
    internal static class KeyMap {
        public const int StartId=0x43D0;
        public static readonly Keys[] ViewKeys={Keys.Left,Keys.Right,Keys.Up,Keys.Down,
                                                Keys.NumPad4,Keys.NumPad6,Keys.NumPad8,Keys.NumPad2};
        public static readonly Keys[] Shortcuts=Build();
        private static Keys[] Build(){
            var a=new List<Keys>{Keys.F8,Keys.F9,Keys.F7};
            a.AddRange(ViewKeys);
            a.AddRange(new[]{Keys.Oemcomma,Keys.OemPeriod,Keys.Home,Keys.End,
                Keys.OemOpenBrackets,Keys.OemCloseBrackets,Keys.OemMinus,Keys.Oemplus,
                Keys.NumPad0,Keys.NumPad1,Keys.NumPad3,Keys.NumPad5,Keys.OemPipe,Keys.Insert});
            if(new HashSet<Keys>(a).Count!=a.Count)throw new InvalidOperationException("快捷键重复。");
            return a.ToArray();
        }
        public static int Source(Keys k) {int i=Array.IndexOf(ViewKeys,k);return i<0?0:(1<<i);}
        public static int Directions(int sources) {return (sources | (sources>>4))&15;}
        public static int Sampling(IOutput output,int mask=255) {
            int state=0;
            for(int i=0;i<ViewKeys.Length;i++){
                int bit=1<<i;
                if((bit&mask)!=0 && output.Down(ViewKeys[i]))state|=bit;
            }
            return state;
        }
        public static string Name(Keys k) {
            switch(k) {
                case Keys.Left:return "Left(←)";
                case Keys.Right:return "Right(→)";
                case Keys.Up:return "Up(↑)";
                case Keys.Down:return "Down(↓)";
                case Keys.OemOpenBrackets:return "[";
                case Keys.OemCloseBrackets:return "]";
                case Keys.Oemcomma:return ",";
                case Keys.OemPeriod:return ".";
                case Keys.OemPipe:return "\\";
                case Keys.OemMinus:return "-";
                case Keys.Oemplus:return "=";
                case Keys.Insert:return "Insert";
            }
            return k.ToString();
        }
        public static string Sources(int bits) {
            var s=new List<string>();
            for(int i=0;i<ViewKeys.Length;i++)if((bits&(1<<i))!=0)s.Add(Name(ViewKeys[i]));
            return String.Join("+",s.ToArray());
        }
        public static string Arrow(int mask) {
            return ((mask&1)!=0?"左":"")+((mask&2)!=0?"右":"")+((mask&4)!=0?"上":"")+((mask&8)!=0?"下":"");
        }
        public static string Describe(Keys k) {
            int src=Source(k);
            if(src!=0)return "视角向"+Arrow(Directions(src))+"，按住连续、松开停止";
            switch(k){
                case Keys.F7:return "取回面板";
                case Keys.F8:return "结束控制";
                case Keys.F9:return "显示或隐藏面板";
                case Keys.Oemcomma:return "视角左微调";
                case Keys.OemPeriod:return "视角右微调";
                case Keys.Home:return "视角左大转";
                case Keys.End:return "视角右大转";
                case Keys.OemOpenBrackets:case Keys.NumPad1:return "鼠标左键";
                case Keys.OemCloseBrackets:case Keys.NumPad3:return "鼠标右键";
                case Keys.NumPad0:case Keys.OemPipe:case Keys.Insert:return "空格";
                case Keys.NumPad5:return "S 后退";
                case Keys.OemMinus:return "降低灵敏度";
                case Keys.Oemplus:return "提高灵敏度";
                default:throw new InvalidOperationException("缺少热键定义");
            }
        }
        public static string Probe(out int failures) {
            // Independent registration test. No event loop, no synthetic keys, no setting changes.
            var sb=new StringBuilder();
            var list=new List<int>();
            failures=0;
            sb.AppendLine("2.2  Windows 热键检查    "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("当前账户权限="+(Win.Elevated?"管理员":"普通")+"    NumLock="+(Win.NumLock?"开":"关"));
            sb.AppendLine("仅检测系统热键能否注册，无法判断游戏内部是否另有绑定。未发送键盘或鼠标输入。");
            var results=new int[Shortcuts.Length];
            try {
                for(int i=0;i<Shortcuts.Length;i++){
                    if(Win.RegisterHotKey(IntPtr.Zero,StartId+i,0x4000,(uint)Shortcuts[i])){list.Add(StartId+i);continue;}
                    int err=Marshal.GetLastWin32Error();results[i]=err==0?-1:err;
                }
            } finally {
                foreach(int id in list)if(!Win.UnregisterHotKey(IntPtr.Zero,id))failures++;
            }
            for(int i=0;i<Shortcuts.Length;i++){
                if(results[i]!=0)failures++;
                sb.AppendLine((results[i]==0?"可注册":"失败 "+results[i])+"    "+Name(Shortcuts[i])+"    "+Describe(Shortcuts[i]));
            }
            sb.AppendLine("注册成功 "+list.Count+" / "+Shortcuts.Length+"，注册或释放异常 "+failures+"。");
            sb.AppendLine("未注册主键盘数字、Page Up、Page Down 或滚轮。NumLock 只读，助手不会切换键盘模式。");
            return sb.ToString();
        }
    }
}
