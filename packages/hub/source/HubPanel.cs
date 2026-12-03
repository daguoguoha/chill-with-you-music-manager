// SPDX-License-Identifier: GPL-3.0-or-later
using System.Runtime.InteropServices;
using UnityEngine;
using GameTheme = ChillNeteasePlaylist.GameTheme;

namespace ChillMusicHub
{
    public sealed class HubPanel : MonoBehaviour
    {
        readonly Platform[] platforms = {
            new Platform("neteaseplaylist", "网易云音乐", "F8"),
            new Platform("qqofficial", "QQ 音乐 · 网页播放", "F9"),
            new Platform("kugouplaylist", "酷狗音乐", "F10"),
            new Platform("bilibiliplaylist", "B站音频", "F11"),
            new Platform("ximalayaplaylist", "喜马拉雅", "F7"),
            new Platform("saltplayerplaylist", "椒盐 / 本地音乐", "F6"),
            new Platform("playbackspeed", "播放倍速", "F5")
        };
        static readonly GUIContent launcher = new GUIContent("音乐平台 · F4", "选择音乐平台");
        const float Width = 338f, Height = 419f;
        float nextRefresh, nextFontLookup;
        bool choosing, f4Held, ownsFont;
        Font font;
        GUIStyle title, nameText, hint, button, shortcut, window;
        Texture2D windowFill, rowFill;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        void LateUpdate()
        {
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 1f;
                foreach (Platform platform in platforms) platform.Refresh();
            }
            // Providers own their shortcut bindings. Observe their completed Update
            // before dismissing other panels, including a previously open selector.
            Platform justOpened = null;
            foreach (Platform platform in platforms)
            {
                bool open = platform.Open;
                if (open && !platform.WasOpen) justOpened = platform;
                platform.WasOpen = open;
            }
            if (justOpened != null) SelectPlatform(justOpened);
            short key = GetAsyncKeyState(0x73);
            bool held = (key & 0x8000) != 0;
            if (Application.isFocused && !f4Held && (held || (key & 1) != 0)) ToggleSelector();
            f4Held = held;
        }

        void ToggleSelector()
        {
            choosing = !choosing;
            if (choosing) SelectPlatform(null);
        }

        void SelectPlatform(Platform selected)
        {
            foreach (Platform platform in platforms)
            {
                if (platform == selected) continue;
                platform.SetOpen(false);
                platform.WasOpen = false;
            }
            if (selected != null)
            {
                selected.SetOpen(true);
                selected.WasOpen = selected.Open;
                choosing = false;
            }
        }

        static GUIStyle Text(int size, Color color, TextAnchor alignment)
        {
            var style = new GUIStyle { fontSize = size, alignment = alignment, clipping = TextClipping.Clip };
            style.normal.textColor = color;
            return style;
        }

        void EnsureStyle()
        {
            if (window == null)
            {
                font = GameTheme.InterfaceFont(out ownsFont);
                windowFill = GameTheme.Surface(GameTheme.Window, false);
                rowFill = GameTheme.Surface(GameTheme.Card, true);
                window = new GUIStyle();
                window.normal.background = windowFill;
                title = Text(24, GameTheme.Ink, TextAnchor.MiddleLeft);
                nameText = Text(18, GameTheme.Ink, TextAnchor.MiddleLeft);
                hint = Text(14, GameTheme.Muted, TextAnchor.MiddleRight);
                shortcut = Text(16, GameTheme.Ink, TextAnchor.MiddleCenter);
                button = new GUIStyle(shortcut) { border = new RectOffset(8, 8, 8, 8) };
                button.normal.background = rowFill;
                UpdateFonts();
            }
            if (ownsFont && Time.unscaledTime >= nextFontLookup)
            {
                nextFontLookup = Time.unscaledTime + 4f;
                Font native = GameTheme.LoadedFont();
                if (native != null)
                {
                    Destroy(font);
                    font = native;
                    ownsFont = false;
                    UpdateFonts();
                }
            }
            GameTheme.FindSprites();
        }

        void UpdateFonts()
        {
            title.font = nameText.font = hint.font = button.font = shortcut.font = font;
        }

        void OnGUI()
        {
            EnsureStyle();
            float scale = Mathf.Min(Screen.width / 1600f, Screen.height / 900f);
            if (scale <= 0) return;
            Matrix4x4 matrix = GUI.matrix;
            int depth = GUI.depth;
            bool enabled = GUI.enabled;
            try
            {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
                GUI.depth = -11000;
                float y = Screen.height / scale - 165;
                var anchor = new Rect(22, y, 170, 42);
                if (GameTheme.Action(anchor, launcher, "t_ui_letterbutton", "t_ui_letterbutton_active", button, shortcut, true))
                    ToggleSelector();
                if (choosing)
                    GUI.Window(759031, new Rect(22, y - Height - 8, Width, Height), DrawChooser, GUIContent.none, GUIStyle.none);
            }
            finally { GUI.enabled = enabled; GUI.depth = depth; GUI.matrix = matrix; }
        }

        void DrawChooser(int id)
        {
            Rect panel = new Rect(0, 0, Width, Height);
            if (!GameTheme.Draw(panel, "t_ui_back", true)) GUI.Box(panel, GUIContent.none, window);
            GUI.Label(new Rect(19, 7, 246, 46), "音乐平台", title);
            if (GameTheme.Action(new Rect(Width - 39, 15, 24, 24), new GUIContent("×", "收起"), "t_ui_close", "t_ui_close_active", button, null, false))
                choosing = false;
            GameTheme.Draw(new Rect(0, 58, Width, 2), "t_ui_back_bar", false);
            for (int i = 0; i < platforms.Length; i++)
            {
                Platform platform = platforms[i];
                float y = 70f + i * 46f;
                if (i == platforms.Length - 1)
                {
                    GameTheme.Draw(new Rect(18, y + 1, Width - 36, 2), "t_ui_back_bar", false);
                    y += 12;
                }
                Rect row = new Rect(16, y, Width - 32, 40);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && platform.Available;
                bool hover = GUI.enabled && row.Contains(Event.current.mousePosition);
                if (!GameTheme.Draw(row, "t_ui_todo", true)) GUI.Box(row, GUIContent.none, button);
                if (hover) GameTheme.Draw(row, "t_ui_generalbase_outline", true);
                GUI.Label(new Rect(row.x + 16, y, 185, 40), platform.Name, nameText);
                GUI.Label(new Rect(row.xMax - 105, y, 89, 40), platform.StateText, hint);
                bool selected = GUI.Button(row, GUIContent.none, GUIStyle.none);
                GUI.enabled = enabled;
                if (selected) SelectPlatform(platform);
            }
        }

        void OnDestroy()
        {
            if (ownsFont && font != null) Destroy(font);
            if (windowFill != null) Destroy(windowFill);
            if (rowFill != null) Destroy(rowFill);
        }
    }
}
