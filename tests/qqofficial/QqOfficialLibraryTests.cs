using System;
using System.IO;
using System.Net;
using System.Threading;
using Newtonsoft.Json.Linq;
using ChillQQMusicPlaylist;

class OfficialLibraryTests
{
    static int checks;
    static void Check(bool value) { if (!value) throw new Exception("check "+checks); checks++; }
    internal static void ExpectFailure(Action action, Type type, string code)
    {
        try { action(); }
        catch (Exception error)
        {
            Check(error.GetType() == type);
            string expected = code == null ? null : "stage=歌单 code=" + code;
            if (PlaylistDiagnostics.LogLine(error) != expected)
                throw new Exception("Unexpected QQ diagnostic, expected " + (code ?? "no warning"));
            checks++;
            return;
        }
        throw new Exception("Expected " + type.Name);
    }
    static JObject Json(string value){return JObject.Parse(value);}
    static void Main()
    {
        Check(QqOfficialLibrary.PlaylistId("123")==123);
        Check(QqOfficialLibrary.PlaylistId("https://y.qq.com/n/ryqq_v2/playlist/123?x=7")==123);
        Check(QqOfficialLibrary.PlaylistId("https://i2.y.qq.com/a/playlist/123")==123);
        ExpectFailure(()=>QqOfficialLibrary.PlaylistId("https://qq.example/a/playlist/123"),typeof(ArgumentException),"QQ_INPUT");
        ExpectFailure(()=>QqOfficialLibrary.Read("123","qmk- invalid-private-key",CancellationToken.None),typeof(ArgumentException),"QQ_AUTH");
        var pages=new[]{Json("{dissId:1,dissName:'test',totalNum:2,hasMore:true,trackList:[{songMid:'abc',songName:'One',singerName:'A'}]}"),
            Json("{dissId:1,totalNum:2,hasMore:false,trackList:[{songMid:'abc'},{songMid:'def',songH5Url:'https://example.org/'}]}")};
        var playlist=QqOfficialLibrary.ReadPages(1,p=>pages[p],CancellationToken.None);
        Check(playlist.Name=="test"&&playlist.Id==1&&playlist.Tracks.Count==2);
        Check(playlist.Tracks[0].Name=="One" && playlist.Tracks[0].Singer=="A" && playlist.Tracks[0].Mid=="abc");
        Check(playlist.Tracks[1].WebPage.AbsoluteUri=="https://i2.y.qq.com/a/song/def");
        Check(QqOfficialLibrary.ReadPages(1,p=>Json("{dissId:1,totalNum:0}"),CancellationToken.None).Tracks.Count==0);
        ExpectFailure(()=>QqOfficialLibrary.ReadPages(1,p=>Json("{ret:11534343}"),CancellationToken.None),typeof(InvalidOperationException),"QQ_AUTH");
        ExpectFailure(()=>QqOfficialLibrary.ReadPages(1,p=>Json("{dissId:1,totalNum:40}"),CancellationToken.None),typeof(InvalidDataException),"QQ_RESPONSE");
        ExpectFailure(()=>QqOfficialLibrary.ReadPages(1,p=>pages[0],CancellationToken.None),typeof(InvalidDataException),"QQ_PAGE_REPEAT");
        ExpectFailure(()=>QqOfficialLibrary.ReadPages(1,p=>pages[0],new CancellationToken(true)),typeof(OperationCanceledException),null);
        const string privateText = "qmk-testonly Cookie=fixture_cookie uin=876543210 https://y.qq.com/n/ryqq/playlist/123456789";
        ExpectFailure(() => { throw new WebException(privateText); }, typeof(WebException), "QQ_NETWORK");
        ExpectFailure(() => { throw new IOException(privateText); }, typeof(IOException), "QQ_NETWORK");
        ExpectFailure(() => { throw new Exception(privateText); }, typeof(Exception), "QQ_OTHER");
        ExpectFailure(() => QqOfficialLibrary.ReadPages(1, p => Json("{ret:42,sub_ret:123456789}"), CancellationToken.None),
                      typeof(InvalidOperationException), "QQ_UNAVAILABLE");
        ExpectFailure(() => QqOfficialLibrary.ReadPages(1, p => Json("{dissId:1,totalNum:1,trackList:[]}"), CancellationToken.None),
                      typeof(InvalidDataException), "QQ_PAGE_INCOMPLETE");
        PublicLibraryTests.Run();
        PlaylistTransportTests.Run();
        Console.WriteLine("PASS {0} QQ Music library and diagnostic checks",checks);
    }
}
