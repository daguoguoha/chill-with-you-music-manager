// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChillQQMusicPlaylist
{
    public sealed class OfficialTrack
    {
        public readonly string Mid, Name, Singer;
        public readonly Uri WebPage;

        internal OfficialTrack(string mid, string name, string singer, Uri page)
        { Mid = mid; Name = name; Singer = singer; WebPage = page; }
    }

    public sealed class OfficialPlaylist
    {
        public readonly long Id;
        public readonly string Name;
        public readonly IList<OfficialTrack> Tracks;
        internal OfficialPlaylist(long id, string name, List<OfficialTrack> tracks)
        { Id = id; Name = name; Tracks = tracks.AsReadOnly(); }
    }

    public static class QqOfficialLibrary
    {
        public const string AccountPage = "https://y.qq.com/n/ryqq_v2/qqmusic_skills";
        const string PlaylistEndpoint = "https://a.y.qq.com/playlists/detail";
        static readonly Regex SongMid = new Regex(@"\A[A-Za-z0-9]{1,80}\z", RegexOptions.CultureInvariant);
        static readonly Regex PlaylistPath = new Regex(@"\A/(?:a/playlist|n/ryqq(?:_v2)?/playlist)/(\d+)/?\z", RegexOptions.CultureInvariant);

        public static long PlaylistId(string input)
        {
            string value = (input ?? "").Trim();
            long id;
            if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0) return id;
            Uri uri;
            if (Uri.TryCreate(value, UriKind.Absolute, out uri) && OfficialPage(uri))
            {
                Match match = PlaylistPath.Match(uri.AbsolutePath);
                if (match.Success && long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0) return id;
            }
            throw PlaylistDiagnostics.Mark(new ArgumentException("请输入 QQ 音乐歌单数字 ID，或官网的完整歌单链接。"), PlaylistFailure.QQ_INPUT);
        }

        static bool OfficialPage(Uri uri)
        {
            return uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
                   (uri.Host == "y.qq.com" || uri.Host == "i2.y.qq.com");
        }

        public static OfficialPlaylist Read(string input, string key, CancellationToken cancellation)
        {
            var id = PlaylistId(input);
            key = (key ?? "").Trim();
            if (!Regex.IsMatch(key, @"\Aqmk-[A-Za-z0-9_-]{1,512}\z", RegexOptions.CultureInvariant))
                throw PlaylistDiagnostics.Mark(new ArgumentException("请在 QQ 音乐官方授权页创建个人密钥，在本机输入。"), PlaylistFailure.QQ_AUTH);
            return ReadPages(id, delegate(int page) { return Request(id, page, key, cancellation); }, cancellation);
        }

        internal static OfficialPlaylist ReadPages(long id, Func<int,JObject> fetch, CancellationToken cancellation)
        {
            var rows = new List<OfficialTrack>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string title = null;
            for (int page = 0; page < 1000; page++)
            {
                cancellation.ThrowIfCancellationRequested();
                JObject response = fetch(page);
                int error = response.Value<int?>("ret") ?? 0;
                int detail = response.Value<int?>("sub_ret") ?? 0;
                if (error != 0 || detail != 0)
                {
                    if (error == 11534343)
                        throw PlaylistDiagnostics.Mark(new InvalidOperationException("QQ 音乐授权无效，请在官方页面核对或重新创建个人密钥。"), PlaylistFailure.QQ_AUTH);
                    throw PlaylistDiagnostics.Mark(new InvalidOperationException(
                        string.Format(CultureInfo.InvariantCulture, "QQ 音乐拒绝了歌单请求（{0}/{1}）。", error, detail)), PlaylistFailure.QQ_UNAVAILABLE);
                }
                if (response.Value<long?>("dissId") != id) throw new InvalidDataException("QQ 音乐没有返回请求的歌单。");
                if (page == 0) title = response.Value<string>("dissName") ?? "";
                var tracks = response["trackList"] as JArray;
                bool more = response.Value<bool?>("hasMore") == true;
                long? total = response.Value<long?>("totalNum");
                if (tracks == null && !(total == 0 && !more)) throw new InvalidDataException("QQ 音乐的歌单响应缺少曲目列表。");
                int prior = rows.Count;
                if (tracks != null) foreach (var track in tracks)
                {
                    var entry = track as JObject;
                    string mid = entry == null ? null : entry.Value<string>("songMid");
                    if (mid == null || !SongMid.IsMatch(mid)) throw new InvalidDataException("QQ 音乐返回了缺少歌曲标识的曲目。");
                    if (!seen.Add(mid)) continue;
                    Uri pageUri;
                    if (!Uri.TryCreate(entry.Value<string>("songH5Url"), UriKind.Absolute, out pageUri) || !OfficialPage(pageUri))
                        pageUri = new Uri("https://i2.y.qq.com/a/song/" + mid);
                    rows.Add(new OfficialTrack(mid, entry.Value<string>("songName") ?? "", entry.Value<string>("singerName") ?? "", pageUri));
                }
                if (!more)
                {
                    if (rows.Count == 0 && total > 0) throw PlaylistDiagnostics.Mark(new InvalidDataException("QQ 音乐报告歌单中有歌曲，但没有返回可显示的曲目。"), PlaylistFailure.QQ_PAGE_INCOMPLETE);
                    return new OfficialPlaylist(id, title, rows);
                }
                if (prior == rows.Count) throw PlaylistDiagnostics.Mark(new InvalidDataException("QQ 音乐重复返回了同一页歌单，请稍后重试。"), PlaylistFailure.QQ_PAGE_REPEAT);
                if (cancellation.WaitHandle.WaitOne(300)) cancellation.ThrowIfCancellationRequested();
            }
            throw PlaylistDiagnostics.Mark(new InvalidDataException("QQ 音乐歌单分页超过上限，请稍后重试或选择较小的歌单。"), PlaylistFailure.QQ_PAGE_LIMIT);
        }

        static JObject Request(long id, int page, string key, CancellationToken cancellation)
        {
            var req = (HttpWebRequest)WebRequest.Create(PlaylistEndpoint);
            req.Method = "POST";
            req.ContentType = "application/json";
            req.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
            req.AllowAutoRedirect = false;
            req.Timeout = 15000;
            req.ReadWriteTimeout = 15000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var body = new JObject {
                { "params", new JObject { { "dissId",id }, { "page",page } } },
                { "comm", new JObject { { "skill_version","0.0.3" } } }
            };
            byte[] bytes = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
            req.ContentLength = bytes.Length;
            using (cancellation.Register(req.Abort))
            try
            {
                cancellation.ThrowIfCancellationRequested();
                using (var output = req.GetRequestStream()) output.Write(bytes,0,bytes.Length);
                using (var response = (HttpWebResponse)req.GetResponse())
                using (var stream = response.GetResponseStream())
                using (var buffer = new MemoryStream())
                {
                    if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("QQ 音乐未返回有效的歌单响应。");
                    var block = new byte[8192];
                    int count;
                    while ((count = stream.Read(block,0,block.Length)) > 0)
                    {
                        if (buffer.Length + count > 8 * 1024 * 1024) throw new InvalidDataException("QQ 音乐的歌单单页数据过大。");
                        buffer.Write(block,0,count);
                    }
                    try { return JObject.Parse(Encoding.UTF8.GetString(buffer.ToArray())); }
                    catch (JsonException) { throw new InvalidDataException("QQ 音乐的歌单响应格式已变化。"); }
                }
            }
            catch (WebException ex)
            {
                cancellation.ThrowIfCancellationRequested();
                using (var response = ex.Response as HttpWebResponse)
                {
                    if (response == null) throw new IOException("暂时无法连接 QQ 音乐，请检查网络连接。");
                    if ((int)response.StatusCode == 429) throw PlaylistDiagnostics.HttpError(response.StatusCode, "QQ 音乐请求过于频繁，请稍后重试。");
                    throw PlaylistDiagnostics.HttpError(response.StatusCode, "QQ 音乐连接失败（HTTP " + (int)response.StatusCode + "）。");
                }
            }
        }
    }
}
