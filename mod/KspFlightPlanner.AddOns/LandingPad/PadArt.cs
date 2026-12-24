using System.IO;
using UnityEngine;

namespace KspFlightPlanner.LandingPad
{
    /// <summary>The pad's art, read once from GameData/KspFlightPlanner/LandingPad/PluginData (tools/landing-pad-art.py makes it) and shared by every pad.</summary>
    internal static class PadArt
    {
        private static string Folder => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KspFlightPlanner/LandingPad/PluginData");

        private static PadPaint _painter;
        private static Material _steel, _ramp;
        private static Texture2D _green, _red;

        internal static int Size { get; private set; } = 2048;

        internal static PadPaint Painter
        {
            get
            {
                if (_painter != null) return _painter;
                Texture2D deck = Load("deck.png", false), sheet = Load("letters.png", false);
                Size = deck.width;
                _painter = new PadPaint(deck.GetPixels32(), deck.width, sheet.GetPixels32(), sheet.width, File.ReadAllLines(Path.Combine(Folder, "letters.txt")));
                Object.Destroy(deck);
                Object.Destroy(sheet);
                return _painter;
            }
        }

        internal static Material Steel => _steel != null ? _steel : _steel = Plain("steel.png");
        internal static Material Ramp => _ramp != null ? _ramp : _ramp = Plain("ramp.png");
        internal static Texture2D Green => _green != null ? _green : _green = Flat(new Color(0.35f, 1f, 0.6f));
        internal static Texture2D Red => _red != null ? _red : _red = Flat(new Color(1f, 0.25f, 0.2f));

        private static Material Plain(string file) => new Material(Shader.Find("KSP/Diffuse")) { mainTexture = Load(file, true) };

        private static Texture2D Load(string file, bool mips)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mips) { wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            t.LoadImage(File.ReadAllBytes(Path.Combine(Folder, file)));
            return t;
        }

        private static Texture2D Flat(Color colour)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            t.SetPixels(new[] { colour, colour, colour, colour });
            t.Apply();
            return t;
        }
    }
}
