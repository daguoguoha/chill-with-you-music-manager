// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;

namespace ChillQQMusicPlaylist
{
    internal static class GameTheme
    {
        static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        static float nextLookup;

        internal static void FindSprites()
        {
            if (Time.realtimeSinceStartup < nextLookup) return;
            Sprite panel, row, play;
            if (sprites.TryGetValue("t_ui_back", out panel) && panel != null &&
                sprites.TryGetValue("t_ui_todo", out row) && row != null &&
                sprites.TryGetValue("t_ui_musiclist_play", out play) && play != null) return;
            nextLookup = Time.realtimeSinceStartup + 3;
            foreach (Sprite sprite in Resources.FindObjectsOfTypeAll<Sprite>())
            {
                switch (sprite.name)
                {
                    case "t_ui_back": case "t_ui_back_bar": case "t_ui_todo":
                    case "t_ui_musiclist_play": case "t_ui_pulldown": case "t_ui_generalbase_outline":
                    case "t_ui_close": case "t_ui_close_active": case "t_ui_letterbutton": case "t_ui_letterbutton_active": case "t_ui_scrollbar":
                        sprites[sprite.name] = sprite; break;
                }
            }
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
    }
}
