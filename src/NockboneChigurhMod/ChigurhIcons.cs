using System;
using UnityEngine;

namespace NockboneChigurhMod;

public static class ChigurhIcons
{
    public static Texture2D CreateShotgunIcon()
    {
        const int w = 256, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(0, 0, 0, 0);

        Color wood = new Color(0.42f, 0.23f, 0.12f, 1f);
        Color woodHi = new Color(0.54f, 0.31f, 0.17f, 1f);
        Color steel = new Color(0.20f, 0.22f, 0.25f, 1f);
        Color steelHi = new Color(0.36f, 0.39f, 0.44f, 1f);
        Color supp = new Color(0.11f, 0.12f, 0.13f, 1f);
        Color suppHi = new Color(0.23f, 0.24f, 0.26f, 1f);
        Color outline = new Color(0.03f, 0.03f, 0.04f, 0.9f);

        // Buttstock (slanted walnut)
        FillQuad(px, w, h, 10, 44, 62, 60, 66, 74, 10, 68, wood);
        FillQuad(px, w, h, 10, 64, 62, 70, 64, 74, 10, 68, woodHi);
        // Grip wrist
        FillRect(px, w, h, 56, 56, 76, 72, wood);
        // Receiver (blued steel)
        FillRect(px, w, h, 72, 60, 118, 76, steel);
        FillRect(px, w, h, 74, 72, 116, 76, steelHi);
        // Silver bolt/ejection port
        FillRect(px, w, h, 88, 66, 106, 72, new Color(0.58f, 0.60f, 0.63f, 1f));
        // Trigger guard
        FillRect(px, w, h, 72, 51, 88, 60, outline);
        FillRect(px, w, h, 75, 54, 85, 59, new Color(0, 0, 0, 0));
        // Wooden forend (Remington 11-87 smooth forend)
        FillRect(px, w, h, 118, 59, 162, 71, wood);
        FillRect(px, w, h, 120, 67, 160, 70, woodHi);
        // Barrel & tube
        FillRect(px, w, h, 118, 70, 188, 76, steel);
        FillRect(px, w, h, 118, 74, 188, 76, steelHi);
        FillRect(px, w, h, 162, 64, 180, 70, steel);
        // Iconic oversized matte-black cylindrical suppressor
        FillRect(px, w, h, 186, 65, 246, 81, supp);
        FillRect(px, w, h, 188, 76, 244, 80, suppHi);
        // Suppressor collar & endcap rings
        FillRect(px, w, h, 184, 67, 190, 79, steelHi);
        FillRect(px, w, h, 242, 66, 247, 80, steelHi);

        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    public static Texture2D CreateCaptiveBoltIcon()
    {
        const int w = 256, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(0, 0, 0, 0);

        Color tank = new Color(0.28f, 0.37f, 0.26f, 1f);
        Color tankHi = new Color(0.42f, 0.52f, 0.38f, 1f);
        Color tankDark = new Color(0.18f, 0.25f, 0.17f, 1f);
        Color brass = new Color(0.78f, 0.62f, 0.24f, 1f);
        Color red = new Color(0.72f, 0.18f, 0.15f, 1f);
        Color hose = new Color(0.10f, 0.10f, 0.11f, 1f);
        Color steel = new Color(0.48f, 0.51f, 0.55f, 1f);
        Color steelHi = new Color(0.72f, 0.75f, 0.80f, 1f);
        Color darkSteel = new Color(0.18f, 0.20f, 0.22f, 1f);

        // Compressed air cylinder (left side, unmistakable green steel tank!)
        FillRect(px, w, h, 28, 16, 76, 86, tank);
        FillRect(px, w, h, 34, 18, 46, 84, tankHi);
        FillRect(px, w, h, 64, 18, 76, 84, tankDark);
        // Rounded tank dome
        FillCircle(px, w, h, 52, 86, 24, tank);
        FillCircle(px, w, h, 46, 88, 12, tankHi);
        // White industrial stencil band
        FillRect(px, w, h, 28, 56, 76, 62, new Color(0.85f, 0.85f, 0.80f, 0.85f));
        // Brass neck & valve + red wheel + white gauge
        FillRect(px, w, h, 46, 106, 58, 118, brass);
        FillRect(px, w, h, 38, 116, 66, 122, red);
        FillCircle(px, w, h, 66, 108, 8, brass);
        FillCircle(px, w, h, 66, 108, 5, new Color(0.95f, 0.95f, 0.92f, 1f));

        // Flexible black air hose curving from tank valve to stunner rear
        Vector2 p0 = new Vector2(58, 106);
        Vector2 p1 = new Vector2(96, 102);
        Vector2 p2 = new Vector2(102, 26);
        Vector2 p3 = new Vector2(142, 62);
        for (int s = 0; s <= 120; s++)
        {
            float t = s / 120f;
            float u = 1f - t;
            Vector2 pt = u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
            FillCircle(px, w, h, (int)pt.x, (int)pt.y, 4, hose);
        }

        // Brass fitting at stunner rear
        FillRect(px, w, h, 138, 57, 150, 67, brass);
        // Brushed steel captive bolt stunner cylinder
        FillRect(px, w, h, 148, 50, 224, 74, steel);
        FillRect(px, w, h, 150, 67, 222, 72, steelHi);
        FillRect(px, w, h, 148, 50, 224, 55, darkSteel);
        // Grip handle / trigger lever underneath
        FillQuad(px, w, h, 162, 50, 182, 50, 174, 24, 154, 24, darkSteel);
        // Muzzle collar & protruding captive steel bolt rod
        FillRect(px, w, h, 222, 52, 232, 72, darkSteel);
        FillRect(px, w, h, 232, 59, 248, 65, steelHi);

        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    public static Texture2D CreateHeadsetIcon()
    {
        const int w = 256, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(0, 0, 0, 0);

        Color band = new Color(0.14f, 0.14f, 0.15f, 1f);
        Color bandHi = new Color(0.24f, 0.24f, 0.26f, 1f);
        Color steel = new Color(0.66f, 0.69f, 0.74f, 1f);
        Color olive = new Color(0.27f, 0.34f, 0.22f, 1f);
        Color oliveHi = new Color(0.39f, 0.47f, 0.32f, 1f);
        Color oliveDark = new Color(0.17f, 0.22f, 0.14f, 1f);
        Color cushion = new Color(0.09f, 0.09f, 0.10f, 1f);
        Color led = new Color(0.22f, 0.96f, 0.40f, 1f);

        // Curved top padded headband arch
        for (int a = -72; a <= 72; a++)
        {
            float rad = a * Mathf.Deg2Rad;
            int cx = 128 + (int)(MathF.Sin(rad) * 52f);
            int cy = 62 + (int)(MathF.Cos(rad) * 48f);
            FillCircle(px, w, h, cx, cy, 7, band);
            FillCircle(px, w, h, cx, cy + 2, 4, bandHi);
        }

        // Steel adjustment wire sliders on both sides
        FillRect(px, w, h, 74, 52, 81, 80, steel);
        FillRect(px, w, h, 175, 52, 182, 80, steel);

        // Left & right olive ComTac earcups + inner black gel cushions
        FillCircle(px, w, h, 80, 44, 21, olive);
        FillCircle(px, w, h, 75, 48, 12, oliveHi);
        FillRect(px, w, h, 88, 25, 99, 63, cushion);

        FillCircle(px, w, h, 176, 44, 21, olive);
        FillCircle(px, w, h, 181, 48, 12, oliveHi);
        FillRect(px, w, h, 157, 25, 168, 63, cushion);
        // Right earcup battery cap & bright green active LED
        FillRect(px, w, h, 172, 34, 188, 52, oliveDark);
        FillCircle(px, w, h, 184, 54, 3, led);

        // Flexible black boom mic curving from left earcup toward center-bottom
        Vector2 p0 = new Vector2(78, 30);
        Vector2 p1 = new Vector2(88, 16);
        Vector2 p2 = new Vector2(108, 14);
        Vector2 p3 = new Vector2(124, 22);
        for (int s = 0; s <= 60; s++)
        {
            float t = s / 60f;
            float u = 1f - t;
            Vector2 pt = u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
            FillCircle(px, w, h, (int)pt.x, (int)pt.y, 3, band);
        }
        FillCircle(px, w, h, 127, 23, 6, cushion);

        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    public static Texture2D CreateGlassesIcon()
    {
        const int w = 256, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(0, 0, 0, 0);

        Color frame = new Color(0.10f, 0.11f, 0.13f, 1f);
        Color frameHi = new Color(0.24f, 0.26f, 0.29f, 1f);
        Color amber = new Color(0.92f, 0.58f, 0.08f, 0.96f);
        Color amberBright = new Color(1.00f, 0.80f, 0.26f, 1f);
        Color glare = new Color(1.00f, 0.95f, 0.72f, 0.92f);
        Color nose = new Color(0.14f, 0.14f, 0.15f, 1f);

        // Swept side temple arms (back perspective)
        FillQuad(px, w, h, 26, 76, 52, 86, 52, 94, 24, 84, frame);
        FillQuad(px, w, h, 230, 76, 204, 86, 204, 94, 232, 84, frame);

        // Sleek contoured upper ballistic brow frame
        FillQuad(px, w, h, 40, 76, 128, 84, 128, 95, 42, 87, frame);
        FillQuad(px, w, h, 216, 76, 128, 84, 128, 95, 214, 87, frame);
        FillRect(px, w, h, 50, 86, 206, 90, frameHi);

        // Left & Right wrap-around amber high-contrast ballistic lenses
        FillQuad(px, w, h, 46, 46, 114, 48, 120, 82, 44, 79, amber);
        FillQuad(px, w, h, 142, 48, 210, 46, 212, 79, 136, 82, amber);
        // Brighter inner center tint
        FillQuad(px, w, h, 54, 52, 108, 54, 112, 76, 52, 74, amberBright);
        FillQuad(px, w, h, 148, 54, 202, 52, 204, 74, 144, 76, amberBright);

        // Crisp diagonal specular lens glint streaks
        FillQuad(px, w, h, 62, 54, 72, 54, 86, 76, 76, 76, glare);
        FillQuad(px, w, h, 162, 54, 172, 54, 186, 76, 176, 76, glare);

        // Center bridge & rubber nose pads
        FillRect(px, w, h, 116, 66, 140, 84, amber);
        FillQuad(px, w, h, 117, 50, 125, 50, 128, 72, 120, 72, nose);
        FillQuad(px, w, h, 131, 50, 139, 50, 136, 72, 128, 72, nose);
        FillRect(px, w, h, 121, 68, 135, 76, nose);

        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    public static Texture2D CreateSplintIcon()
    {
        const int w = 256, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(0, 0, 0, 0);

        Color orange = new Color(0.92f, 0.42f, 0.08f, 1f);
        Color orangeHi = new Color(1.00f, 0.58f, 0.18f, 1f);
        Color slate = new Color(0.18f, 0.21f, 0.25f, 1f);
        Color strap = new Color(0.12f, 0.13f, 0.15f, 1f);
        Color buckle = new Color(0.72f, 0.75f, 0.78f, 1f);
        Color cross = new Color(0.96f, 0.97f, 0.98f, 1f);

        // Main rolled/curved SAM tactical aluminum-foam splint body (angled slightly)
        FillQuad(px, w, h, 38, 36, 218, 46, 214, 92, 34, 82, slate);
        FillQuad(px, w, h, 42, 42, 212, 51, 209, 86, 39, 77, orange);
        FillQuad(px, w, h, 46, 68, 208, 76, 207, 84, 45, 76, orangeHi);

        // Rolled edge bevel
        FillCircle(px, w, h, 39, 59, 20, slate);
        FillCircle(px, w, h, 39, 59, 14, orange);
        FillCircle(px, w, h, 39, 59, 6, slate);

        // Two dark Velcro tactical fixation straps + metallic buckles
        FillQuad(px, w, h, 78, 34, 98, 35, 95, 90, 75, 89, strap);
        FillQuad(px, w, h, 166, 39, 186, 40, 183, 95, 163, 94, strap);
        FillRect(px, w, h, 80, 56, 94, 70, buckle);
        FillRect(px, w, h, 168, 61, 182, 75, buckle);

        // Crisp white medical cross emblem in the center
        FillRect(px, w, h, 124, 52, 138, 78, cross);
        FillRect(px, w, h, 118, 58, 144, 72, cross);

        tex.SetPixels(px);
        tex.Apply();
        UnityEngine.Object.DontDestroyOnLoad(tex);
        return tex;
    }

    private static void FillRect(Color[] px, int w, int h, int x0, int y0, int x1, int y1, Color c)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(h, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++)
                px[y * w + x] = c;
    }

    private static void FillCircle(Color[] px, int w, int h, int cx, int cy, int r, Color c)
    {
        int r2 = r * r;
        for (int y = Math.Max(0, cy - r); y <= Math.Min(h - 1, cy + r); y++)
            for (int x = Math.Max(0, cx - r); x <= Math.Min(w - 1, cx + r); x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r2)
                    px[y * w + x] = c;
    }

    private static void FillQuad(Color[] px, int w, int h, float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, Color c)
    {
        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(MathF.Min(x0, x1), MathF.Min(x2, x3))));
        int maxX = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(MathF.Max(x0, x1), MathF.Max(x2, x3))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3))));
        int maxY = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3))));
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
                if (PointInTri(x, y, x0, y0, x1, y1, x2, y2) || PointInTri(x, y, x0, y0, x2, y2, x3, y3))
                    px[y * w + x] = c;
    }

    private static bool PointInTri(float px, float py, float ax, float ay, float bx, float by, float cx, float cy)
    {
        float d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by);
        float d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy);
        float d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
        bool neg = (d1 < 0) || (d2 < 0) || (d3 < 0);
        bool pos = (d1 > 0) || (d2 > 0) || (d3 > 0);
        return !(neg && pos);
    }
}
