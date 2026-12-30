using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace InputDeck {
    // Single-action interface. The UI selects and owns the target, activation and lifetime.
    // A client may never supply a process, window, command, arbitrary shortcut or screen coordinate.
    internal sealed class LocalApi {
        public readonly string Session=Guid.NewGuid().ToString("N");
        readonly string target;
        readonly Profile profile;
        readonly Engine engine;
        readonly Func<bool> foreground,busy;
        readonly Func<Command,bool> send;
        readonly Action release;
        readonly bool simulated;
        int started;
        public LocalApi(string mode,Profile p,Engine motor,Func<bool> front,Func<bool> isBusy,
            Func<Command,bool> run,Action cancel,bool dry=false) {
            target=mode;profile=p;engine=motor;foreground=front;busy=isBusy;send=run;release=cancel;simulated=dry;
        }
        static void Only(Map map,params string[] names) {
            foreach(string k in map.Keys)if(!names.Contains(k,StringComparer.Ordinal))throw new ArgumentException("存在未支持的字段。");
        }
        static int Number(Map a,string k,int min,int max,int fallback) {
            object value;
            if(!a.TryGetValue(k,out value) && fallback>=min && fallback<=max)return fallback;
            if(!(value is int) || (int)value<min || (int)value>max)throw new ArgumentException(k+" 应为 "+min+" 至 "+max+" 的整数。");
            return (int)value;
        }
        static string Need(Map a,string k) {
            var v=Wire.Str(a,k);if(String.IsNullOrWhiteSpace(v))throw new ArgumentException("缺少 "+k+"。");
            return v;
        }
        public string Handle(string json) {
            try{
                var req=Wire.Parse(json); Only(req,"name","arguments");string name=Need(req,"name");
                var a=Wire.Obj(req,"arguments");if(a==null)throw new ArgumentException("arguments 必须为对象。");
                if(name=="input_status"){
                    Only(a);
                    return Wire.Stringify(new{ok=true,target=target,session=Session,foreground=foreground(),busy=busy(),
                        gain=profile.Gain,invertY=profile.InvertY,held=engine.Active,moving=engine.Moving,
                        last_error=engine.Error,started=started,simulation=simulated});
                }
                if(!String.Equals(Need(a,"session"),Session,StringComparison.Ordinal))return Wire.Deny("SESSION","会话不匹配。请重新查询 input_status 并核实目标。");
                if(name=="release_all") {
                    Only(a,"session");release();
                    if(engine.Fault || engine.Active!=0)return Wire.Deny("RELEASE","已请求松开。请手动确认按键状态。");
                    return Wire.Stringify(new{ok=true,target=target,state="released",simulation=simulated});
                }
                Command c;
                switch(name) {
                    case "look":{
                        Only(a,"session","dx","dy");
                        int dx=Number(a,"dx",-640,640,9999),dy=Number(a,"dy",-640,640,9999);
                        Point delta=profile.Scale(dx,dy);
                        if(delta.IsEmpty)throw new ArgumentException("相对位移过小或为零。");
                        c=Command.Turn(delta,Math.Max(Math.Abs(dx),Math.Abs(dy)));break;}
                    case "key_press":{
                        Only(a,"session","key","ms");string key=Need(a,"key");
                        bool alt=key.StartsWith("Alt+",StringComparison.Ordinal);
                        if(alt)key=key.Substring(4);
                        if(!ApiKeys.Names.Contains((alt?"Alt+":"")+key,StringComparer.Ordinal))throw new ArgumentException("该键不在允许的游戏键位中。");
                        int standard=(key.Length==1 && "WASD".Contains(key))?profile.Hold:85;
                        int ms=Number(a,"ms",40,1800,standard);
                        if(alt && ms>180)throw new ArgumentException("Alt 组合键最长为 180 ms。");
                        c=Command.Key(key,ms,alt);break;}
                    case "mouse_click":{
                        Only(a,"session","button","ms");
                        int button=Array.IndexOf(new[]{"left","right","middle"},Need(a,"button"));
                        if(button<0)throw new ArgumentException("仅接受 left / right / middle。");
                        c=Command.Mouse(button,Number(a,"ms",40,1500,profile.Click));break;}
                    case "wheel":{
                        if(target=="game")return Wire.Deny("NATIVE_WHEEL","滚轮由游戏原生使用，助手禁止转发。");
                        Only(a,"session","direction");string direction=Need(a,"direction");
                        if(direction!="up" && direction!="down")throw new ArgumentException("仅接受 up / down。");
                        c=Command.Scroll(direction=="up"?1:-1);break;}
                    default:return Wire.Deny("NO_TOOL","接口不支持此动作。");
                }
                if(!foreground())return Wire.Deny("NOT_FOREGROUND","目标未处于前台，未发送，也未抢占焦点。");
                if(busy())return Wire.Deny("BUSY","前一动作未结束。没有排队。");
                if(!send(c))return Wire.Deny("REFUSED",String.IsNullOrEmpty(engine.Error)?"动作被取消。":engine.Error);
                started++;
                return Wire.Stringify(new{ok=true,target=target,state=simulated?"simulated":"started",simulation=simulated,
                    action=name,sequence=started,dx=c.Delta.X,dy=c.Delta.Y,ms=c.Duration,wheel=c.Kind==Kind.Wheel?c.Value:0,
                    message=simulated?"仅通过模拟接收器，没有系统输入。":"助手已开始动作，不代表游戏接受。请通过画面确认结果。"});
            } catch(ArgumentException ex) {return Wire.Deny("INVALID",ex.Message.Length>125?"参数不合法。":ex.Message);}
              catch(Exception){return Wire.Deny("INVALID","格式不正确或会话已关闭。");}
        }
    }
}
