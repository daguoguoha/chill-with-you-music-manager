// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChillQQMusicPlaylist;

// Runs in the dedicated offline test process. Both production Read methods still create
// their normal GET/POST requests, but the QQ hosts resolve to a loopback fixture here.
internal sealed class PlaylistTransportTests : IWebRequestCreate
{
    readonly Uri local;
    PlaylistTransportTests(int port) { local = new Uri("http://127.0.0.1:" + port + "/"); }

    public WebRequest Create(Uri uri)
    {
        var request = (HttpWebRequest)WebRequest.Create(local);
        request.Proxy = null;
        return request;
    }

    static void Reply(TcpListener listener, int status)
    {
        using (var client = listener.AcceptTcpClient())
        using (var stream = client.GetStream())
        using (var reader = new StreamReader(stream, Encoding.ASCII))
        {
            stream.ReadTimeout = stream.WriteTimeout = 5000;
            int length = 0;
            string line;
            while (!String.IsNullOrEmpty(line = reader.ReadLine()))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    length = Int32.Parse(line.Substring("Content-Length:".Length), CultureInfo.InvariantCulture);
                if (line.Equals("Expect: 100-continue", StringComparison.OrdinalIgnoreCase))
                {
                    var interim = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                    stream.Write(interim, 0, interim.Length);
                }
            }
            // The fixture playlist request body is ASCII JSON.
            if (length < 0 || length > 4096) throw new InvalidDataException("Unexpected fixture payload size.");
            if (length > 0 && reader.ReadBlock(new char[length], 0, length) != length)
                throw new EndOfStreamException();
            var bytes = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " fixture\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            stream.Write(bytes, 0, bytes.Length);
        }
    }

    internal static void Run()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var endpoint = new PlaylistTransportTests(((IPEndPoint)listener.LocalEndpoint).Port);
            if (!WebRequest.RegisterPrefix("https://a.y.qq.com/", endpoint) ||
                !WebRequest.RegisterPrefix("https://c.y.qq.com/", endpoint))
                throw new InvalidOperationException("Could not isolate QQ transport fixtures.");
            Action[] reads = {
                () => QqOfficialLibrary.Read("123", "qmk-fixture-only", CancellationToken.None),
                () => PublicLibrary.Read("123", CancellationToken.None)
            };
            foreach (Action read in reads)
            {
                foreach (int status in new[] { 401, 403, 429, 503 })
                {
                    var reply = Task.Run(() => Reply(listener, status));
                    OfficialLibraryTests.ExpectFailure(read, typeof(IOException), "QQ_HTTP_" + status);
                    if (!reply.Wait(5000)) throw new TimeoutException("Loopback fixture did not finish.");
                }
            }
            // Keep the same test endpoint, now with no listener, to exercise connection failures.
            listener.Stop();
            foreach (Action read in reads)
                OfficialLibraryTests.ExpectFailure(read, typeof(IOException), "QQ_NETWORK");
        }
        finally { listener.Stop(); }
    }
}
