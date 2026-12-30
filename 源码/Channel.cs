using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace InputDeck {
    internal static class ApiKeys {
        public static readonly string[] Names=("A B C D E F G H I J K L M N O P Q R S T U V W X Y Z 0 1 2 3 4 5 6 7 8 9 "+
            "Space Shift Ctrl Tab F1 F2 F3 F4 F5 F6 F10 Alt+1 Alt+2 Alt+3 Alt+4").Split(' ');
        public static readonly string[] Tools={"input_status","look","key_press","mouse_click","wheel","release_all"};
    }
    internal static class Wire {
        public static readonly UTF8Encoding Utf=new UTF8Encoding(false,true);
        public const int Limit=8192;
        static JavaScriptSerializer Json { get{return new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=20};} }
        public static string Stringify(object value){return Json.Serialize(value);}
        public static Map Parse(string json){
            if(String.IsNullOrWhiteSpace(json) || json.Length>32768)throw new FormatException();
            var val=Json.DeserializeObject(json) as Map;
            if(val==null)throw new FormatException();
            return val;
        }
        public static object Get(Map obj,string k) {object o;return obj!=null && obj.TryGetValue(k,out o)?o:null;}
        public static string Str(Map obj,string k) {return Get(obj,k) as string;}
        public static Map Obj(Map obj,string k){return Get(obj,k) as Map;}
        public static string Deny(string code,string message) {return Stringify(new{ok=false,code=code,message=message});}
        public static string Request(string name,Map args){return Stringify(new{name=name,arguments=args});}
    }
    // No socket, installer, service, admin broker, or network listener. The named pipe exists only
    // for an explicitly enabled session. Test pipes have a separate unpredictable suffix.
    internal static class LocalPipe {
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetNamedPipeClientProcessId(SafePipeHandle h,out uint pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetNamedPipeServerProcessId(SafePipeHandle h,out uint pid);
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid,out uint session);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr tok);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool GetTokenInformation(IntPtr token,int info,IntPtr buffer,int size,out int need);
        static readonly uint OwnId=(uint)Process.GetCurrentProcess().Id;
        static readonly int Session=Process.GetCurrentProcess().SessionId;
        static readonly string OwnLabel=Identity(OwnId);
        public static readonly string Standard="InputDeck_2_"+Session+"_"+(OwnLabel??"none").Replace(':','_');
        static string Identity(uint id) {
            IntPtr h=OpenProcess(0x1000,false,id);if(h==IntPtr.Zero)return null;
            IntPtr token=IntPtr.Zero,b=IntPtr.Zero;
            try {
                if(!OpenProcessToken(h,8,out token))return null;
                // TokenIntegrityLevel and TokenUser both start with SID_AND_ATTRIBUTES.
                string result="";
                foreach(int info in new[]{25,1}) {
                    int need=0;GetTokenInformation(token,info,IntPtr.Zero,0,out need);
                    if(need<=0||need>65536)return null;
                    b=Marshal.AllocHGlobal(need);
                    if(!GetTokenInformation(token,info,b,need,out need))return null;
                    result+=new SecurityIdentifier(Marshal.ReadIntPtr(b)).Value+":";
                    Marshal.FreeHGlobal(b);b=IntPtr.Zero;
                }
                return result;
            } finally {
                if(b!=IntPtr.Zero)Marshal.FreeHGlobal(b);
                if(token!=IntPtr.Zero)CloseHandle(token);
                CloseHandle(h);
            }
        }
        internal static bool SamePeer(PipeStream p,bool server) {
            uint pid,sess;
            bool known=server?GetNamedPipeClientProcessId(p.SafePipeHandle,out pid):GetNamedPipeServerProcessId(p.SafePipeHandle,out pid);
            return known && OwnLabel!=null && ProcessIdToSessionId(pid,out sess) && sess==Session &&
                String.Equals(Identity(pid),OwnLabel,StringComparison.Ordinal);
        }
        public static NamedPipeServerStream Open(string name){
            if(OwnLabel==null)throw new UnauthorizedAccessException("令牌无法验证");
            var sec=new PipeSecurity();sec.SetAccessRuleProtection(true,false);
            using(var me=WindowsIdentity.GetCurrent()){
                sec.SetOwner(me.User);
                sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
                sec.AddAccessRule(new PipeAccessRule(me.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            }
            return new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,4096,4096,sec);
        }
        static void Exact(PipeStream pipe,byte[] bytes,int timeout) {
            var sw=Stopwatch.StartNew();
            int offset=0;
            while(offset<bytes.Length) {
                int left=timeout-(int)sw.ElapsedMilliseconds;
                if(left<=0)throw new TimeoutException();
                var task=pipe.ReadAsync(bytes,offset,bytes.Length-offset);
                if(!task.Wait(left))throw new TimeoutException();
                if(task.Result==0)throw new EndOfStreamException();
                offset+=task.Result;
            }
        }
        public static string Receive(PipeStream pipe,int ms){
            byte[] header=new byte[4];Exact(pipe,header,ms);int length=BitConverter.ToInt32(header,0);
            if(length<2 || length>Wire.Limit)throw new InvalidDataException("Invalid frame size");
            byte[] data=new byte[length];Exact(pipe,data,ms);
            return Wire.Utf.GetString(data);
        }
        public static void Send(PipeStream pipe,string value) {
            var payload=Wire.Utf.GetBytes(value);int n=payload.Length;
            if(n<2 || n>Wire.Limit)throw new InvalidDataException();
            byte[] frame=new byte[n+4];
            Array.Copy(BitConverter.GetBytes(n),frame,4);Array.Copy(payload,0,frame,4,n);
            if(!pipe.WriteAsync(frame,0,frame.Length).Wait(900))throw new TimeoutException();
        }
        public static string Call(string name,string request) {
            bool sent=false;
            try {
                if(Wire.Utf.GetByteCount(request)>Wire.Limit)return Wire.Deny("TOO_LARGE","请求过长。");
                using(var p=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
                    p.Connect(450);
                    if(!SamePeer(p,false))return Wire.Deny("PEER","接口所属用户、会话或权限不符。");
                    sent=true;Send(p,request);
                    var response=Receive(p,1300);
                    try{p.WriteByte(6);}catch(IOException){}
                    return response;
                }
            } catch(Exception) {
                return sent?Wire.Deny("UNKNOWN","连接中断，动作结果未知，请勿自动重试。"):
                  Wire.Deny("OFFLINE","未连接。请先在同账户、同权限的助手中为本次会话启用本地接口。");
            }
        }
    }

    internal sealed class PipeHost:IDisposable {
        readonly string name;
        readonly Func<string,string> execute;
        readonly Thread worker;
        volatile bool stopping;
        volatile NamedPipeServerStream current;
        public bool Running {get{return !stopping && worker.IsAlive;}}
        public PipeHost(string name,Func<string,string> handle) {
            this.name=name;execute=handle;
            current=LocalPipe.Open(name);
            worker=new Thread(Run){IsBackground=true,Name="本地键鼠接口"};worker.Start();
        }
        void Run() {
            try{
                while(!stopping) {
                    var p=current;bool broken=false;
                    try{
                        p.WaitForConnection();
                        if(!stopping && LocalPipe.SamePeer(p,true)) {
                            string q=LocalPipe.Receive(p,700);
                            if(stopping)break;
                            string answer=execute(q);
                            if(stopping)break;
                            LocalPipe.Send(p,answer);
                            byte[] ack=new byte[1];p.ReadAsync(ack,0,1).Wait(400);
                        }
                    } catch(Exception) {broken=true;}
                    if(stopping)break;
                    if(!broken)try{if(p.IsConnected)p.Disconnect();}catch{broken=true;}
                    if(broken){
                        p.Dispose();
                        if(stopping)break;
                        try{current=LocalPipe.Open(name);}catch{break;}
                    }
                }
            } finally {stopping=true;try{current.Dispose();}catch{}}
        }
        public void Dispose() {
            stopping=true;
            try{current.Dispose();}catch{}
            if(worker.IsAlive && Thread.CurrentThread!=worker)worker.Join(120);
        }
    }
}
