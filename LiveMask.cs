namespace GameHUD;

/// <summary>Finds out what in a picture can move, for pictures that came without a mask: the sky by its smoothness from the top down, fire by its colour, and how near everything is by its height.</summary>
public static class LiveMask
{
    const int W = 480;

    /// <summary>BGRA in; out: the mask as live.hlsl reads it, two pictures one above the other, and where the light comes from (0..1).</summary>
    public static (byte[] Data, int W, int H, float LightX, float LightY) Find(byte[] bgra, int w, int h)
    {
        int mw = W, mh = Math.Max(16, (int)Math.Round(W * (double)h / w));
        var (r, g, b) = (new float[mw * mh], new float[mw * mh], new float[mw * mh]);
        for (int y = 0; y < mh; y++)
            for (int x = 0; x < mw; x++)
            {
                // the middle value of a few looks: small things in the sky don't cut it up
                int x0 = x * w / mw, x1 = Math.Max(x0 + 1, (x + 1) * w / mw), y0 = y * h / mh, y1 = Math.Max(y0 + 1, (y + 1) * h / mh), n = 0;
                float sr = 0, sg = 0, sb = 0;
                for (int v = y0; v < y1; v += Math.Max(1, (y1 - y0) / 4))
                    for (int u = x0; u < x1; u += Math.Max(1, (x1 - x0) / 4)) { int i = (v * w + u) * 4; sb += bgra[i]; sg += bgra[i + 1]; sr += bgra[i + 2]; n++; }
                int o = y * mw + x;
                (r[o], g[o], b[o]) = (sr / n / 255, sg / n / 255, sb / n / 255);
            }
        var lum = new float[mw * mh];
        for (int i = 0; i < lum.Length; i++) lum[i] = 0.3f * r[i] + 0.59f * g[i] + 0.11f * b[i];
        var rough = new float[mw * mh];
        for (int y = 1; y < mh - 1; y++)
            for (int x = 1; x < mw - 1; x++)
            {
                int i = y * mw + x;
                rough[i] = Math.Abs(lum[i + 1] - lum[i - 1]) + Math.Abs(lum[i + mw] - lum[i - mw]);
            }
        rough = Blur(rough, mw, mh, 2);

        // Sky: spreads from the top edge over whatever is smooth and doesn't change all of a sudden.
        var sky = new float[mw * mh];
        var todo = new Queue<int>();
        void Try(int i, int from)
        {
            if (sky[i] > 0 || rough[i] > 0.075f || lum[i] < 0.035f) return;
            if (from >= 0 && Math.Abs(lum[i] - lum[from]) + Math.Abs(r[i] - r[from]) * 0.5f + Math.Abs(b[i] - b[from]) * 0.5f > 0.075f) return;
            sky[i] = 1;
            todo.Enqueue(i);
        }
        for (int x = 2; x < mw - 2; x++) Try(2 * mw + x, -1);
        while (todo.TryDequeue(out int i))
        {
            int x = i % mw, y = i / mw;
            if (x > 0) Try(i - 1, i);
            if (x < mw - 1) Try(i + 1, i);
            if (y > 0) Try(i - mw, i);
            if (y < mh * 0.72) Try(i + mw, i);
        }
        float share = sky.Sum() / sky.Length;
        if (share < 0.03f) Array.Clear(sky); // a room, or a face close up
        sky = Less(Blur(sky, mw, mh, 4), 0.55f); // stays off the edges

        // Fire: bright, warm, and full of change
        var fire = new float[mw * mh];
        for (int i = 0; i < fire.Length; i++)
        {
            float warm = r[i] - b[i];
            fire[i] = Math.Clamp((r[i] - 0.72f) * 5, 0, 1) * Math.Clamp((warm - 0.34f) * 5, 0, 1) * Math.Clamp((rough[i] - 0.02f) * 30, 0, 1) * (1 - sky[i]);
        }
        if (fire.Sum() / fire.Length > 0.30f) Array.Clear(fire); // a golden field at sunset isn't on fire
        fire = Blur(fire, mw, mh, 3);
        for (int i = 0; i < fire.Length; i++) fire[i] = Math.Clamp(fire[i] * 1.6f, 0, 1);

        // Plants: green or yellow, and full of small leaves. Reds and greys are roofs, skin and stone.
        var plants = new float[mw * mh];
        for (int i = 0; i < plants.Length; i++)
        {
            float top = Math.Max(r[i], Math.Max(g[i], b[i])), low = Math.Min(r[i], Math.Min(g[i], b[i])), much = top <= 0 ? 0 : (top - low) / top;
            float green = Math.Clamp((g[i] - Math.Max(r[i] * 0.86f, b[i])) * 14 / Math.Max(top, 0.08f) * 0.35f, 0, 1);
            plants[i] = green * Math.Clamp((much - 0.16f) * 6, 0, 1) * Math.Clamp((rough[i] - 0.035f) * 22, 0, 1) * (1 - sky[i]) * (1 - fire[i]);
        }
        plants = Less(Blur(plants, mw, mh, 4), 0.18f);

        // Light: the middle of the brightest patch
        var glow = Blur(lum, mw, mh, 8);
        float most = glow.Max(), sum = 0, lx = 0, ly = 0, spread = glow.Count(v => v > most * 0.93f) / (float)glow.Length;
        for (int y = 0; y < mh; y++) for (int x = 0; x < mw; x++) { float v = Math.Max(0, glow[y * mw + x] - most * 0.93f); sum += v; lx += v * x; ly += v * y; }
        (lx, ly) = sum <= 0 ? (0.5f, 0) : (lx / sum / mw, ly / sum / mh);
        if (spread > 0.09f) (lx, ly) = (0.3f + 0.4f * lx, -0.45f); // no sun to be seen: it comes from above

        // Near: the lower the nearer; the sky is far.
        var near = new float[mw * mh];
        for (int y = 0; y < mh; y++) for (int x = 0; x < mw; x++) { int i = y * mw + x; near[i] = (0.18f + 0.72f * (float)Math.Pow(y / (mh - 1.0), 1.3)) * (1 - 0.85f * sky[i]); }
        near = Blur(near, mw, mh, 10);

        var data = new byte[mw * 4 * mh * 2];
        for (int i = 0; i < mw * mh; i++)
        {
            int j = (mw * mh + i) * 4;
            data[i * 4 + 2] = B(sky[i]); data[i * 4 + 1] = B(plants[i] * 0.8f); data[i * 4] = B(near[i]);
            data[j + 2] = B(fire[i]); data[j + 1] = 0; data[j] = B(Math.Clamp((lum[i] - 0.35f) * 2.2f, 0, 1) * 0.8f);
        }
        return (data, mw, mh * 2, lx, ly);
    }

    static byte B(float v) => (byte)Math.Clamp((int)(v * 255 + 0.5f), 0, 255);
    static float[] Less(float[] a, float by) { for (int i = 0; i < a.Length; i++) a[i] = Math.Clamp((a[i] - by) / (1 - by), 0, 1); return a; }

    /// <summary>Three passes of a moving average: as good as a bell curve.</summary>
    static float[] Blur(float[] a, int w, int h, int radius)
    {
        for (int pass = 0; pass < 3; pass++) { a = Line(a, w, h, radius, 1, w, w, h); a = Line(a, w, h, radius, w, 1, h, w); }
        return a;
    }

    static float[] Line(float[] a, int w, int h, int radius, int along, int across, int length, int lines)
    {
        var o = new float[a.Length];
        for (int l = 0; l < lines; l++)
        {
            int s = l * across;
            float sum = 0;
            for (int k = -radius; k <= radius; k++) sum += a[s + Math.Clamp(k, 0, length - 1) * along];
            for (int k = 0; k < length; k++)
            {
                o[s + k * along] = sum / (2 * radius + 1);
                sum += a[s + Math.Min(k + radius + 1, length - 1) * along] - a[s + Math.Max(k - radius, 0) * along];
            }
        }
        return o;
    }
}
