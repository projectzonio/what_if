using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>Text size and alignment of one HUD text class. Size is the glyph height in pixels at 720p before the HUD scale.</summary>
    public sealed class HudTextStyle
    {
        public readonly float Size;
        public readonly bool Center;
        public HudTextStyle(float size, bool center) { Size = size; Center = center; }
    }

    /// <summary>
    /// Built-in 5x7 pixel font (RG-033). IMGUI text allocated about 75 B per label per frame and every OnGUI callback about 390 B per frame in the release Mono player (measured, see
    /// benchmarks/game-unity/hud/README.md), so the HUD draws everything (text and rectangles) as textured quads from a small atlas built once at start-up: one
    /// one textured quad per character emitted with GL immediate mode (HudController), no string formatting, no allocation. Upper case only (lower case is mapped), unknown characters show '?'.
    /// </summary>
    public static class HudFont
    {
        public const string Chars = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ.-/><:()+,%?|_";
        const int CellW = 6, CellH = 8, Cols = 16, Rows = 4;   // 5x7 glyph in a 6x8 cell (1 px gap right, 1 px gap below)

        // 7 rows of 5 columns per glyph, in the order of Chars
        static readonly string[] Glyphs =
        {
            ".....|.....|.....|.....|.....|.....|.....",   // space
            ".###.|#...#|#..##|#.#.#|##..#|#...#|.###.",   // 0
            "..#..|.##..|..#..|..#..|..#..|..#..|.###.",   // 1
            ".###.|#...#|....#|...#.|..#..|.#...|#####",   // 2
            ".###.|#...#|....#|..##.|....#|#...#|.###.",   // 3
            "...#.|..##.|.#.#.|#..#.|#####|...#.|...#.",   // 4
            "#####|#....|####.|....#|....#|#...#|.###.",   // 5
            "..##.|.#...|#....|####.|#...#|#...#|.###.",   // 6
            "#####|....#|...#.|..#..|.#...|.#...|.#...",   // 7
            ".###.|#...#|#...#|.###.|#...#|#...#|.###.",   // 8
            ".###.|#...#|#...#|.####|....#|...#.|.##..",   // 9
            ".###.|#...#|#...#|#####|#...#|#...#|#...#",   // A
            "####.|#...#|#...#|####.|#...#|#...#|####.",   // B
            ".###.|#...#|#....|#....|#....|#...#|.###.",   // C
            "####.|#...#|#...#|#...#|#...#|#...#|####.",   // D
            "#####|#....|#....|####.|#....|#....|#####",   // E
            "#####|#....|#....|####.|#....|#....|#....",   // F
            ".###.|#...#|#....|#.###|#...#|#...#|.###.",   // G
            "#...#|#...#|#...#|#####|#...#|#...#|#...#",   // H
            ".###.|..#..|..#..|..#..|..#..|..#..|.###.",   // I
            "..###|...#.|...#.|...#.|...#.|#..#.|.##..",   // J
            "#...#|#..#.|#.#..|##...|#.#..|#..#.|#...#",   // K
            "#....|#....|#....|#....|#....|#....|#####",   // L
            "#...#|##.##|#.#.#|#.#.#|#...#|#...#|#...#",   // M
            "#...#|##..#|#.#.#|#..##|#...#|#...#|#...#",   // N
            ".###.|#...#|#...#|#...#|#...#|#...#|.###.",   // O
            "####.|#...#|#...#|####.|#....|#....|#....",   // P
            ".###.|#...#|#...#|#...#|#.#.#|#..#.|.##.#",   // Q
            "####.|#...#|#...#|####.|#.#..|#..#.|#...#",   // R
            ".####|#....|#....|.###.|....#|....#|####.",   // S
            "#####|..#..|..#..|..#..|..#..|..#..|..#..",   // T
            "#...#|#...#|#...#|#...#|#...#|#...#|.###.",   // U
            "#...#|#...#|#...#|#...#|#...#|.#.#.|..#..",   // V
            "#...#|#...#|#...#|#.#.#|#.#.#|##.##|#...#",   // W
            "#...#|#...#|.#.#.|..#..|.#.#.|#...#|#...#",   // X
            "#...#|#...#|.#.#.|..#..|..#..|..#..|..#..",   // Y
            "#####|....#|...#.|..#..|.#...|#....|#####",   // Z
            ".....|.....|.....|.....|.....|.##..|.##..",   // .
            ".....|.....|.....|#####|.....|.....|.....",   // -
            "....#|....#|...#.|..#..|.#...|#....|#....",   // /
            "#....|.#...|..#..|...#.|..#..|.#...|#....",   // >
            "....#|...#.|..#..|.#...|..#..|...#.|....#",   // <
            ".....|.##..|.##..|.....|.##..|.##..|.....",   // :
            "...#.|..#..|.#...|.#...|.#...|..#..|...#.",   // (
            ".#...|..#..|...#.|...#.|...#.|..#..|.#...",   // )
            ".....|..#..|..#..|#####|..#..|..#..|.....",   // +
            ".....|.....|.....|.....|.##..|..#..|.#...",   // ,
            "##..#|##..#|...#.|..#..|.#...|#..##|#..##",   // %
            ".###.|#...#|....#|...#.|..#..|.....|..#..",   // ?
            "..#..|..#..|..#..|..#..|..#..|..#..|..#..",   // |
            ".....|.....|.....|.....|.....|.....|#####",   // _
        };

        static Texture2D _atlas;
        static readonly Rect[] _uv = new Rect[Chars.Length];
        static readonly int[] _index = new int[128];

        public static bool Ready => _atlas != null;

        /// <summary>Builds the atlas (call once at HUD creation). Allocates; never call it in a frame.</summary>
        public static void Build()
        {
            if (_atlas != null) return;
            int w = Cols * CellW, h = Rows * CellH;
            var pixels = new Color32[w * h];
            for (int g = 0; g < Glyphs.Length; g++)
            {
                int cx = (g % Cols) * CellW, cy = (g / Cols) * CellH;
                string[] rows = Glyphs[g].Split('|');
                for (int r = 0; r < 7; r++)
                    for (int c = 0; c < 5; c++)
                        if (rows[r][c] == '#') pixels[(h - 1 - (cy + r)) * w + (cx + c)] = new Color32(255, 255, 255, 255);
                _uv[g] = new Rect((float)cx / w, (float)(h - cy - CellH) / h, (float)CellW / w, (float)CellH / h);
            }
            { int cx = (Glyphs.Length % Cols) * CellW, cy = (Glyphs.Length / Cols) * CellH;   // solid cell for rectangles
              for (int r = 0; r < CellH; r++) for (int c = 0; c < CellW; c++) pixels[(h - 1 - (cy + r)) * w + (cx + c)] = new Color32(255, 255, 255, 255);
              _solid = new Rect((cx + 1f) / w, (h - cy - CellH + 1f) / h, (CellW - 2f) / w, (CellH - 2f) / h); _solidMid = new Vector2(_solid.center.x, _solid.center.y); }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "HudFont" };
            t.SetPixels32(pixels);
            t.Apply(false, true);
            _atlas = t;
            for (int i = 0; i < _index.Length; i++) _index[i] = Chars.IndexOf('?');
            for (int i = 0; i < Chars.Length; i++) _index[Chars[i]] = i;
            for (char c = 'a'; c <= 'z'; c++) _index[c] = _index[char.ToUpperInvariant(c)];
        }

        /// <summary>Advance of one character for a glyph height of <paramref name="height"/> px.</summary>
        public static float Advance(float height) { return height * CellW / CellH; }

        public static float Width(string text, float height) { return text.Length * Advance(height); }

        public static Texture2D Atlas => _atlas;
        static Rect _solid;
        static Vector2 _solidMid;

        /// <summary>One axis-aligned quad, y down (call between GL.Begin(GL.QUADS) and GL.End).</summary>
        public static void Quad(float x0, float y0, float x1, float y1, Rect uv, Color c)
        {
            GL.Color(c);
            GL.TexCoord2(uv.xMin, uv.yMax); GL.Vertex3(x0, y0, 0f);
            GL.TexCoord2(uv.xMax, uv.yMax); GL.Vertex3(x1, y0, 0f);
            GL.TexCoord2(uv.xMax, uv.yMin); GL.Vertex3(x1, y1, 0f);
            GL.TexCoord2(uv.xMin, uv.yMin); GL.Vertex3(x0, y1, 0f);
        }

        public static void Fill(float x, float y, float w, float h, Color c) { Quad(x, y, x + w, y + h, _solid, c); }

        /// <summary>A rotated solid bar: from r0 to r1 along the direction <paramref name="angleDeg"/> (clockwise on screen, 0 = right) around (cx, cy), thickness th.</summary>
        public static void Bar(float cx, float cy, float angleDeg, float r0, float r1, float th, Color c)
        {
            float a = angleDeg * Mathf.Deg2Rad, dx = Mathf.Cos(a), dy = Mathf.Sin(a), nx = -dy * th * 0.5f, ny = dx * th * 0.5f;
            float ax = cx + dx * r0, ay = cy + dy * r0, bx = cx + dx * r1, by = cy + dy * r1;
            GL.Color(c);
            float u = _solidMid.x, v = _solidMid.y;
            GL.TexCoord2(u, v); GL.Vertex3(ax + nx, ay + ny, 0f);
            GL.TexCoord2(u, v); GL.Vertex3(bx + nx, by + ny, 0f);
            GL.TexCoord2(u, v); GL.Vertex3(bx - nx, by - ny, 0f);
            GL.TexCoord2(u, v); GL.Vertex3(ax - nx, ay - ny, 0f);
        }

        /// <summary>Draws one line of text. x/y is the left (or, when centred, the middle) of the top edge. Counts the glyphs in <paramref name="drawn"/>.</summary>
        public static void Draw(string text, float x, float y, float height, bool center, Color color, ref int drawn)
        {
            if (_atlas == null || string.IsNullOrEmpty(text)) return;
            float adv = Advance(height);
            if (center) x -= text.Length * adv * 0.5f;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch != ' ')
                {
                    int k = ch < 128 ? _index[ch] : _index['?'];
                    Quad(x, y, x + adv, y + height, _uv[k], color);
                    drawn++;
                }
                x += adv;
            }
        }
    }
}
