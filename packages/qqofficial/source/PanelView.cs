// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ChillQQMusicPlaylist
{
    public sealed partial class QqPanel
    {
        const float PanelWidth = 500, PanelHeight = 730, Inset = 20, RowPitch = 53;
        static readonly Color Ink = new Color32(252, 252, 252, 255);
        static readonly Color Lavender = new Color32(153, 153, 190, 255);
        static readonly Color Shell = new Color32(17, 18, 34, 174);
        static readonly Color Row = new Color32(44, 41, 70, 255);
        static readonly Color Hot = new Color32(67, 62, 91, 255);
        static readonly Color Well = new Color32(23, 22, 40, 240);
        readonly List<Texture2D> materials = new List<Texture2D>();
        Font font;
        bool ownsFont, editing = true, searching;
        float nextFontLookup;
        float scrollY;
        string openedMid = "";
        GUIStyle heading, title, artist, small, center, inputStyle, windowStyle, rowStyle, menuStyle, controlStyle;
        GUIStyle trackStyle, thumbStyle, statusStyle;
        Texture2D playMark, selectedMark, closeMark, downMark;

        Texture2D Texture(int size, Func<float,float,Color> pixel)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Bilinear;
            texture.hideFlags = HideFlags.HideAndDontSave;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = pixel(x + .5f, size - y - .5f);
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            materials.Add(texture);
            return texture;
        }

        Texture2D Surface(Color fill, float radius, Color edge, float border)
        {
            return Texture(24, delegate(float x, float y) {
                float dx = Mathf.Max(radius - x, x - 24 + radius, 0);
                float dy = Mathf.Max(radius - y, y - 24 + radius, 0);
                float distance = radius - Mathf.Sqrt(dx * dx + dy * dy);
                distance = Mathf.Min(distance, x, y, 24 - x, 24 - y);
                var color = border > 0 ? Color.Lerp(edge, fill, Mathf.Clamp01(distance - border + .5f)) : fill;
                color.a *= Mathf.Clamp01(distance + .5f);
                return color;
            });
        }

        GUIStyle SurfaceStyle(Color fill, Color hover, float radius, float border)
        {
            var style = new GUIStyle { border = new RectOffset(10, 10, 10, 10) };
            style.normal.background = Surface(fill, radius, Lavender, border);
            style.hover.background = Surface(hover, radius, Lavender, border);
            style.active.background = style.hover.background;
            style.focused.background = style.normal.background;
            return style;
        }

        GUIStyle Type(int size, TextAnchor align, Color color)
        {
            var style = new GUIStyle { alignment = align, font = font, fontSize = size, clipping = TextClipping.Clip, richText = false };
            style.normal.textColor = color;
            return style;
        }

        void MakeStyles()
        {
            // Prefer a loaded, CJK-capable UI font. The game owns these assets.
            foreach (var candidate in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (candidate == null || !candidate.dynamic) continue;
                if (candidate.name.IndexOf("IBMPlexSansSC", StringComparison.OrdinalIgnoreCase) >= 0)
                { font = candidate; break; }
                if (font == null && candidate.HasCharacter('歌') && candidate.HasCharacter('单')) font = candidate;
            }
            if (font == null)
            {
                font = Font.CreateDynamicFontFromOSFont(new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 18);
                ownsFont = true;
            }
            windowStyle = new GUIStyle();
            heading = Type(29, TextAnchor.MiddleLeft, Ink);
            title = Type(19, TextAnchor.MiddleLeft, Ink);
            artist = Type(14, TextAnchor.MiddleLeft, Ink);
            small = Type(15, TextAnchor.MiddleLeft, Lavender);
            center = Type(16, TextAnchor.MiddleCenter, Ink);
            statusStyle = Type(14, TextAnchor.UpperLeft, Ink);
            statusStyle.wordWrap = true;
            rowStyle = SurfaceStyle(Row, Hot, 8, 0);
            menuStyle = SurfaceStyle(Well, Row, 4, 1.5f);
            controlStyle = SurfaceStyle(Row, Hot, 10, 1);
            inputStyle = new GUIStyle(menuStyle) { font = font, fontSize = 16, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(8, 8, 0, 0), clipping = TextClipping.Clip };
            inputStyle.normal.textColor = inputStyle.hover.textColor = inputStyle.focused.textColor = Ink;
            trackStyle = SurfaceStyle(new Color32(10, 9, 20, 245), Well, 4, 0);
            thumbStyle = SurfaceStyle(Lavender, Ink, 4, 0);
            playMark = Texture(24, delegate(float x, float y) {
                var c = Lavender; c.a *= Mathf.Clamp01(Mathf.Min(x - 5, (21 - x) * .64f - Mathf.Abs(y - 12)) + .5f); return c;
            });
            selectedMark = Texture(24, delegate(float x, float y) {
                var c = Ink;
                bool left = x >= 2 && x <= 5, middle = x >= 10 && x <= 13, right = x >= 18 && x <= 21;
                if (y > 21 || !(left && y >= 13 || middle && y >= 7 || right && y >= 3)) c.a = 0;
                else if (x < 3 || x < 11 && middle || x < 19 && right) c = new Color32(80, 237, 255, 255);
                else if (x > 4 && left || x > 12 && middle || x > 20) c = new Color32(255, 90, 195, 255);
                return c;
            });
            closeMark = Texture(24, delegate(float x, float y) {
                float dx = x - 12, dy = y - 12;
                var c = Mathf.Abs(dx) <= 7 && Mathf.Abs(dy) <= 7 && Mathf.Abs(Mathf.Abs(dx) - Mathf.Abs(dy)) < 1.6f ? Well : Lavender;
                c.a *= Mathf.Clamp01(11.5f - Mathf.Sqrt(dx * dx + dy * dy)); return c;
            });
            downMark = Texture(24, delegate(float x, float y) {
                var c = Lavender;
                c.a *= Mathf.Clamp01(1.8f - Mathf.Abs(y - 15 + Mathf.Abs(x - 12))) * Mathf.Clamp01(8 - Mathf.Abs(x - 12));
                return c;
            });
            nextFontLookup = Time.realtimeSinceStartup + 3;
        }

        void RefreshSceneFont()
        {
            if (font != null && font.name.IndexOf("IBMPlexSansSC", StringComparison.OrdinalIgnoreCase) >= 0) return;
            if (Time.realtimeSinceStartup < nextFontLookup) return;
            nextFontLookup = Time.realtimeSinceStartup + 3;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (candidate == null || !candidate.dynamic ||
                    candidate.name.IndexOf("IBMPlexSansSC", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Font old = ownsFont ? font : null;
                font = candidate;
                ownsFont = false;
                heading.font = title.font = artist.font = small.font = center.font = inputStyle.font = statusStyle.font = font;
                if (old != null) Destroy(old);
                break;
            }
        }

        void OnGUI()
        {
            if (!visible) return;
            float scale = Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
            if (scale <= 0) return;
            var matrix = GUI.matrix;
            var depth = GUI.depth;
            bool enabled = GUI.enabled;
            try
            {
                if (heading == null) MakeStyles();
                RefreshSceneFont();
                GameTheme.FindSprites();
                GUI.depth = -100;
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
                GUI.Window(759019, new Rect(30, 0, PanelWidth, PanelHeight), DrawWindow, GUIContent.none, windowStyle);
            }
            finally { GUI.enabled = enabled; GUI.depth = depth; GUI.matrix = matrix; }
        }

        static void Fill(Rect rect, Color color)
        {
            Color before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = before;
        }

        bool Button(Rect rect, string text, GUIStyle style)
        {
            if (GameTheme.Draw(rect, rect.Contains(Event.current.mousePosition) && GUI.enabled ? "t_ui_letterbutton_active" : "t_ui_letterbutton", true))
            {
                GUI.Label(rect, text, center);
                return GUI.Button(rect, GUIContent.none, GUIStyle.none);
            }
            bool click = GUI.Button(rect, GUIContent.none, style);
            GUI.Label(rect, text, center);
            return click;
        }

        void DrawWindow(int id)
        {
            const float width = PanelWidth - 2 * Inset;
            var panel = new Rect(0, 0, PanelWidth, PanelHeight);
            if (!GameTheme.Draw(panel, "t_ui_back", true)) Fill(panel, Shell);
            GUI.Label(new Rect(Inset, 20, 400, 50), "QQ 音乐 · 网页播放", heading);
            var close = new Rect(PanelWidth - 34, 7, 24, 24);
            if (GUI.Button(close, new GUIContent("", "收起 F9"), GUIStyle.none)) Toggle();
            if (!GameTheme.Draw(close, close.Contains(Event.current.mousePosition) ? "t_ui_close_active" : "t_ui_close", false))
                GUI.DrawTexture(close, closeMark);
            Divider(73);

            var menu = new Rect(Inset, 90, width, 32);
            bool importVisible = editing;
            bool nativeMenu = GameTheme.Draw(menu, "t_ui_generalbase_outline", true);
            if (GUI.Button(menu, GUIContent.none, nativeMenu ? GUIStyle.none : menuStyle))
            {
                editing = !editing;
                if (!editing) { showKey = false; key = ""; }
                importVisible = editing;
            }
            string menuText = playlist == null ? "QQ 音乐 · 导入歌单" : "QQ 音乐 · " + playlist.Name;
            GUI.Label(new Rect(Inset + 15, 90, width - 50, 32), menuText, center);
            var arrow = new Rect(PanelWidth - Inset - 23, 98, 16, 16);
            if (!GameTheme.Draw(arrow, "t_ui_pulldown", false)) GUI.DrawTexture(arrow, downMark);

            float y = 131;
            if (importVisible) y = DrawImport(y);
            else
            {
                if (Button(new Rect(Inset, y, 93, 30), "导入歌单", controlStyle)) editing = true;
                if (playlist != null && Button(new Rect(Inset + 101, y, 81, 30), searching ? "收起搜索" : "搜索", controlStyle))
                {
                    searching = !searching;
                    if (!searching && query.Length > 0) { query = ""; Filter(); }
                }
                if (playlist != null) GUI.Label(new Rect(PanelWidth - Inset - 76, y, 76, 30), "共 " + playlist.Tracks.Count + " 首", small);
                y += 37;
            }
            if (searching && playlist != null)
            {
                GUI.Label(new Rect(Inset, y, 78, 29), "歌曲或歌手", small);
                string next = GUI.TextField(new Rect(Inset + 85, y, width - 85, 29), query, 150, inputStyle);
                if (query != next) { query = next; Filter(); }
                y += 38;
            }
            Divider(y);
            float bottom = PanelHeight - 103;
            var listBounds = new Rect(Inset, y + 5, width, bottom - y - 8);
            if (playlist != null && matches.Count > 0) DrawRows(listBounds);
            else if (playlist != null && query.Length > 0) GUI.Label(listBounds, "没有匹配的歌曲或歌手。", statusStyle);
            if (!String.IsNullOrEmpty(status)) GUI.Label(new Rect(Inset, bottom + 2, width, 33), status, statusStyle);
        }

        static void Divider(float y)
        {
            var bounds = new Rect(0, y, PanelWidth, 2);
            if (!GameTheme.Draw(bounds, "t_ui_back_bar", true)) Fill(bounds, Lavender);
        }

        float DrawImport(float y)
        {
            const float width = PanelWidth - 2 * Inset;
            GUI.Label(new Rect(Inset, y, 315, 27), "歌单链接或数字 ID", small);
            if (Button(new Rect(PanelWidth - Inset - 104, y, 104, 28), "官网扫码登录", controlStyle))
            {
                OpenPage("https://y.qq.com/n/ryqq/profile");
                status = "在 QQ 音乐官网点击登录，用手机扫码确认。";
            }
            y += 34;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && pending == null;
            input = GUI.TextField(new Rect(Inset, y, width - 85, 32), input, 2048, inputStyle);
            GUI.enabled = enabled && (pending != null || !String.IsNullOrWhiteSpace(input));
            if (Button(new Rect(PanelWidth - Inset - 77, y, 77, 32), pending != null ? "取消" : "加载", controlStyle))
            {
                if (pending != null) cancellation.Cancel(); else BeginLoad();
            }
            y += 39;
            GUI.enabled = enabled && pending == null;
            if (Button(new Rect(Inset, y, 120, 29), showKey ? "收起个人授权" : "使用个人授权", controlStyle))
            { showKey = !showKey; if (!showKey) key = ""; }
            GUI.enabled = enabled;
            if (showKey)
            {
                if (Button(new Rect(Inset + 130, y, 110, 29), "获取个人密钥", controlStyle)) OpenPage(QqOfficialLibrary.AccountPage);
                y += 35;
                key = GUI.PasswordField(new Rect(Inset, y, width, 30), key, '●', 525, inputStyle);
            }
            else GUI.Label(new Rect(Inset + 132, y, 310, 29), "公开歌单可直接加载。", small);
            return y + 39;
        }

        void DrawRows(Rect bounds)
        {
            float extent = matches.Count * RowPitch - 7;
            float maxScroll = Mathf.Max(0, extent - bounds.height);
            var ev = Event.current;
            if (ev.type == EventType.ScrollWheel && bounds.Contains(ev.mousePosition))
            { scrollY = Mathf.Clamp(scrollY + ev.delta.y * RowPitch * .65f, 0, maxScroll); ev.Use(); }
            scrollY = Mathf.Clamp(scrollY, 0, maxScroll);
            if (maxScroll > 0)
            {
                thumbStyle.fixedHeight = Mathf.Max(18, bounds.height * bounds.height / extent);
                thumbStyle.fixedWidth = 8;
                scrollY = GUI.VerticalSlider(new Rect(bounds.xMax - 8, bounds.y, 8, bounds.height), scrollY, 0, maxScroll, trackStyle, thumbStyle);
                float thumbY = bounds.y + (bounds.height - thumbStyle.fixedHeight) * scrollY / maxScroll;
                GameTheme.Draw(new Rect(bounds.xMax - 8, thumbY, 8, thumbStyle.fixedHeight), "t_ui_scrollbar", true);
            }
            float width = bounds.width - 22;
            int first = Mathf.FloorToInt(scrollY / RowPitch);
            int end = Mathf.Min(matches.Count, Mathf.CeilToInt((scrollY + bounds.height) / RowPitch));
            GUI.BeginGroup(bounds);
            try
            {
                for (int i = first; i < end; i++)
                {
                    OfficialTrack track = matches[i];
                    float y = i * RowPitch - scrollY;
                    var rect = new Rect(0, y, width, RowPitch - 8);
                    bool nativeRow = GameTheme.Draw(rect, "t_ui_todo", true);
                    if (nativeRow && rect.Contains(Event.current.mousePosition)) Fill(rect, new Color(1, 1, 1, .075f));
                    if (GUI.Button(rect, new GUIContent("", track.Name + " · " + track.Singer), nativeRow ? GUIStyle.none : rowStyle)) OpenSong(track);
                    var mark = new Rect(12, y + 11, 23, 23);
                    if (track.Mid == openedMid) GUI.DrawTexture(mark, selectedMark);
                    else if (!GameTheme.Draw(mark, "t_ui_musiclist_play", false)) GUI.DrawTexture(mark, playMark);
                    GUI.Label(new Rect(46, y, width - 55, 25), track.Name, title);
                    GUI.Label(new Rect(46, y + 23, width - 55, 21), track.Singer, artist);
                }
            }
            finally { GUI.EndGroup(); }
        }

        void DisposeView()
        {
            foreach (var texture in materials) if (texture != null) Destroy(texture);
            if (ownsFont && font != null) Destroy(font);
        }
    }
}
