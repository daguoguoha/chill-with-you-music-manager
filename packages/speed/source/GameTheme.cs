// SPDX-License-Identifier: GPL-3.0-or-later
// UI resources belong to the running game. Each plugin can also run independently.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;

namespace ChillPlaybackSpeed
{
    internal static class GameTheme
    {
        internal static readonly Color Ink = new Color32(247, 247, 252, 255);
        internal static readonly Color Muted = new Color32(153, 153, 190, 255);
        internal static readonly Color Accent = Color.white;
        internal static readonly Color Window = new Color32(13, 15, 28, 208);
        internal static readonly Color Card = new Color32(44, 41, 70, 255);
        internal static readonly Color Selected = new Color32(69, 61, 86, 255);
        internal static readonly Color Hover = new Color32(77, 73, 99, 190);
        internal static readonly Color Button = new Color32(44, 41, 70, 222);
        internal static readonly Color Input = new Color32(21, 25, 42, 250);
        internal static readonly Color Focused = new Color32(50, 48, 72, 255);
        internal static readonly Color Rule = new Color32(153, 153, 190, 215);
        internal static readonly Color ScrollTrack = new Color32(6, 6, 14, 244);
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        static float nextLookup;

        internal static Font LoadedFont()
        {
            foreach (Font loaded in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (loaded.name == "IBMPlexSansSC-Medium" && loaded.dynamic)
                    return loaded;
            }
            return null;
        }

        internal static Font InterfaceFont(out bool ownsFont)
        {
            Font loaded = LoadedFont();
            ownsFont = loaded == null;
            if (!ownsFont) return loaded;
            return Font.CreateDynamicFontFromOSFont(new[] { "IBM Plex Sans SC", "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "Arial" }, 18);
        }

        internal static void FindSprites()
        {
            if (Time.realtimeSinceStartup < nextLookup) return;
            Sprite panel;
            if (sprites.TryGetValue("t_ui_back", out panel) && panel != null && sprites.ContainsKey("t_ui_music_fav")) return;
            nextLookup = Time.realtimeSinceStartup + 3;
            foreach (Sprite sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                switch (sprite.name)
                {
                    case "t_ui_back": case "t_ui_back_bar": case "t_ui_todo":
                    case "t_ui_musiclist_play": case "t_ui_musiclist_activebar":
                    case "t_ui_music_fav": case "t_ui_music_fav_over": case "t_ui_music_fav_active":
                    case "t_ui_close": case "t_ui_close_active": case "t_ui_pulldown":
                    case "t_ui_generalbase_outline": case "t_ui_checkbox_checked":
                    case "t_ui_scrollbar": case "t_ui_letterbutton": case "t_ui_letterbutton_active":
                        sprites[sprite.name] = sprite; break;
                }
            }
        }

        internal static bool Action(Rect bounds, GUIContent content, string normal, string over, GUIStyle fallback, GUIStyle caption, bool sliced)
        {
            bool hovered = GUI.enabled && bounds.Contains(Event.current.mousePosition);
            Color old = GUI.color;
            if (!GUI.enabled) GUI.color = new Color(old.r, old.g, old.b, old.a * 0.55f);
            bool drawn = Draw(bounds, normal, sliced);
            if (drawn && hovered && over != normal) Draw(bounds, over, sliced);
            GUI.color = old;
            if (!drawn) return GUI.Button(bounds, content, fallback);
            if (caption != null) GUI.Label(bounds, content.text, caption);
            return GUI.Button(bounds, new GUIContent("", content.tooltip), GUIStyle.none);
        }

        // Sprite UVs stay on the game's atlas. Preserve the border on sliced controls.
        internal static bool Draw(Rect bounds, string name, bool sliced)
        {
            Sprite sprite;
            if (!sprites.TryGetValue(name, out sprite) || sprite == null || sprite.texture == null) return false;
            if (sprite.packed && sprite.packingRotation != SpritePackingRotation.None) return false;
            if (Event.current.type != EventType.Repaint) return true;
            Vector4 uv = DataUtility.GetOuterUV(sprite);
            Vector4 border = sprite.border;
            if (name == "t_ui_back" && border.y > 0 && sprite.rect.width > 0)
            {
                DrawBackdrop(bounds, sprite, uv);
                return true;
            }
            if (!sliced || border == Vector4.zero)
            {
                GUI.DrawTextureWithTexCoords(bounds, sprite.texture, Rect.MinMaxRect(uv.x, uv.y, uv.z, uv.w));
                return true;
            }
            Vector4 inner = DataUtility.GetInnerUV(sprite);
            float factor = Mathf.Min(1f / 1.2f, Mathf.Min(bounds.width / Mathf.Max(1, border.x + border.z), bounds.height / Mathf.Max(1, border.y + border.w)));
            Vector2 uvOrigin = GUIUtility.GUIToScreenPoint(bounds.min);
            Vector2 pixelsPerUnit = GUIUtility.GUIToScreenPoint(bounds.max) - uvOrigin;
            pixelsPerUnit.x /= bounds.width;
            pixelsPerUnit.y /= bounds.height;
            var start = bounds.min;
            float left = PixelEdge(start.x, border.x * factor, uvOrigin.x, pixelsPerUnit.x);
            float right = PixelEdge(start.x, bounds.width - border.z * factor, uvOrigin.x, pixelsPerUnit.x);
            float top = PixelEdge(start.y, border.w * factor, uvOrigin.y, pixelsPerUnit.y);
            float bottom = PixelEdge(start.y, bounds.height - border.y * factor, uvOrigin.y, pixelsPerUnit.y);
            bounds = Rect.MinMaxRect(
                PixelEdge(start.x, 0, uvOrigin.x, pixelsPerUnit.x), PixelEdge(start.y, 0, uvOrigin.y, pixelsPerUnit.y),
                PixelEdge(start.x, bounds.width, uvOrigin.x, pixelsPerUnit.x), PixelEdge(start.y, bounds.height, uvOrigin.y, pixelsPerUnit.y));
            for (int y = 0; y < 3; y++)
            {
                float y0 = y == 0 ? bounds.y : y == 1 ? top : bottom;
                float y1 = y == 0 ? top : y == 1 ? bottom : bounds.yMax;
                float v0 = y == 0 ? inner.w : y == 1 ? inner.y : uv.y;
                float v1 = y == 0 ? uv.w : y == 1 ? inner.w : inner.y;
                for (int x = 0; x < 3; x++)
                {
                    float x0 = x == 0 ? bounds.x : x == 1 ? left : right;
                    float x1 = x == 0 ? left : x == 1 ? right : bounds.xMax;
                    if (x1 <= x0 || y1 <= y0) continue;
                    float u0 = x == 0 ? uv.x : x == 1 ? inner.x : inner.z;
                    float u1 = x == 0 ? inner.x : x == 1 ? inner.z : uv.z;
                    GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(x0, y0, x1, y1), sprite.texture, Rect.MinMaxRect(u0, v0, u1, v1));
                }
            }
            return true;
        }

        // The game's playlist uses a Tiled Image for this panel. The top and
        // middle are uniform; only the bottom band contains a repeating dot pattern.
        static void DrawBackdrop(Rect bounds, Sprite sprite, Vector4 uv)
        {
            Vector4 inner = DataUtility.GetInnerUV(sprite);
            float band = Mathf.Min(bounds.height, sprite.border.y / 1.2f);
            Vector2 screen = GUIUtility.GUIToScreenPoint(bounds.min);
            Vector2 span = GUIUtility.GUIToScreenPoint(bounds.max) - screen;
            float sx = span.x / bounds.width, sy = span.y / bounds.height;
            float left = PixelEdge(bounds.x, 0, screen.x, sx);
            float right = PixelEdge(bounds.x, bounds.width, screen.x, sx);
            float top = PixelEdge(bounds.y, 0, screen.y, sy);
            float bottom = PixelEdge(bounds.y, bounds.height, screen.y, sy);
            float startY = PixelEdge(bounds.y, bounds.height - band, screen.y, sy);
            var tint = GUI.color;
            try
            {
                GUI.color = new Color(tint.r, tint.g, tint.b, tint.a * .76f);
                GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(left, top, right, startY),
                    sprite.texture, Rect.MinMaxRect(uv.x, inner.y, uv.z, uv.w));
                float tileWidth = sprite.rect.width / 1.2f;
                for (float x = bounds.x; x < bounds.xMax; x += tileWidth)
                {
                    float w = Mathf.Min(tileWidth, bounds.xMax - x);
                    float x0 = PixelEdge(bounds.x, x - bounds.x, screen.x, sx);
                    float x1 = PixelEdge(bounds.x, x + w - bounds.x, screen.x, sx);
                    GUI.DrawTextureWithTexCoords(Rect.MinMaxRect(x0, startY, x1, bottom), sprite.texture,
                        Rect.MinMaxRect(uv.x, uv.y, Mathf.Lerp(uv.x, uv.z, w / tileWidth), inner.y));
                }
            }
            finally { GUI.color = tint; }
        }

        static float PixelEdge(float start, float distance, float screenStart, float scale)
        {
            if (Mathf.Abs(scale) < .0001f) return start + distance;
            return start + (Mathf.Round(screenStart + distance * scale) - screenStart) / scale;
        }

        internal static Texture2D Surface(Color fill, bool rounded)
        {
            int size = rounded ? 24 : 1;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Color color = fill;
                if (rounded)
                {
                    float dx = Mathf.Max(0, Mathf.Abs(x - 11.5f) - 5.5f);
                    float dy = Mathf.Max(0, Mathf.Abs(y - 11.5f) - 5.5f);
                    color.a *= Mathf.Clamp01(6.3f - Mathf.Sqrt(dx * dx + dy * dy));
                }
                texture.SetPixel(x, y, color);
            }
            texture.Apply(); texture.filterMode = FilterMode.Bilinear;
            return texture;
        }
    }
}
