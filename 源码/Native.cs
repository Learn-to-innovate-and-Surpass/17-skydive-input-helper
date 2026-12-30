using System;
using System.Text;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace InputDeck {
    // Windows x64. No hooks, services, device drivers, settings, or direct input to other processes.
    internal static class Win {
        internal const uint Move=1, LDown=2, LUp=4, RDown=8, RUp=16, MDown=32, MUp=64,
            Wheel=0x800, NoCoalesce=0x2000;
        internal const uint Ext=1, KeyUp=2, Scan=8;
        internal const int Hot=0x312, Raw=0xFF, MouseActivate=0x21;
        internal const uint Mark=0x534B594D; // Used to tell our own events apart in the local viewer.
        [StructLayout(LayoutKind.Sequential)]
        internal struct Mouse { public int dx,dy; public uint data,flags,time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Keyboard { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
        [StructLayout(LayoutKind.Explicit)]
        internal struct Payload {
            [FieldOffset(0)] public Mouse mouse;
            [FieldOffset(0)] public Keyboard keyboard;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Packet { public uint type; public Payload data; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect { public int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Device { public ushort page,usage; public uint flags; public IntPtr window; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct RawHeader { public uint type,size; public IntPtr device,wParam; }
        [StructLayout(LayoutKind.Explicit)]
        internal struct RawMouse {
            [FieldOffset(0)] public ushort flags;
            [FieldOffset(4)] public ushort buttons;
            [FieldOffset(6)] public short buttonData;
            [FieldOffset(12)] public int x;
            [FieldOffset(16)] public int y;
            [FieldOffset(20)] public uint extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct RawPacket { public RawHeader header; public RawMouse mouse; }
        [DllImport("user32.dll",SetLastError=true)] internal static extern uint SendInput(uint n,[In] Packet[] packets,int size);
        [DllImport("user32.dll")] internal static extern IntPtr GetMessageExtraInfo();
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point pos);
        [DllImport("user32.dll")] internal static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr hwnd,out Rect r);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr hwnd,ref Point p);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern short GetKeyState(int key);
        internal static bool NumLock {get{return (GetKeyState((int)Keys.NumLock)&1)!=0;}}
        [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterHotKey(IntPtr win,int id,uint mod,uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr win,int id);
        [DllImport("user32.dll",SetLastError=true)] internal static extern bool RegisterRawInputDevices([In] Device[] devices,uint count,uint size);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr handle,uint cmd,out RawPacket result,ref uint size,uint headerSize);
        [DllImport("user32.dll")] internal static extern IntPtr SendMessage(IntPtr win,int msg,IntPtr wp,IntPtr lp);
        [DllImport("user32.dll")] internal static extern bool ReleaseCapture();
        [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr OpenProcess(uint access,bool inherit,uint id);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool QueryFullProcessImageName(IntPtr h,uint flags,StringBuilder value,ref int size);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        internal static readonly int PacketSize=Marshal.SizeOf(typeof(Packet));
        internal static readonly uint HeaderSize=(uint)Marshal.SizeOf(typeof(RawHeader));
        internal static readonly uint RawSize=(uint)Marshal.SizeOf(typeof(RawPacket));
        internal static bool Down(Keys k) { return GetAsyncKeyState((int)k)<0; }
        internal static bool ReadMouse(IntPtr handle,out RawPacket raw) {
            uint sz=RawSize;
            uint n=GetRawInputData(handle,0x10000003,out raw,ref sz,HeaderSize);
            return n==RawSize && raw.header.type==0;
        }
        internal static bool RawDevice(IntPtr win,bool on) {
            // Foreground-only, no INPUTSINK. This is used by the demo window, never by the game connection.
            var d=new Device {page=1,usage=2,flags=on?0u:1u,window=on?win:IntPtr.Zero};
            return RegisterRawInputDevices(new Device[]{d},1,(uint)Marshal.SizeOf(typeof(Device)));
        }
        internal static Packet MouseEvent(uint flags,int dx,int dy,int data) {
            var v=new Packet();
            v.type=0;
            v.data.mouse=new Mouse {dx=dx,dy=dy,flags=flags,data=unchecked((uint)data),extra=(UIntPtr)Mark};
            return v;
        }
        internal static Packet KeyEvent(KeyDef k,bool up) {
            var v=new Packet();
            v.type=1;
            v.data.keyboard=new Keyboard {scan=k.Scan,flags=Scan|(k.Extended?Ext:0u)|(up?KeyUp:0u),extra=(UIntPtr)Mark};
            return v;
        }
        internal static bool Send(Packet v) { return SendInput(1,new Packet[]{v},PacketSize)==1; }
        internal static bool Elevated {
            get { using(var user=WindowsIdentity.GetCurrent()) {
                return new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator);
            } }
        }
        internal static string ImagePath(uint id) {
            IntPtr h=OpenProcess(0x1000,false,id); // query limited information only
            if(h==IntPtr.Zero)return null;
            try {
                int size=32768; var s=new StringBuilder(size);
                return QueryFullProcessImageName(h,0,s,ref size)?s.ToString():null;
            } finally {CloseHandle(h);}
        }
    }

    internal interface ISessionTarget {
        IntPtr Window {get;}
        bool Exists {get;}
        bool Available {get;}
        bool Front {get;}
        IOutput Output {get;}
        bool BindKey(IntPtr window,int index,Keys key);
        void FreeKey(IntPtr window,int index);
        string Channel {get;}
    }
    internal sealed class Target:ISessionTarget {
        public IntPtr Window {get;private set;}
        public IOutput Output {get{return new WindowsOutput(this);}}
        public string Channel {get{return LocalPipe.Standard;}}
        public bool BindKey(IntPtr w,int id,Keys k) {return Win.RegisterHotKey(w,id,0x4000,(uint)k);}
        public void FreeKey(IntPtr w,int id) {Win.UnregisterHotKey(w,id);}
        public readonly uint Pid;
        public readonly bool Demo;
        public static readonly string GamePath=Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"miHoYo Launcher\games\Genshin Impact Game\YuanShen.exe");
        private Target(IntPtr h,uint id,bool demo) { Window=h; Pid=id; Demo=demo; }
        public static Target ForDemo(DemoWindow d) {
            if(d==null || d.IsDisposed || !d.IsHandleCreated)throw new InvalidOperationException("本机测试台尚未就绪。");
            uint id; Win.GetWindowThreadProcessId(d.Handle,out id);
            if(id!=(uint)Process.GetCurrentProcess().Id)throw new InvalidOperationException("测试进程不匹配。");
            return new Target(d.Handle,id,true);
        }
        public static Target FindGame(out string reason) {
            reason="未找到正在运行的原神。助手不会替你启动游戏。";
            Target found=null;
            foreach(var proc in Process.GetProcessesByName("YuanShen")) using(proc) {
                try {
                    var id=(uint)proc.Id;
                    var h=proc.MainWindowHandle;
                    if(h==IntPtr.Zero || !Win.IsWindowVisible(h)) {reason="未找到可见的游戏主窗口，请稍后重试。";continue;}
                    string actual=Win.ImagePath(id);
                    if(!String.Equals(GamePath,actual,StringComparison.OrdinalIgnoreCase)) {
                        reason="游戏路径与本机预设不符或无法核实，未连接。"; continue;
                    }
                    if(!Win.Elevated) {reason="本机原神要求管理员权限，普通窗口可能会被拦截。助手未提权、未发出输入。请先使用本地测试。";return null;}
                    if(Win.IsIconic(h)){reason="请先手动还原游戏窗口。";continue;}
                    if(found!=null){reason="检测到多个游戏窗口，无法确定目标。";return null;}
                    found=new Target(h,id,false);
                } catch(InvalidOperationException){reason="游戏窗口已退出，请重新检查。";}
                  catch(System.ComponentModel.Win32Exception){reason="无法核实游戏进程，未连接。";}
            }
            return found;
        }
        public bool Exists {
            get {uint id; return Window!=IntPtr.Zero && Win.IsWindow(Window) &&
                   Win.GetWindowThreadProcessId(Window,out id)!=0 && id==Pid;}
        }
        public bool Available {get{return Exists && Win.IsWindowVisible(Window) &&
            Win.IsWindowEnabled(Window) && !Win.IsIconic(Window);}}
        public bool Front {get{return Win.GetForegroundWindow()==Window && Available;}}
        public bool Area(out Rectangle area) {
            Win.Rect r; var p=Point.Empty; area=Rectangle.Empty;
            if(!Available || !Win.GetClientRect(Window,out r) || !Win.ClientToScreen(Window,ref p))return false;
            area=new Rectangle(p.X,p.Y,r.right-r.left,r.bottom-r.top);
            return area.Width>=96 && area.Height>=96;
        }
        public bool Over(Point p) {
            Rectangle a;
            return Area(out a) && a.Contains(p) && Win.GetAncestor(Win.WindowFromPoint(p),2)==Window;
        }
        public bool PointerInClient() {
            Point p;
            return Front && Win.GetCursorPos(out p) && Over(p);
        }
        // No synthetic absolute mouse input for looking. Reposition the pointer only to direct a panel
        // action into an unobscured client area, never to perform an actual camera movement.
        public bool PreparePointer(bool turn){string unused;return PreparePointer(turn,out unused);}
        public bool PreparePointer(bool turn,out string trace) {
            trace="指针准备失败，目标不在前台";
            if(!Front)return false;
            Rectangle a; Point p;
            trace="无法读取客户区或指针位置";
            if(!Area(out a) || !Win.GetCursorPos(out p))return false;
            if(Over(p) && !(turn && Demo)){trace="指针命中客户区，未调整位置";return true;}
            var c=new Point(a.Left+a.Width/2,a.Top+a.Height/2);
            if(!Over(c)){trace="目标中心被遮挡或不属于目标窗口，未调整位置";return false;}
            if(!Front){trace="调整前失焦，未调整位置";return false;}
            if(!Win.SetCursorPos(c.X,c.Y)){trace="SetCursorPos 居中失败";return false;}
            bool ok=PointerInClient();
            trace="已用 SetCursorPos 居中，复查"+(ok?"命中目标":"未命中目标");
            return ok;
        }
    }
}
