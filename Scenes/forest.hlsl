#define GLOW 0.24
#define PRE 2
static const float2 Moon = float2(0.30, 0.56);

float trunk(float2 p, float w, float thick, int seed, float sway) // coverage of a row of trunks
{
    float best = 0;
    int k = (int)floor(p.x / w);
    [loop] for (int i = -1; i <= 1; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        if (r.z < 0.16) continue;
        if (abs(p.x - (k + i + 0.15 + 0.7 * r.x) * w) > thick * 12.5 + 0.24 * w + abs(sway)) continue; // out of reach, branches and all
        float x = p.x - (k + i + 0.15 + 0.7 * r.x) * w;
        x -= (r.y - 0.5) * 0.22 * (p.y + 1) * w + sway * sq(sat((p.y + 1) * 0.5));
        float half_ = thick * (0.55 + 0.9 * r.y) * (1 - 0.16 * p.y) + thick * 1.6 * exp(-(p.y + 0.92) * 9);
        half_ *= 1 + 0.10 * noise2(float2(p.y * 7 / thick * 0.05 + r.x * 50, x > 0 ? 3 : 9)) + 0.05 * noise2(float2(p.y * 60, r.x * 20));
        best = max(best, smoothstep(0.0025, -0.0025, abs(x) - half_));
        // branches
        [loop] for (int b = 0; b < 4; b++)
        {
            float2 q = rnd2(int2((k + i) * 9 + b, seed + 50));
            float y0 = lerp(-0.25, 1.0, (b + q.x) / 4), dir = q.y > 0.5 ? 1 : -1, len = thick * (5 + 7 * q.x);
            float2 v = float2(x * dir, p.y - y0);
            if (v.x > 0 && v.x < len) { float along = v.x / len; best = max(best, smoothstep(0.0025, -0.0025, abs(v.y - along * len * (0.35 + 0.6 * q.y) - 0.012 * noise1(v.x * 60 + q.x * 30)) - thick * 0.20 * (1 - along))); }
        }
    }
    return best;
}
float leaves(float2 p, float t, float low, float size, int seed) // the crowns hanging in from above
{
    if (p.y < low - 0.62 * size) return 0;
    float n = fbm(p * float2(2.2, 2.6) / size + seed * 3.7, 4) + 0.35 * noise2(p * 19 / size + seed + 0.25 * float2(wave(t, 2, p.x * 0.4), wave(t, 3, p.y * 0.4)));
    return smoothstep(-0.02, 0.05, p.y - low + n * 0.42 * size);
}
float grass(float2 p, float t, float w, float tall, int seed)
{
    float best = 0;
    int k = (int)floor(p.x / w);
    [loop] for (int i = -4; i <= 4; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        float h = tall * (0.35 + 0.85 * r.x * r.x + 0.2 * r.y), y = p.y / h;
        if (y > 1 || y < -0.5) continue;
        float bend = (r.z - 0.5) * 1.5 + 0.22 * wave(t, 2, p.x * 0.35 + r.x * 0.15) + 0.08 * wave(t, 5, r.y);
        float x = p.x - (k + i + r.y) * w - bend * h * 0.55 * y * abs(y);
        best = max(best, smoothstep(0.0018, -0.0012, abs(x) - w * 0.20 * (1 - y)));
    }
    return best;
}

float3 pre(int which, float2 p, float t) // the mist in front of each of the six rows
{
    float3 m = 0;
    [unroll] for (int i = 0; i < 3; i++)
    {
        int k = which * 3 + i;
        float v = sat(0.55 + drift(float2(p.x * 1.2 + k * 3.3, p.y * 2.6), float2(0.5, 0) * (k % 2 ? 1 : -1), t, 5));
        m += v * float3(i == 0, i == 1, i == 2);
    }
    return m;
}

float3 scene(float2 p, float t)
{
    float d = length(p - Moon);
    float3 air = float3(0.055, 0.165, 0.185);
    float3 c = lerp(float3(0.020, 0.055, 0.085), air, smoothstep(0.9, -0.4, p.y));
    c += float3(0.30, 0.52, 0.56) * (0.42 * exp(-d * 1.7) + 0.45 * exp(-d * 6));
    if (d < 0.13) c = lerp(c, float3(1.9, 2.1, 2.0) * (0.80 + 0.35 * fbm((p - Moon) * 11 + 3, 4)), smoothstep(0.128, 0.122, d));

    // rays between the trees
    float2 s = p - Moon - float2(0, 0.35);
    float a = s.x / (0.25 + abs(s.y));
    float rays = smoothstep(-0.15, 0.65, noise3(float3(a * 5.5, 0.5, t * 2), 2) + 0.35 * noise3(float3(a * 15, 3.5, t * 3), 3));

    float3 mist0 = early(0, p), mist1 = early(1, p), all = 0;
    float seen = 1; // how much of what's behind still shows
    const int N = 6;
    [loop] for (int k = N - 1; k >= 0 && seen > 0.002; k--)
    {
        float3 l = 0;
        float f = k / (N - 1.0);
        float3 col = lerp(air * 0.80, float3(0.0016, 0.0050, 0.0065), pow(f, 0.55));
        float sway = 0.006 * wave(t, 1 + k % 2, k * 0.31) * (1 + 2 * f);
        float cover = trunk(p + float2(k * 5.3, 0), lerp(0.135, 0.92, pow(f, 1.4)), lerp(0.0095, 0.078, pow(f, 1.5)), 100 + k, sway);
        cover = max(cover, leaves(p + float2(k * 2.1, 0), t, lerp(0.52, 0.90, f), lerp(0.55, 1.15, f), k + 3) * (k > 0 ? 1 : 0.7));
        float ground = -0.44 - 0.42 * f + 0.05 * noise2(float2(p.x * 1.7 + k * 9, k));
        cover = max(cover, smoothstep(0.004, -0.004, p.y - ground));
        if (k >= 2) cover = max(cover, grass(float2(p.x + k * 1.7, p.y - ground + 0.01), t, lerp(0.010, 0.026, f), lerp(0.05, 0.24, f), 300 + k));
        // mist and moonlight in front of this row
        float low = exp(-sq((p.y + 0.36 + 0.10 * k) * 2.4)) * (k < 3 ? pick(mist0, k) : pick(mist1, k - 3));
        l += air * low * lerp(0.62, 0.12, f);
        l += float3(0.20, 0.40, 0.42) * rays * exp(-length(s) * 1.05) * lerp(0.17, 0.02, f);

        // fireflies of this depth
        if (k > 0) [loop] for (int i = 0; i < 11; i++)
        {
            int id = i + k * 40;
            float3 r = rnd3(int2(id, 7));
            float2 at = float2(lerp(-1.75, 1.75, frac(r.x + i * 0.381)), lerp(-0.80, 0.02, r.y * r.y + 0.1));
            at += 0.10 * float2(wave(t, 1, r.x) + 0.5 * wave(t, 2, r.y), 0.7 * wave(t, 1, r.z) + 0.4 * wave(t, 3, r.x));
            float on = pow(0.5 + 0.5 * wave(t, 2 + (int)(r.z * 4), r.y), 2.4);
            float size = lerp(0.0032, 0.0105, f);
            float e = length(p - at);
            l += float3(1.0, 0.86, 0.22) * on * (5.5 * smoothstep(size, size * 0.35, e) + 0.40 * exp(-e / (size * 4.5)) + 0.040 * exp(-e / (size * 16)));
        }
        all += seen * (l + col * cover);
        seen *= 1 - cover;
    }
    return (all + c * seen) * 1.35;
}
