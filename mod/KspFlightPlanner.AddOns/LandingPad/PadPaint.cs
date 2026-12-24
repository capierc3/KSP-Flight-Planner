using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>
    /// Paints a pad's name and number onto the deck texture, north up. The deck's alpha says how much paint is left at each
    /// spot, so the letters wear with the rest. The art comes from tools/landing-pad-art.py. Rows run bottom to top, as Unity's do.
    /// </summary>
    internal sealed class PadPaint
    {
        private struct Glyph { internal int X, Y, W, H, Left, Top; internal float Advance; }

        private static readonly Color32 White = new Color32(226, 226, 220, 255), Yellow = new Color32(236, 178, 28, 255);

        private readonly Color32[] _deck, _sheet;
        private readonly int _size, _sheetSize;
        private readonly int _capTop, _capBottom;
        private readonly Dictionary<char, Glyph> _glyphs = new Dictionary<char, Glyph>();

        internal PadPaint(Color32[] deck, int size, Color32[] sheet, int sheetSize, string[] table)
        {
            _deck = deck;
            _size = size;
            _sheet = sheet;
            _sheetSize = sheetSize;
            var head = table[0].Split(' ');
            _capTop = int.Parse(head[0], CultureInfo.InvariantCulture);
            _capBottom = int.Parse(head[1], CultureInfo.InvariantCulture);
            for (var i = 1; i < table.Length; i++)
            {
                var v = table[i].Split(' ');
                if (v.Length < 8) continue;
                int N(int k) => int.Parse(v[k], CultureInfo.InvariantCulture);
                _glyphs[(char)N(0)] = new Glyph { X = N(1), Y = N(2), W = N(3), H = N(4), Left = N(5), Top = N(6), Advance = N(7) };
            }
        }

        internal Color32[] Paint(string name, int number, bool fuel)
        {
            var o = (Color32[])_deck.Clone();
            var n = number.ToString(CultureInfo.InvariantCulture);
            Write(o, n, -2.05f, 1.95f, 1.33f, 0.8f, 2.1f, 0, White);
            Write(o, n, 2.05f, -1.95f, 1.33f, 0.8f, 2.1f, 0, White);
            Write(o, (name ?? "").ToUpperInvariant(), -3.9f, 3.9f, 0.40f, 0.28f, 4.2f, 45, White);
            if (fuel) Write(o, "FUEL", 3.9f, 3.9f, 0.40f, 0.28f, 4.2f, -45, Yellow);
            for (var i = 0; i < o.Length; i++) o[i].a = 255;
            return o;
        }

        private float Advance(char ch) => _glyphs.TryGetValue(ch, out var g) ? g.Advance : (_capBottom - _capTop) * 0.35f;

        private float Width(string s)
        {
            var w = 0f;
            foreach (var ch in s) w += Advance(ch);
            return w;
        }

        /// <summary>
        /// Text centred at x east, y north (m), capitals <paramref name="cap"/> m tall, turned counterclockwise. Too wide for
        /// <paramref name="room"/>, it shrinks to <paramref name="least"/>; still too wide, it's cut short.
        /// </summary>
        private void Write(Color32[] o, string text, float x, float y, float cap, float least, float room, float turnDeg, Color32 colour)
        {
            if (string.IsNullOrEmpty(text)) return;
            float capPx = _capBottom - _capTop, scale = cap / capPx; // m per sheet pixel
            if (Width(text) * scale > room) scale = Math.Max(room / Width(text), least / capPx);
            if (Width(text) * scale > room)
            {
                while (text.Length > 1 && Width(text + "...") * scale > room) text = text.Substring(0, text.Length - 1).TrimEnd();
                text += "...";
            }
            var width = Width(text);
            var starts = new float[text.Length];
            for (var i = 1; i < text.Length; i++) starts[i] = starts[i - 1] + Advance(text[i - 1]);

            double turn = turnDeg * Math.PI / 180;
            float cos = (float)Math.Cos(turn), sin = (float)Math.Sin(turn), px = _size / (2 * PadGround.Radius);
            float halfW = width * scale / 2 + 0.1f, halfH = capPx * scale;
            var reach = (float)Math.Sqrt(halfW * halfW + halfH * halfH);
            int x0 = Pixel(x - reach, px), x1 = Pixel(x + reach, px), y0 = Pixel(y - reach, px), y1 = Pixel(y + reach, px);
            for (var row = y0; row <= y1; row++)
                for (var col = x0; col <= x1; col++)
                {
                    float cover = 0;
                    for (var sub = 0; sub < 4; sub++)
                    {
                        float dx = (col + 0.25f + 0.5f * (sub & 1)) / px - PadGround.Radius - x, dy = (row + 0.25f + 0.5f * (sub >> 1)) / px - PadGround.Radius - y;
                        cover += Ink(text, starts, (dx * cos + dy * sin) / scale + width / 2, (_capTop + _capBottom) / 2f - (dy * cos - dx * sin) / scale);
                    }
                    if (cover <= 0) continue;
                    var at = row * _size + col;
                    var under = o[at];
                    // Paint worn thin shows the deck through it, darkened as the deck is there.
                    float left = 0.45f + 0.55f * under.a / 255f, k = cover / 4 * Math.Min(1, left * 1.05f), dim = Math.Min(1, left * 1.1f);
                    o[at] = new Color32(Mix(under.r, colour.r * dim, k), Mix(under.g, colour.g * dim, k), Mix(under.b, colour.b * dim, k), under.a);
                }
        }

        private int Pixel(float metres, float px) => Math.Max(0, Math.Min(_size - 1, (int)((metres + PadGround.Radius) * px)));

        private static byte Mix(byte from, float to, float k) => (byte)Math.Max(0, Math.Min(255, from + (to - from) * k));

        /// <summary>The letters' cover (0–1) at a point in the line's own sheet pixels: x from its start, y down from the em's top.</summary>
        private float Ink(string text, float[] starts, float x, float y)
        {
            for (var i = 0; i < text.Length; i++)
            {
                if (!_glyphs.TryGetValue(text[i], out var g)) continue;
                float gx = x - starts[i] - g.Left, gy = y - g.Top;
                if (gx < 0 || gy < 0 || gx > g.W - 1 || gy > g.H - 1) continue;
                int ix = (int)gx, iy = (int)gy;
                float fx = gx - ix, fy = gy - iy;
                return (At(g, ix, iy) * (1 - fx) + At(g, ix + 1, iy) * fx) * (1 - fy) + (At(g, ix, iy + 1) * (1 - fx) + At(g, ix + 1, iy + 1) * fx) * fy;
            }
            return 0;
        }

        private float At(Glyph g, int x, int y) => _sheet[(_sheetSize - 1 - (g.Y + Math.Min(y, g.H - 1))) * _sheetSize + g.X + Math.Min(x, g.W - 1)].a / 255f;
    }
}
