using System;
using System.Threading;
using Newtonsoft.Json.Linq;
using ChillQQMusicPlaylist;

class OfficialLibraryTests
{
    static int checks;
    static void Check(bool value) { if (!value) throw new Exception("check "+checks); checks++; }
    static void Throws(Action action,Type type) {try{action();}catch(Exception e){Check(e.GetType()==type);return;} throw new Exception("expected "+type.Name);}
    static JObject Json(string value){return JObject.Parse(value);}
    static void Main()
    {
        Check(QqOfficialLibrary.PlaylistId("123")==123);
        Check(QqOfficialLibrary.PlaylistId("https://y.qq.com/n/ryqq_v2/playlist/123?x=7")==123);
        Check(QqOfficialLibrary.PlaylistId("https://i2.y.qq.com/a/playlist/123")==123);
        Throws(()=>QqOfficialLibrary.PlaylistId("https://qq.example/a/playlist/123"),typeof(ArgumentException));
        Throws(()=>QqOfficialLibrary.Read("123","",CancellationToken.None),typeof(ArgumentException));
        var pages=new[]{Json("{dissId:1,dissName:'test',totalNum:2,hasMore:true,trackList:[{songMid:'abc',songName:'One',singerName:'A'}]}"),
            Json("{dissId:1,totalNum:2,hasMore:false,trackList:[{songMid:'abc'},{songMid:'def',songH5Url:'https://example.org/'}]}")};
        var playlist=QqOfficialLibrary.ReadPages(1,p=>pages[p],CancellationToken.None);
        Check(playlist.Name=="test"&&playlist.Id==1&&playlist.Tracks.Count==2);
        Check(playlist.Tracks[0].Name=="One" && playlist.Tracks[0].Singer=="A" && playlist.Tracks[0].Mid=="abc");
        Check(playlist.Tracks[1].WebPage.AbsoluteUri=="https://i2.y.qq.com/a/song/def");
        Check(QqOfficialLibrary.ReadPages(1,p=>Json("{dissId:1,totalNum:0}"),CancellationToken.None).Tracks.Count==0);
        Throws(()=>QqOfficialLibrary.ReadPages(1,p=>Json("{ret:11534343}"),CancellationToken.None),typeof(InvalidOperationException));
        Throws(()=>QqOfficialLibrary.ReadPages(1,p=>Json("{dissId:1,totalNum:40}"),CancellationToken.None),typeof(System.IO.InvalidDataException));
        Throws(()=>QqOfficialLibrary.ReadPages(1,p=>pages[0],CancellationToken.None),typeof(System.IO.InvalidDataException));
        Throws(()=>QqOfficialLibrary.ReadPages(1,p=>pages[0],new CancellationToken(true)),typeof(OperationCanceledException));
        Console.WriteLine("PASS {0} QQ Music official playlist checks",checks);
        PublicLibraryTests.Run();
    }
}
