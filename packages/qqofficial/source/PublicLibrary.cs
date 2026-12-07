// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChillQQMusicPlaylist
{
    public static class PublicLibrary
    {
        const int PageSize = 100;
        const string Endpoint = "https://c.y.qq.com/qzone/fcg-bin/fcg_ucc_getcdinfo_byids_cp.fcg";
        static readonly Regex Mid = new Regex(@"\A[A-Za-z0-9]{1,80}\z", RegexOptions.CultureInvariant);
        static readonly Regex MobileId = new Regex(@"(?:^\?|&)(?:id|disstid)=(\d+)(?:&|$)", RegexOptions.CultureInvariant);

        public static OfficialPlaylist Read(string input, CancellationToken cancellation)
        {
            long id = ResolveId(input, cancellation);
            return ReadPages(id, offset => ReadPage(id, offset, cancellation), cancellation);
        }

        internal static long ResolveId(string input, CancellationToken token)
        {
            Uri uri;
            if (!Uri.TryCreate((input ?? "").Trim(), UriKind.Absolute, out uri))
                return QqOfficialLibrary.PlaylistId(input);
            for (int hops = 0; hops < 4; hops++)
            {
                token.ThrowIfCancellationRequested();
                if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length > 0) break;
                if (uri.Host == "y.qq.com" || uri.Host == "i.y.qq.com" || uri.Host == "i2.y.qq.com")
                {
                    string path = uri.AbsolutePath;
                    if (path.StartsWith("/n2/m/share/taoge/", StringComparison.Ordinal) ||
                        path.StartsWith("/n/yqq/playsquare/", StringComparison.Ordinal) ||
                        path == "/n2/m/share/details/taoge.html")
                    {
                        long id;
                        if (long.TryParse(MobileId.Match(uri.Query).Groups[1].Value, out id) && id > 0) return id;
                    }
                    return QqOfficialLibrary.PlaylistId(uri.AbsoluteUri);
                }
                if ((uri.Host != "c6.y.qq.com" && uri.Host != "c.y.qq.com") || uri.AbsolutePath != "/base/fcgi-bin/u") break;
                var request = CreateRequest(uri);
                using (token.Register(request.Abort))
                using (var response = Get(request, token))
                {
                    Uri destination;
                    if ((int)response.StatusCode < 300 || (int)response.StatusCode > 399 ||
                        !Uri.TryCreate(uri, response.Headers["Location"], out destination)) break;
                    uri = destination;
                }
            }
            throw PlaylistDiagnostics.Mark(new ArgumentException("请复制 QQ 音乐官网的完整歌单链接，或输入歌单数字 ID。"), PlaylistFailure.QQ_INPUT);
        }

        internal static OfficialPlaylist ReadPages(long id, Func<int,JObject> fetch, CancellationToken token)
        {
            var tracks = new List<OfficialTrack>();
            var pageSignatures = new HashSet<string>(StringComparer.Ordinal);
            string title = null;
            int expected = -1;
            for (int offset = 0; offset < 100000; )
            {
                token.ThrowIfCancellationRequested();
                JObject page = fetch(offset);
                var lists = page["cdlist"] as JArray;
                var info = lists == null ? null : lists.OfType<JObject>().FirstOrDefault(x => (string)x["disstid"] == id.ToString(CultureInfo.InvariantCulture));
                if ((int?)page["code"] != 0 || info == null)
                    throw PlaylistDiagnostics.Mark(new InvalidOperationException("QQ 音乐未公开这个歌单。请检查链接和歌单的公开设置。"), PlaylistFailure.QQ_UNAVAILABLE);
                int total;
                var rows = info["songlist"] as JArray;
                if (rows == null || !int.TryParse((string)(info["total_song_num"] ?? info["songnum"]), out total) || total < 0)
                    throw new InvalidDataException("QQ 音乐返回的歌单数据不完整，请稍后重试。");
                if (expected >= 0 && expected != total)
                    throw PlaylistDiagnostics.Mark(new InvalidDataException("歌单在读取期间发生变化，请重新加载。"), PlaylistFailure.QQ_PAGE_CHANGED);
                expected = total;
                if (offset == 0) title = WebUtility.HtmlDecode((string)info["dissname"] ?? "QQ 音乐歌单");
                var ids = new List<string>(rows.Count);
                foreach (JToken item in rows)
                {
                    var row = item as JObject;
                    string mid = row == null ? null : (string)(row["songmid"] ?? row["mid"]);
                    if (mid == null || !Mid.IsMatch(mid))
                        throw new InvalidDataException("部分曲目缺少 QQ 音乐歌曲编号，请在官网查看歌单。");
                    var singers = row["singer"] as JArray;
                    string artist = singers == null ? "" : String.Join(" / ", singers.OfType<JObject>().Select(s => (string)s["name"]));
                    string name = (string)(row["songname"] ?? row["name"]);
                    tracks.Add(new OfficialTrack(mid, WebUtility.HtmlDecode(name ?? mid), WebUtility.HtmlDecode(artist),
                        new Uri("https://i2.y.qq.com/a/song/" + mid)));
                    ids.Add(mid);
                }
                if (ids.Count != 0 && !pageSignatures.Add(String.Join(",", ids)))
                    throw PlaylistDiagnostics.Mark(new InvalidDataException("QQ 音乐重复返回同一页，未能读完整个歌单。"), PlaylistFailure.QQ_PAGE_REPEAT);
                offset += rows.Count;
                if (offset == total) return new OfficialPlaylist(id, title, tracks);
                if (rows.Count == 0 || offset > total)
                    throw PlaylistDiagnostics.Mark(new InvalidDataException("公开页面只返回了部分曲目，请在 QQ 音乐官网核对。"), PlaylistFailure.QQ_PAGE_INCOMPLETE);
            }
            throw PlaylistDiagnostics.Mark(new InvalidDataException("歌单超过单次读取上限。"), PlaylistFailure.QQ_PAGE_LIMIT);
        }

        static HttpWebRequest CreateRequest(Uri uri)
        {
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.AllowAutoRedirect = false;
            request.Timeout = request.ReadWriteTimeout = 15000;
            request.Referer = "https://y.qq.com/";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return request;
        }

        static HttpWebResponse Get(HttpWebRequest request, CancellationToken token)
        {
            try { return (HttpWebResponse)request.GetResponse(); }
            catch (WebException e)
            {
                token.ThrowIfCancellationRequested();
                using (var response = e.Response as HttpWebResponse)
                {
                    if (response != null) throw PlaylistDiagnostics.HttpError(response.StatusCode, "QQ 音乐公开页面返回 HTTP " + (int)response.StatusCode + "。");
                    throw new IOException("无法连接 QQ 音乐公开页面，请检查网络后重试。");
                }
            }
        }

        static JObject ReadPage(long id, int offset, CancellationToken token)
        {
            var url = String.Format(CultureInfo.InvariantCulture, "{0}?type=1&json=1&utf8=1&onlysong=0&format=json&disstid={1}&song_begin={2}&song_num={3}", Endpoint, id, offset, PageSize);
            var request = CreateRequest(new Uri(url));
            using (token.Register(request.Abort))
            using (var response = Get(request, token))
            using (var stream = response.GetResponseStream())
            using (var body = new MemoryStream())
            {
                if (response.StatusCode != HttpStatusCode.OK) throw PlaylistDiagnostics.HttpError(response.StatusCode, "QQ 音乐未返回公开歌单。");
                var block = new byte[8192];
                int count;
                while ((count = stream.Read(block, 0, block.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (body.Length + count > 4 * 1024 * 1024) throw new InvalidDataException("QQ 音乐单页数据过大。");
                    body.Write(block, 0, count);
                }
                try { return JObject.Parse(Encoding.UTF8.GetString(body.ToArray())); }
                catch (JsonException) { throw new InvalidDataException("QQ 音乐公开歌单的响应格式已变化。"); }
            }
        }
    }
}
