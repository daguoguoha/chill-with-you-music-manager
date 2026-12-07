// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ChillQQMusicPlaylist;
using Newtonsoft.Json.Linq;

internal static class PublicLibraryTests
{
    const long Id = 123;
    static int passed;

    static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("Public playlist check failed: " + name);
        passed++;
    }

    static void Reject<T>(Action action, string name, string code) where T : Exception
    {
        try { action(); }
        catch (T error)
        {
            Check(PlaylistDiagnostics.LogLine(error) == (code == null ? null : "stage=歌单 code=" + code), name);
            return;
        }
        throw new Exception("Expected " + typeof(T).Name + ": " + name);
    }

    static JObject Page(int total, params string[] mids)
    {
        var songs = new JArray();
        foreach (string mid in mids)
            songs.Add(new JObject {
                { "songmid", mid }, { "songname", "Track &amp; title" },
                { "singer", new JArray(new JObject { { "name", "A" } }, new JObject { { "name", "B" } }) }
            });
        var info = new JObject {
            { "disstid", Id.ToString() }, { "dissname", "List &amp; title" },
            { "total_song_num", total }, { "songlist", songs }
        };
        return new JObject { { "code", 0 }, { "cdlist", new JArray(info) } };
    }

    static OfficialPlaylist Read(Func<int, JObject> fetch)
    {
        return PublicLibrary.ReadPages(Id, fetch, CancellationToken.None);
    }

    internal static void Run()
    {
        var offsets = new List<int>();
        var result = Read(offset => {
            offsets.Add(offset);
            return offset == 0 ? Page(3, "third", "first") : Page(3, "second");
        });
        Check(offsets.SequenceEqual(new[] { 0, 2 }), "offset advances by rows received");
        Check(result.Tracks.Select(s => s.Mid).SequenceEqual(new[] { "third", "first", "second" }), "platform track order");
        Check(result.Name == "List & title" && result.Tracks[0].Name == "Track & title" &&
              result.Tracks[0].Singer == "A / B", "playlist and track metadata");
        Check(result.Tracks[0].WebPage.AbsoluteUri == "https://i2.y.qq.com/a/song/third", "official song page");
        Check(Read(offset => Page(0)).Tracks.Count == 0, "explicitly empty playlist");
        Reject<InvalidOperationException>(() => Read(offset => JObject.Parse("{code:403,cdlist:[]}")), "unavailable playlist", "QQ_UNAVAILABLE");
        Reject<InvalidDataException>(() => Read(offset => {
            var response = Page(0);
            ((JObject)response["cdlist"][0]).Remove("songlist");
            return response;
        }), "missing songs is not an empty playlist", "QQ_RESPONSE");
        Reject<InvalidDataException>(() => Read(offset => offset == 0 ? Page(2, "one") : Page(3, "two")), "total changes between pages", "QQ_PAGE_CHANGED");
        Reject<InvalidDataException>(() => Read(offset => Page(2, "same")), "repeated page", "QQ_PAGE_REPEAT");
        Reject<InvalidDataException>(() => Read(offset => offset == 0 ? Page(2, "one") : Page(2)), "truncated final page", "QQ_PAGE_INCOMPLETE");
        Reject<InvalidDataException>(() => Read(offset => Page(1, "one", "two")), "extra rows beyond total", "QQ_PAGE_INCOMPLETE");
        Reject<InvalidDataException>(() => Read(offset => Page(1, "bad/id")), "invalid song identifier", "QQ_RESPONSE");
        using (var stop = new CancellationTokenSource())
        {
            int requests = 0;
            Reject<OperationCanceledException>(() => PublicLibrary.ReadPages(Id, offset => {
                requests++;
                stop.Cancel();
                return Page(2, "first");
            }, stop.Token), "cancellation between pages", null);
            Check(requests == 1, "cancelled request does not fetch another page");
        }
        Check(PublicLibrary.ResolveId("https://i.y.qq.com/n2/m/share/taoge/index.html?id=123", CancellationToken.None) == Id, "official mobile link");
        Reject<ArgumentException>(() => PublicLibrary.ResolveId("https://example.org/a/playlist/123", CancellationToken.None), "unrelated host", "QQ_INPUT");
        Console.WriteLine("PASS {0} QQ Music public playlist checks", passed);
    }
}
