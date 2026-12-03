// SPDX-License-Identifier: GPL-3.0-or-later
using System;
namespace ChillKuGouPlaylist
{
    public sealed class RequestIssue : InvalidOperationException
    {
        public readonly bool RequiresVerification, LoginExpired, CanRetry;
        public readonly string DiagnosticCode, Operation;
        public readonly int WaitSeconds, VerificationType;
        public readonly bool HasVerificationEvent;
        RequestIssue(string message,string code,string operation,bool verify,bool expired,int wait,bool hasEvent,int verificationType,bool canRetry=false)
            :base(message){CanRetry=canRetry;DiagnosticCode=code;Operation=operation;RequiresVerification=verify;LoginExpired=expired;WaitSeconds=wait;HasVerificationEvent=hasEvent;VerificationType=verificationType;}
        static string OperationCode(string path)
        {
            if(path=="/x/web-interface/nav")return "ACCOUNT";
            if(path=="/x/frontend/finger/spi")return "DEVICE";
            if(path=="/x/v3/fav/folder/created/list-all")return "FOLDERS";
            if(path=="/x/v3/fav/resource/list")return "FAVORITES";
            if(path=="/x/web-interface/view")return "VIDEO";
            if(path=="/x/player/playurl" || path=="/x/player/wbi/playurl")return "AUDIO";
            if(path=="/v7/get_all_list")return "PLAYLISTS";
            if(path=="/v4/get_list_all_file_v3" || path=="/pubsongs/v2/get_other_list_file_nofilt")return "TRACKS";
            if(path=="/verifyservice/v3/get_verify_info")return "VERIFY_INFO";
            if(path=="/v2/get_userinfo_qrcode" || path=="/x/passport-login/web/qrcode/poll")return "QR_POLL";
            if(path=="/v2/qrcode" || path=="/x/passport-login/web/qrcode/generate")return "QR_CREATE";
            return "OTHER";
        }
        static string Title(string operation)
        {
            if (operation == "TRACKS") return "读取歌单曲目";
            switch(operation){case "ACCOUNT":return "读取账号";case "DEVICE":return "初始化设备信息";case "FOLDERS":return "读取收藏夹";case "FAVORITES":return "读取收藏夹内容";case "VIDEO":return "读取视频信息";case "AUDIO":return "读取音频地址";case "PLAYLISTS":return "读取歌单";case "VERIFY_INFO":return "读取验证类型";case "QR_POLL":return "确认扫码结果";case "QR_CREATE":return "获取二维码";default:return "平台请求";}
        }
        public static RequestIssue Http(int status,string path)
        {
            string op=OperationCode(path);bool restricted=status==412 || status==429;
            string message=restricted?"酷狗暂时限制了当前请求。请在官方客户端正常登录并完成要求的验证，稍后再刷新；无需反复扫码。":"酷狗接口暂不可用，请稍后重试。";
            return new RequestIssue(message,"KUGOU-HTTP"+status+"-"+op,Title(op),restricted,false,restricted?60:0,false,0);
        }
        public static RequestIssue Api(long code,string path,bool hasEvent,int verificationType)
        {
            string op=OperationCode(path);bool restricted=code==20028;bool expired=false;
            int type=verificationType>0 && verificationType<1000?verificationType:0;
            string message=expired?"酷狗登录已失效，请重新扫码；原登录文件会保留。":restricted?"酷狗要求本次请求进行二次安全验证（20028），这不等于扫码登录失效。请由本人完成平台验证；本版暂不支持完成该二次验证，反复扫码通常不能解决。":"酷狗未接受当前请求，请稍后重试或检查内容权限。";
            return new RequestIssue(message,"KUGOU-API"+code+"-"+op,Title(op),restricted,expired,restricted?60:0,hasEvent,type);
        }
        public static RequestIssue Cooling(int seconds)
        {return new RequestIssue("当前请求仍在冷却，请等待后再刷新。","KUGOU-COOLDOWN","等待平台限制解除",true,false,Math.Max(1,Math.Min(seconds,60)),false,0);}
        public static RequestIssue Network(string safeDescription,string path,bool canRetry=false)
        {string op=OperationCode(path);return new RequestIssue(safeDescription,"KUGOU-NETWORK-"+op,Title(op),false,false,0,false,0,canRetry);}
    }
}
