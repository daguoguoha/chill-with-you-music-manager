// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ChillQQMusicPlaylist
{
    [BepInPlugin("local.chill.qqofficial", "QQ 音乐选歌", "1.0.1")]
    [BepInProcess("Chill With You.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        GameObject host;
        ConfigEntry<string> lastPlaylist;
        QqPanel panel;

        public bool MusicPanelOpen { get { return panel != null && panel.IsOpen; } }

        public void SetMusicPanelOpen(bool open)
        {
            if (open) EnsurePanel();
            if (panel != null) panel.SetOpen(open);
        }

        void Awake()
        {
            gameObject.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(gameObject);
            lastPlaylist = Config.Bind("Library", "LastPlaylistId", "", "上一次成功加载的 QQ 音乐歌单编号。");
            SceneManager.sceneLoaded += SceneReady;
            EnsurePanel();
        }

        void SceneReady(Scene scene, LoadSceneMode mode) { EnsurePanel(); }

        void EnsurePanel()
        {
            if (host != null) return;
            host = new GameObject("ChillQQOfficial.Panel");
            host.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(host);
            panel = host.AddComponent<QqPanel>();
            panel.Initialize(lastPlaylist, Logger);
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= SceneReady;
            if (host != null) Destroy(host);
        }
    }

    public sealed partial class QqPanel : MonoBehaviour
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        ConfigEntry<string> lastPlaylist;
        ManualLogSource logger;
        OfficialPlaylist playlist;
        readonly List<OfficialTrack> matches = new List<OfficialTrack>();
        CancellationTokenSource cancellation;
        Task<OfficialPlaylist> pending;
        string input = "", query = "", key = "", status = "";
        bool visible, f9Down, showKey;
        internal Action<string> OpenPage = Application.OpenURL;

        internal void Initialize(ConfigEntry<string> saved, ManualLogSource log)
        {
            logger = log;
            lastPlaylist = saved;
            input = saved.Value;
        }

        void Update()
        {
            bool pressed = Application.isFocused && (GetAsyncKeyState(0x78) & 0x8000) != 0;
            if (pressed && !f9Down) Toggle();
            f9Down = pressed;
            if (pending == null || !pending.IsCompleted) return;
            var finished = pending;
            pending = null;
            bool cancelled = cancellation.IsCancellationRequested;
            cancellation.Dispose();
            cancellation = null;
            if (finished.IsFaulted)
            {
                Exception cause = finished.Exception.InnerException;
                string record = cancelled ? null : PlaylistDiagnostics.LogLine(cause);
                if (record != null) logger.LogWarning(record);
                status = record == null ? "已取消加载。" : cause.GetBaseException().Message;
                return;
            }
            if (cancelled || finished.IsCanceled) { status = "已取消加载。"; return; }
            playlist = finished.Result;
            editing = false;
            showKey = false;
            key = "";
            openedMid = "";
            if (lastPlaylist != null) lastPlaylist.Value = playlist.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            query = "";
            Filter();
            status = playlist.Tracks.Count == 0 ? "这个歌单没有曲目。" : "点选曲目会在浏览器打开 QQ 音乐官方歌曲页。";
        }

        internal bool IsOpen { get { return visible; } }

        void Toggle() { SetOpen(!visible); }

        internal void SetOpen(bool open)
        {
            if (open == visible) return;
            visible = open;
            if (!visible)
            {
                key = "";
                showKey = false;
                if (cancellation != null) cancellation.Cancel();
            }
        }

        internal void BeginLoad()
        {
            if (pending != null || String.IsNullOrWhiteSpace(input)) return;
            string request = input.Trim(), credential = showKey ? key.Trim() : "";
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            status = "正在读取 QQ 音乐歌单…";
            pending = Task.Run(() => credential.Length == 0
                ? PublicLibrary.Read(request, token)
                : QqOfficialLibrary.Read(request, credential, token), token);
        }

        void Filter()
        {
            matches.Clear();
            if (playlist != null)
            {
                string search = query.Trim();
                foreach (var track in playlist.Tracks)
                {
                    if (track.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        track.Singer.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) matches.Add(track);
                }
            }
            scrollY = 0;
        }

        internal void OpenSong(OfficialTrack track)
        {
            OpenPage(track.WebPage.AbsoluteUri);
            openedMid = track.Mid;
            status = "已打开《" + track.Name + "》的 QQ 音乐歌曲页。";
        }

        void OnDestroy()
        {
            key = "";
            if (cancellation != null)
            {
                cancellation.Cancel();
                var source = cancellation;
                pending.ContinueWith(task => { if (task.IsFaulted) GC.KeepAlive(task.Exception); source.Dispose(); });
            }
            DisposeView();
        }
    }
}
