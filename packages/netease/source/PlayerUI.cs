// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;

namespace ChillNeteasePlaylist
{
    public sealed partial class Plugin
    {
        Font font;
        float nextFontLookup;
        GUISkin panelSkin;
        readonly List<Texture2D> uiTextures = new List<Texture2D>();
        GUIStyle titleText, headingText, bodyText, mutedText, smallText, accentText, statusText;
        GUIStyle windowStyle, cardStyle, rowStyle, selectedStyle;
        GUIStyle buttonStyle, quietButton, primaryButton, inputStyle, pickerStyle, playIcon, closeStyle;
        long selectedPlaylistId;
        string selectedPlaylistTitle = "我的音乐", playlistQuery = "", cachedQuery;
        bool showImport, choosingPlaylist, showingOptions, ownsFont;
        List<Song> cachedSongs;
        readonly List<int> filteredSongs = new List<int>();
        readonly Color ink = GameTheme.Ink;
        readonly Color muted = GameTheme.Muted;
        readonly Color accent = GameTheme.Accent;

        static bool MusicHubActive
        {
            get
            {
                PluginInfo hub;
                return Chainloader.PluginInfos.TryGetValue("local.chill.musichub", out hub)
                    && hub.Instance != null && hub.Instance.isActiveAndEnabled;
            }
        }

        Texture2D Texture(Color color, bool rounded)
        {
            Texture2D texture=GameTheme.Surface(color,rounded);
            uiTextures.Add(texture);return texture;
        }
        GUIStyle centeredText, artistText;
        Texture2D dividerTexture;
        bool DrawLauncher(Rect bounds,string label)
        {
            GameTheme.FindSprites();
            return GameTheme.Action(bounds, new GUIContent(label, label), "t_ui_letterbutton", "t_ui_letterbutton_active", buttonStyle, centeredText, true);
        }
        void Divider(float y)
        {
            Rect line = new Rect(0, y, panel.width, 2);
            if (!GameTheme.Draw(line, "t_ui_back_bar", false)) GUI.DrawTexture(line, dividerTexture);
        }
        GUIStyle BoxStyle(Color color)
        {
            GUIStyle style = new GUIStyle();
            style.normal.background = Texture(color, true);
            style.border = new RectOffset(8, 8, 8, 8);
            return style;
        }
        GUIStyle TextStyle(int size, Color color, bool bold)
        {
            GUIStyle style = new GUIStyle();
            style.font = font; style.fontSize = size;
            style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            style.normal.textColor = color; style.alignment = TextAnchor.MiddleLeft;
            style.clipping = TextClipping.Clip; return style;
        }
        GUIStyle ButtonStyle(Color background, Color hover, Color text)
        {
            GUIStyle style = new GUIStyle();
            style.font = font; style.fontSize = 15; style.alignment = TextAnchor.MiddleCenter;
            style.border = new RectOffset(8, 8, 8, 8);
            style.padding = new RectOffset(10, 10, 2, 2);
            Texture2D normal = Texture(background, true), over = Texture(hover, true);
            foreach (GUIStyleState state in new[] { style.normal, style.onNormal, style.focused, style.onFocused })
            { state.background = normal; state.textColor = text; }
            foreach (GUIStyleState state in new[] { style.hover, style.onHover, style.active, style.onActive })
            { state.background = over; state.textColor = text; }
            return style;
        }
        void EnsureUI()
        {
            if (panelSkin != null)
            {
                if (ownsFont && visible && Time.realtimeSinceStartup >= nextFontLookup)
                {
                    nextFontLookup = Time.realtimeSinceStartup + 3;
                    Font loaded = GameTheme.LoadedFont();
                    if (loaded != null)
                    {
                        Font fallback = font; font = loaded; ownsFont = false;
                        panelSkin.font = font;
                        foreach (GUIStyle style in new[] { titleText, headingText, bodyText, mutedText, smallText, accentText,
                            statusText, centeredText, artistText, pickerStyle, playIcon, closeStyle, rowStyle, buttonStyle,
                            quietButton, primaryButton, inputStyle, heartStyle, lyricMain, lyricNext, lyricCaption, lyricShadow, lyricNextShadow })
                            if (style != null) style.font = font;
                        Destroy(fallback);
                    }
                }
                return;
            }
            font = GameTheme.InterfaceFont(out ownsFont);
            panelSkin = Instantiate(GUI.skin); panelSkin.font = font;
            dividerTexture=Texture(GameTheme.Rule,false);
            titleText = TextStyle(27, ink, false);
            centeredText = TextStyle(16, ink, false);
            centeredText.alignment = TextAnchor.MiddleCenter;
            artistText = TextStyle(13, ink, false);
            headingText = TextStyle(21, ink, false);
            bodyText = TextStyle(18, ink, false);
            mutedText = TextStyle(14, muted, false);
            smallText = TextStyle(12, muted, false);
            statusText=TextStyle(13,muted,false);statusText.wordWrap=true;statusText.alignment=TextAnchor.UpperLeft;
            accentText = TextStyle(15, accent, false);
            windowStyle = new GUIStyle();
            windowStyle.normal.background = Texture(GameTheme.Window, false);
            cardStyle = BoxStyle(GameTheme.Card);
            selectedStyle = BoxStyle(GameTheme.Selected);
            rowStyle = ButtonStyle(new Color(0, 0, 0, 0), GameTheme.Hover, ink);
            buttonStyle = ButtonStyle(GameTheme.Button, GameTheme.Hover, ink);
            quietButton = ButtonStyle(new Color(0, 0, 0, 0), GameTheme.Hover, muted);
            primaryButton = ButtonStyle(GameTheme.Selected, GameTheme.Hover, ink);
            pickerStyle = ButtonStyle(GameTheme.Input, GameTheme.Hover, ink);
            pickerStyle.fontSize = 17;
            playIcon = TextStyle(19, muted, false);
            playIcon.alignment = TextAnchor.MiddleCenter;
            closeStyle = new GUIStyle(quietButton);
            closeStyle.fontSize = 21;
            closeStyle.padding = new RectOffset();
            closeStyle.normal.background = Texture(GameTheme.Button, true);
            inputStyle = new GUIStyle(panelSkin.textField);
            inputStyle.font = font; inputStyle.fontSize = 15;
            inputStyle.alignment = TextAnchor.MiddleLeft;
            inputStyle.padding = new RectOffset(12, 12, 4, 4);
            inputStyle.border = new RectOffset(8, 8, 8, 8);
            Texture2D input = Texture(GameTheme.Input, true);
            Texture2D focused = Texture(GameTheme.Focused, true);
            inputStyle.normal.background = inputStyle.hover.background = input;
            inputStyle.focused.background = inputStyle.active.background = focused;
            inputStyle.normal.textColor = inputStyle.hover.textColor = inputStyle.focused.textColor = inputStyle.active.textColor = ink;
            panelSkin.verticalScrollbar = new GUIStyle();
            panelSkin.verticalScrollbar.fixedWidth = 8;
            panelSkin.verticalScrollbar.normal.background = Texture(GameTheme.ScrollTrack, true);
            panelSkin.verticalScrollbarThumb = BoxStyle(GameTheme.Ink);
            panelSkin.verticalScrollbarThumb.fixedWidth = 8;
            panelSkin.verticalScrollbarUpButton = new GUIStyle();
            panelSkin.verticalScrollbarDownButton = new GUIStyle();
            panelSkin.horizontalSlider = BoxStyle(GameTheme.Rule);
            panelSkin.horizontalSlider.fixedHeight = 4;
            panelSkin.horizontalSlider.margin = new RectOffset(0, 0, 8, 0);
            panelSkin.horizontalSliderThumb = BoxStyle(accent);
            panelSkin.horizontalSliderThumb.fixedWidth = 12;
            panelSkin.horizontalSliderThumb.fixedHeight = 12;
        }
        internal void RenderPanel()
        {
            if (firstGui) { firstGui = false; Logger.LogInfo("网易云运行对象 OnGUI 已开始。"); }
            EnsureUI();
            GUISkin previousSkin = GUI.skin;
            Matrix4x4 previousMatrix = GUI.matrix;
            int previousDepth = GUI.depth; bool previousEnabled = GUI.enabled;
            float scale = Mathf.Max(0.4f, Mathf.Min(Screen.width / 1600f, Screen.height / 900f));
            try
            {
                GUI.skin = panelSkin; GUI.depth = -10000;
                GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1));
                RenderLyrics();
                if (!visible)
                {
                    if (showLauncher.Value && !MusicHubActive && DrawLauncher(new Rect(22, Screen.height / scale - 165, 170, 42), "网易云音乐  ·  F8")) SetMusicPanelOpen(true);
                    if (Time.realtimeSinceStartup < nativeNoticeUntil)
                    {
                        float width = Mathf.Min(720, Screen.width / scale - 40);
                        Rect notice = new Rect((Screen.width / scale - width) / 2, Screen.height / scale - 220, width, 44);
                        GUI.Box(notice, "", cardStyle);
                        Label(new Rect(notice.x+14, notice.y+8, width-28, 28), Fit(nativeNoticeMessage, bodyText, width-28), bodyText);
                    }
                    return;
                }
                panel.x = Mathf.Clamp(panel.x, 0, Mathf.Max(0, Screen.width / scale - panel.width));
                panel.y = Mathf.Clamp(panel.y, 0, Mathf.Max(0, Screen.height / scale - panel.height));
                if (!lyricsSettingsOpen) panel = GUI.Window(174938, panel, DrawPanel, "", GUIStyle.none);
            }
            finally { LyricsGuiFocus(); GUI.skin = previousSkin; GUI.matrix = previousMatrix; GUI.depth = previousDepth; GUI.enabled = previousEnabled; }
        }
        string Input(Rect rect, string value, string name, string placeholder)
        {
            GUI.SetNextControlName(name);
            string result = GUI.TextField(rect, value, inputStyle);
            if (string.IsNullOrEmpty(result) && GUI.GetNameOfFocusedControl() != name)
                GUI.Label(new Rect(rect.x + 12, rect.y, rect.width - 24, rect.height), placeholder, mutedText);
            return result;
        }
        string Fit(string value, GUIStyle style, float width)
        {
            value = value ?? "";
            if (style.CalcSize(new GUIContent(value)).x <= width) return value;
            int low = 0, high = value.Length;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (style.CalcSize(new GUIContent(value.Substring(0, middle) + "…")).x <= width) low = middle;
                else high = middle - 1;
            }
            if (low > 0 && char.IsHighSurrogate(value[low - 1])) low--;
            return value.Substring(0, low) + "…";
        }
        void Label(Rect rect, string value, GUIStyle style)
        { GUI.Label(rect, new GUIContent(Fit(value, style, rect.width), value), style); }
        void DrawPanel(int id)
        {
            GameTheme.FindSprites();
            Rect background = new Rect(0, 0, panel.width, panel.height);
            if (!GameTheme.Draw(background, "t_ui_back", true)) GUI.Box(background, "", windowStyle);
            GUI.Label(new Rect(20, 12, 412, 42), "播放列表", titleText);
            if (GameTheme.Action(new Rect(456, 12, 28, 28), new GUIContent("×", "收起 F8"), "t_ui_close", "t_ui_close_active", closeStyle, null, false)) SetMusicPanelOpen(false);
            Divider(63);
            string label = "网易云音乐 · " + selectedPlaylistTitle;
            if (GameTheme.Action(new Rect(20, 78, 460, 34), new GUIContent(Fit(label, centeredText, 400), label),
                "t_ui_generalbase_outline", "t_ui_generalbase_outline", pickerStyle, centeredText, true))
            {
                choosingPlaylist = !choosingPlaylist; showingOptions = false; showImport = false;
                GUI.FocusControl(null);
            }
            if (choosingPlaylist || !GameTheme.Draw(new Rect(451, 87, 16, 16), "t_ui_pulldown", false))
                GUI.Label(new Rect(447, 80, 28, 29), choosingPlaylist ? "▴" : "▾", playIcon);
            GUI.enabled = ready && logged && !busy;
            if (GameTheme.Action(new Rect(20, 121, 90, 34), new GUIContent("＋ 导入"), "t_ui_letterbutton", "t_ui_letterbutton_active", buttonStyle, centeredText, true))
            { choosingPlaylist = false; showingOptions = false; showImport = true; }
            GUI.enabled = ready && !busy && (logged || !qrPolling);
            if (GUI.Button(new Rect(118, 121, 76, 34), logged ? "刷新" : "重连", buttonStyle))
            { if (logged) RefreshPlaylists(); else RetrySavedAccount(); }
            GUI.enabled = ready && !busy;
            if (GUI.Button(new Rect(202, 121, 110, 34), logged ? "切换账号" : "扫码登录", buttonStyle)) { choosingPlaylist = false; showingOptions = false; Login(); }
            GUI.enabled = true;
            if (GUI.Button(new Rect(394, 121, 86, 34), "设置", showingOptions ? primaryButton : buttonStyle))
            { showingOptions = !showingOptions; choosingPlaylist = false; showImport = false; }
            Divider(165);
            if (choosingPlaylist) DrawSidebar();
            else if (showingOptions) DrawPlayer();
            else if (showImport) DrawImport();
            else if (qrGenerating || qrImage != null || !logged) DrawLogin();
            else DrawLibrary();
            Divider(652);
            GUI.Label(new Rect(20, 665, 460, 56), new GUIContent(status, status), statusText);
            GUI.DragWindow(new Rect(0, 0, 449, 63));
        }
        void DrawSidebar()
        {
            playlistQuery = Input(new Rect(20, 178, 460, 34), playlistQuery, "playlist-search", "搜索歌单");
            List<Playlist> shown = playlists.FindAll(delegate(Playlist p) { return string.IsNullOrEmpty(playlistQuery) || p.name.IndexOf(playlistQuery, StringComparison.OrdinalIgnoreCase) >= 0; });
            Rect view = new Rect(20, 225, 460, 411);
            playlistScroll = GUI.BeginScrollView(view, playlistScroll, new Rect(0, 0, 441, Mathf.Max(view.height, shown.Count * 52)), false, false);
            GUI.enabled = logged && !busy;
            int first = Mathf.Max(0, (int)(playlistScroll.y / 52) - 1);
            int last = Mathf.Min(shown.Count, (int)((playlistScroll.y + view.height) / 52) + 2);
            for (int i = first; i < last; i++)
            {
                Playlist playlist = shown[i];
                Rect row = new Rect(0, i * 52, 441, 45);
                bool selected = selectedPlaylistId == playlist.id;
                if (selected || !GameTheme.Draw(row, "t_ui_todo", true)) GUI.Box(row, "", selected ? selectedStyle : cardStyle);
                if (GUI.Button(row, new GUIContent("", playlist.name), rowStyle))
                { choosingPlaylist = false; OpenPlaylist(playlist.id, playlist.name); }
                if (selected) GUI.Label(new Rect(6, row.y, 30, 45), "✓", playIcon);
                Label(new Rect(40, row.y + 2, 394, 24), playlist.name, bodyText);
                GUI.Label(new Rect(40, row.y + 25, 394, 18), playlist.id == RecommendationId ? "点击获取最新推荐" : playlist.songCount + " 首歌曲", smallText);
            }
            GUI.enabled = true;
            GUI.EndScrollView();
            if (shown.Count == 0) GUI.Label(new Rect(20, 239, 455, 30), string.IsNullOrEmpty(playlistQuery) ? "暂无可选列表" : "没有匹配的列表", mutedText);
        }
        void UpdateFilter()
        {
            if (ReferenceEquals(cachedSongs, songs) && cachedQuery == query) return;
            cachedSongs = songs; cachedQuery = query; filteredSongs.Clear();
            for (int i = 0; i < songs.Count; i++)
                if (string.IsNullOrEmpty(query) || songs[i].Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) filteredSongs.Add(i);
        }
        Song CurrentSong()
        { return current >= 0 && current < queue.Length ? queue[current] : null; }
        static string Artists(Song song)
        { return song == null || song.artists == null ? "" : string.Join(" / ", song.artists.ToArray()); }
        static string TimeText(double seconds)
        { int total = Math.Max(0, (int)seconds); return (total / 60) + ":" + (total % 60).ToString("00"); }
        void DrawLibrary()
        {
            string search = Input(new Rect(20, 178, 460, 34), query, "song-search", "搜索歌曲或歌手");
            if (search != query) { query = search; songScroll = Vector2.zero; }
            UpdateFilter();
            if (filteredSongs.Count == 0)
            {
                string message = songs.Count == 0 ? (selectedPlaylistId == 0 ? "请从上方选择列表" : "这张歌单暂时没有歌曲") : "没有找到匹配的歌曲";
                GUI.Label(new Rect(20, 259, 460, 30), message, headingText);
                if (songs.Count > 0 && GUI.Button(new Rect(20, 307, 108, 32), "清空搜索", buttonStyle)) query = "";
                return;
            }
            Rect view = new Rect(20, 225, 460, 380);
            songScroll = GUI.BeginScrollView(view, songScroll, new Rect(0, 0, 441, Mathf.Max(view.height, filteredSongs.Count * 50)), false, false);
            int first = Mathf.Max(0, (int)(songScroll.y / 50) - 1);
            int last = Mathf.Min(filteredSongs.Count, (int)((songScroll.y + view.height) / 50) + 2);
            var service = NativeService;
            var now = service == null ? null : service.PlayingMusic;
            GUI.enabled = ready && !busy;
            for (int rowIndex = first; rowIndex < last; rowIndex++)
            {
                int songIndex = filteredSongs[rowIndex]; Song song = songs[songIndex];
                Rect row = new Rect(0, rowIndex * 50, 441, 44);
                bool active = now != null && now.UUID == CloudPrefix + song.id;
                if (active || !GameTheme.Draw(row, "t_ui_todo", true)) GUI.Box(row, "", active ? selectedStyle : cardStyle);
                if (GUI.Button(new Rect(0, row.y, 393, 44), new GUIContent("", song.Label), rowStyle))
                    Play(songs.ToArray(), songIndex, false);
                if (active && !service.IsPause)
                {
                    for (int bar = 0; bar < 4; bar++)
                    {
                        int height = 7 + bar * 3;
                        Rect level = new Rect(8 + bar * 5, row.y + 30 - height, 4, height);
                        if (!GameTheme.Draw(level, "t_ui_musiclist_activebar", false)) GUI.DrawTexture(level, dividerTexture);
                    }
                }
                else if (active || !GameTheme.Draw(new Rect(9, row.y + 11, 23, 23), "t_ui_musiclist_play", false))
                    GUI.Label(new Rect(4, row.y, 32, 44), active ? "Ⅱ" : "▶", playIcon);
                Label(new Rect(40, row.y + 1, 295, 24), song.name, bodyText);
                Label(new Rect(40, row.y + 24, 295, 18), Artists(song), artistText);
                GUI.Label(new Rect(339, row.y + 1, 50, 42), song.duration > 0 ? TimeText(song.duration) : "", smallText);
                DrawHeart(new Rect(397, row.y + 3, 39, 38), song);
            }
            GUI.enabled = true; GUI.EndScrollView();
            GUI.Label(new Rect(20, 615, 460, 24), string.IsNullOrEmpty(query) ? songs.Count + " 首歌曲" : "搜索结果  " + filteredSongs.Count + " / " + songs.Count, smallText);
        }
        void DrawLogin()
        {
            GUI.Label(new Rect(20, 180, 460, 38), "账号登录", headingText);
            GUI.Label(new Rect(20, 221, 460, 32), "连接网易云账号，查看你创建和收藏的歌单。", mutedText);
            if (qrImage != null)
            {
                GUI.Box(new Rect(117, 262, 266, 266), "", cardStyle);
                GUI.DrawTexture(new Rect(128, 273, 244, 244), qrImage, ScaleMode.ScaleToFit);
                GUI.Label(new Rect(36, 547, 430, 29), "打开手机网易云，扫一扫", headingText);
                GUI.Label(new Rect(36, 581, 430, 25), "扫码后，请在手机上确认登录。", mutedText);
            }
            else
            {
                GUI.Box(new Rect(20, 269, 460, 184), "", cardStyle);
                GUI.Label(new Rect(40, 289, 420, 30), ready ? "用手机网易云扫码连接" : "正在连接网易云…", mutedText);
                GUI.enabled = ready && !busy;
                if (GUI.Button(new Rect(40, 350, 204, 42), qrGenerating ? "正在获取二维码…" : "扫码登录", primaryButton)) Login();
                GUI.enabled = true;
            }
        }
        void DrawImport()
        {
            GUI.Label(new Rect(20, 183, 460, 36), "导入网易云歌单", headingText);
            GUI.Label(new Rect(20, 229, 460, 30), "粘贴完整歌单链接，或输入数字 ID。", mutedText);
            GUI.Box(new Rect(20, 280, 460, 257), "", cardStyle);
            GUI.Label(new Rect(36, 296, 428, 30), "歌单链接 / ID", bodyText);
            playlistLink = Input(new Rect(36, 340, 428, 42), playlistLink, "playlist-link", "https://music.163.com/#/playlist?id=…");
            GUI.Label(new Rect(36, 397, 428, 46), "分享短链接需先打开，再复制完整歌单地址。", mutedText);
            GUI.enabled = ready && !busy;
            if (GUI.Button(new Rect(36, 459, 156, 40), "读取歌单", primaryButton))
            {
                long playlistId = Rules.PlaylistId(playlistLink);
                if (playlistId > 0) OpenPlaylist(playlistId, "导入的歌单");
                else status = "请输入网易云完整歌单链接或数字 ID。";
            }
            GUI.enabled = true;
            if (GUI.Button(new Rect(206, 459, 110, 40), "返回", quietButton)) showImport = false;
        }
        void TogglePlayback()
        {
            if (audio != null && audio.clip != null)
            { if (paused) audio.UnPause(); else audio.Pause(); paused = !paused; return; }
            if (busy || !ready) return;
            if (queue.Length > 0 && current >= 0) Play(queue, current, false);
            else if (filteredSongs.Count > 0) Play(songs.ToArray(), filteredSongs[0], false);
        }
        void DrawPlayer()
        {
            GUI.Label(new Rect(20, 180, 460, 38), "播放设置", headingText);
            DrawCurrentHeart();
            if (GUI.Button(new Rect(20, 278, 180, 36), "歌词设置", quietButton)) lyricsSettingsOpen = true;
            Label(new Rect(20, 228, 392, 30), logged ? nickname : "未登录", bodyText);
            if (GUI.Button(new Rect(20, 463, 460, 38), new GUIContent("播放方式：" + (progressivePlayback.Value ? "边下边播" : "经典"), "点击切换，下次点播生效。经典连接未完成时会自动尝试兼容方式。"), quietButton))
            { progressivePlayback.Value = !progressivePlayback.Value; Config.Save(); status = "已切换为" + (progressivePlayback.Value ? "边下边播" : "经典播放") + "，下次点播生效。"; }
            if (MusicHubActive)
                GUI.Label(new Rect(20, 332, 460, 38), "音乐平台入口  ·  F4", mutedText);
            else if (GUI.Button(new Rect(20, 332, 460, 38), showLauncher.Value ? "隐藏游戏内入口（F8）" : "显示游戏内入口（F8）", quietButton))
            {
                showLauncher.Value = !showLauncher.Value;
                Config.Save();
            }
            if (GUI.Button(new Rect(20, 392, 460, 38), new GUIContent("听歌记录：" + (reportListening.Value ? "已开启" : "已关闭") + " · " + listeningMessage, "按游戏内真实播放时长上报；是否计入账号统计由网易云决定。"), quietButton)) ToggleListening();
            if (GUI.Button(new Rect(20, 548, 225, 40), "收起并使用原生播放器", primaryButton)) SetMusicPanelOpen(false);
        }
        void DisposeUI()
        {
            DisposeLyricsUI();
            if (panelSkin != null) Destroy(panelSkin);
            if (ownsFont && font != null) Destroy(font);
            foreach (Texture2D texture in uiTextures) if (texture != null) Destroy(texture);
            uiTextures.Clear();
        }
    }
}

