using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using KuGou = ChillKuGouPlaylist;
using Xima = ChillXimalayaPlaylist;

class PlaylistLibraryTests
{
    static void Check(bool condition, string description)
    {
        if (!condition) throw new Exception(description);
        Console.WriteLine("PASS " + description);
    }

    static void Rejected(Action action, string description)
    {
        try { action(); }
        catch (InvalidOperationException) { Check(true, description); return; }
        throw new Exception(description);
    }

    static JObject Page(JArray rows, int? total)
    {
        var data = new JObject { { "list", rows } };
        if (total.HasValue) data["total"] = total.Value;
        return new JObject { { "data", data } };
    }

    static void Main()
    {
        const string id = "collection_3_123_4_0";
        string url = "https://www.kugou.com/yy/special/single/" + id + ".html";
        Check(KuGou.Rules.PlaylistId(url + "?source=pc") == id, "KuGou collection URL");
        Check(KuGou.Rules.PlaylistId(id) == id && KuGou.Rules.PlaylistId("https://m.kugou.com/?gci=" + id) == id, "existing IDs and query links");
        Check(KuGou.Rules.PlaylistId(url.Replace("www.kugou.com", "example.com")) == null, "unrelated host rejected");
        Rejected(() => KuGou.Bridge.Playlist(null), "missing ID rejected before requesting a playlist");
        var verification = KuGou.RequestIssue.Api(20028, "/v4/get_list_all_file_v3", true, 0);
        Check(verification.RequiresVerification && !verification.LoginExpired && verification.DiagnosticCode == "KUGOU-API20028-TRACKS", "private track verification keeps login and identifies the failed operation");
        var first = new JArray(new JObject { { "listid", 12 } });
        var second = new JArray(new JObject { { "listid", 15 } });
        int calls = 0;
        var playlists = JObject.Parse(KuGou.Bridge.ReadUserPlaylists(page => {
            calls++;
            return page == 1 ? Page(first, 2) : Page(second, null);
        }));
        Check(calls == 2 && playlists["created"].Count() == 2, "short first page respects known account total");
        Rejected(() => KuGou.Bridge.ReadUserPlaylists(page => page == 1 ? Page(first, 2) : Page(new JArray(), null)), "truncated account response rejected");
        Rejected(() => KuGou.Bridge.ReadUserPlaylists(page => Page(new JArray(new JObject()), 1)), "unrecognized account rows are not an empty library");
        Check(JObject.Parse(KuGou.Bridge.ReadUserPlaylists(page => Page(new JArray(), 0)))["created"].Count() == 0, "genuine empty library");
        Check(Xima.Bridge.HasMoreRows(new JObject(), 1, 50, 50), "full episode page without metadata requests the next page");
        Check(!Xima.Bridge.HasMoreRows(new JObject(), 2, 53, 3), "short final episode page without metadata");
        Check(Xima.Bridge.HasMoreRows(JObject.Parse("{'totalCount':8}"), 2, 7, 3), "short subscription pages respect received rows");
        Check(Xima.Bridge.HasMoreRows(JObject.Parse("{'maxPageId':9}"), 8, 398, 48), "explicit mobile page count");
        Check(!Xima.Bridge.HasMoreRows(JObject.Parse("{'hasMore':false}"), 1, 50, 50), "explicit final page");
        Check(Xima.Bridge.HasMoreRows(JObject.Parse("{'hasMore':'true'}"), 1, 3, 3), "text continuation flag");
        Rejected(() => Xima.Bridge.HasMoreRows(JObject.Parse("{'hasMore':'unknown'}"), 1, 3, 3), "malformed continuation flag rejected");
    }
}
