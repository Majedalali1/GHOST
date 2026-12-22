#define GLOW 0.20
#define PRE 2
static const float2 Sun = float2(-0.44, 0.40);

float ridge(float x, float seed, int oct) { float s = 0, a = 0.5; x += seed; [loop] for (int i = 0; i < oct; i++) { s += a * (1 - abs(2 * noise1(x) - 1)); x = x * 2.07 + 5.3; a *= 0.47; } return s; }

float3 heaven(float2 p, float t)
{
    float y = p.y;
    float3 c = lerp(float3(1.25, 0.62, 0.34), float3(0.95, 0.60, 0.55), smoothstep(0.0, 0.32, y));
    c = lerp(c, float3(0.30, 0.42, 0.66), smoothstep(0.18, 0.75, y));
    c = lerp(c, float3(0.13, 0.23, 0.46), smoothstep(0.6, 1.1, y));
    float d = length(p - Sun);
    float cl = drift(float2(p.x * 0.9 + p.y * 0.5, p.y * 4.6), float2(0.95, 0.05), t, 6);
    float veil = smoothstep(0.02, 0.55, cl) * smoothstep(0.12, 0.5, y);
    c = lerp(c, lerp(float3(1.35, 0.72, 0.50), float3(0.72, 0.62, 0.72), smoothstep(0.2, 1.2, d)), veil * 0.62);
    c += float3(1.5, 0.75, 0.30) * (0.45 * exp(-d * 2.6) + 0.45 * exp(-d * 8));
    c += float3(6, 4.2, 2.4) * smoothstep(0.076, 0.070, d);
    return c;
}

float wings(float2 q, float beat) // one bird, about 1 wide
{
    q.x = abs(q.x);
    float bend = lerp(-0.18, 0.42, beat);
    float a = seg(q, float2(0, 0), float2(0.26, bend * 0.55)), b = seg(q, float2(0.26, bend * 0.55), float2(0.55, bend * 0.25));
    return smoothstep(0.050, 0.025, min(a, b + 0.012)) ;
}

float pine(float2 p, float w, float tall, int seed)
{
    float best = 0;
    int k = (int)floor(p.x / w);
    [loop] for (int i = -2; i <= 2; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        float h = tall * (0.45 + 0.75 * r.x), x = p.x - (k + i + 0.2 + 0.6 * r.y) * w, y = p.y / h;
        if (y > 1.02) continue;
        float tier = frac(y * (9 + 4 * r.z));
        float half_ = h * 0.16 * pow(sat(1 - y), 0.85) * (0.42 + 0.58 * (1 - tier)) + h * 0.006;
        half_ *= 0.8 + 0.4 * noise1(p.y * 90 / tall + r.x * 90 + (x > 0 ? 40 : 0));
        best = max(best, smoothstep(0.0025, -0.0015, abs(x) - half_));
    }
    return best;
}

// How far row k has slid: the nearest most.
float slide(int k, float t) { return (0.012 + 0.030 * k) * (sin(TAU * t) + 0.18 * sin(TAU * 2 * t + 1)); }
float3 pre(int which, float2 p, float t) // the mist of the first six rows
{
    float3 m = 0;
    [unroll] for (int i = 0; i < 3; i++)
    {
        int k = which * 3 + i;
        float v = 0.5 + 0.5 * drift(float2((p.x + slide(k, t)) * 1.3 + k * 7.1, p.y * 3.4), float2((1.25 + 0.12 * k) * (k % 2 == 0 ? 1 : -0.75), 0.10), t, 5);
        m += v * float3(i == 0, i == 1, i == 2);
    }
    return m;
}

float3 scene(float2 p, float t)
{
    float3 c = heaven(p, t), mist0 = early(0, p), mist1 = early(1, p), mist2 = early(0, float2(-p.x, p.y));
    float2 eye = p;
    // birds cross the sky once per loop
    float2 flock = float2(lerp(-2.6, 2.6, t), 0.50 + 0.05 * sin(TAU * t));
    float b = 0;
    [loop] for (int i = 0; i < 9; i++)
    {
        float2 r = rnd2(int2(i, 8)), at = flock + float2(-abs(i - 3) * 0.085 - 0.03 * r.x, (i - 3) * 0.045 + 0.02 * r.y + 0.008 * wave(t, 5, r.x));
        b = max(b, wings((p - at) / (0.052 + 0.012 * r.y), 0.5 + 0.5 * wave(t, 26 + (int)(r.x * 5), r.y)));
    }
    c = lerp(c, float3(0.10, 0.09, 0.14), b * 0.85);

    const int N = 7;
    [loop] for (int k = 0; k < N; k++)
    {
        float f = k / (N - 1.0);
        p = float2(eye.x + slide(k, t), eye.y);
        float freq = lerp(0.85, 1.55, f), seed = 13.7 * k + 2.2;
        float x = p.x * freq;
        float high = lerp(0.10, -0.86, pow(f, 0.92)) + lerp(0.34, 0.42, f) * sq(ridge(x, seed, 7)) * 1.15;
        float d = high - p.y;
        if (d < -0.12) continue;
        float sx = x + d * (0.5 + 0.7 * noise2(p * float2(4, 7) + k));
        float slope = ridge(sx + 0.03, seed, 4) - ridge(sx - 0.03, seed, 4);
        float3 near_ = float3(0.010, 0.032, 0.055), far = float3(0.54, 0.31, 0.36);
        float3 col = lerp(far, near_, pow(f, 0.62));
        float toSun = sat((Sun.x - p.x) * sign(slope) * 1.5 + 0.4);
        col += float3(0.85, 0.40, 0.20) * sat(-slope * 9 * sign(p.x - Sun.x)) * 0.22 * (1 - f) * exp(-d * 3);
        col *= 1 + 0.18 * noise2(p * float2(9, 16) * (1 + f)) * f;
        // mist lying in the valleys, moving
        float fog = 2 * (k < 3 ? pick(mist0, k) : k < 6 ? pick(mist1, k - 3) : mist2.x) - 1;
        float mist = smoothstep(0.03, 0.40, d + fog * 0.27) * (0.90 - 0.66 * f);
        float3 air = lerp(float3(1.15, 0.58, 0.34), float3(0.30, 0.38, 0.56), sat(length(eye - Sun) * 0.80));
        col = lerp(col, air * lerp(0.95, 0.52, f), mist);
        float cover = smoothstep(0.0022, -0.0022, -d);
        if (k >= 4) cover = max(cover, pine(float2(p.x * 1.0 + k * 3.1, p.y - high + 0.012), lerp(0.018, 0.075, (k - 4) / 2.0), lerp(0.045, 0.24, (k - 4) / 2.0), 40 + k));
        c = lerp(c, col, cover);
    }
    p = eye;
    // light through the mist
    float2 s = p - Sun;
    float a = atan2(s.y, s.x);
    float beams = 0.5 + 0.5 * noise3(float3(cos(a) * 3.4, sin(a) * 3.4, t * 5), 5);
    c += float3(1.0, 0.55, 0.26) * beams * exp(-length(s) * 2.0) * 0.30;
    return c * 0.86;
}
