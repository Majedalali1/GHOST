#define GLOW 0.07
#define VIGNETTE 0.10
// A still picture brought to life. The mask says what moves: upper half r = sky, mist and smoke, g = cloth, leaves and grass, b = how near;
// lower half r = fire, g = water, b = light.
Texture2D Pic : register(t2);
Texture2D Mask : register(t3);

#define SkyWay Fx0.xy
#define Sway Fx0.z
#define Camera Fx0.w
#define Fog Fx1.x
#define Embers Fx1.y
#define Ash Fx1.z
#define Rain Fx1.w
#define Leaves Fx2.x
#define Dust Fx2.y
#define Light Fx2.zw
#define Fire Fx3.x
#define Water Fx3.y
#define Rays Fx3.z
#define Birds Fx3.w
#define Stars Fx4.x
#define Slant Fx4.y
#define Heat Fx4.z
#define Afloat Fx4.w

float Tall() { return max(1, Wide / PicWide) * (1.014 + 0.036 * Camera); }           // the picture covers the screen, with a little to spare for moving
float2 spot(float2 p) { return float2(p.x / PicWide, -p.y) / Tall() * 0.5 + 0.5; }
float2 back(float2 uv) { return float2(uv.x * 2 - 1, 1 - uv.y * 2) * float2(PicWide, 1) * Tall(); }
float3 unfilm(float3 y) // the light that the film curve turns into this colour: untouched parts come out as they went in
{
    y = pow(saturate(y), 2.2) * 0.992;
    float3 a = 2.51 - 2.43 * y, b = 0.03 - 0.59 * y;
    return (-b + sqrt(b * b + 0.56 * a * y)) / (2 * a) / 0.62;
}
float3 pic(float2 p) { return Pic.SampleLevel(Soft, spot(p), Lod).rgb; }
float3 soft(float2 p, float lod) { return Pic.SampleLevel(Soft, spot(p), lod).rgb; }
float3 high(float2 p) { float2 u = saturate(spot(p)); return Mask.SampleLevel(Soft, float2(u.x, clamp(u.y * 0.5, 0.002, 0.498)), 0).rgb; }
float3 low(float2 p) { float2 u = saturate(spot(p)); return Mask.SampleLevel(Soft, float2(u.x, clamp(u.y * 0.5 + 0.5, 0.502, 0.998)), 0).rgb; }

// Moves along `way` for ever: two copies, each starts over while the other one is seen.
float3 flow(float2 p, float2 way, int n, float t, float at)
{
    float a = frac(t * n + at), b = frac(a + 0.5);
    return lerp(pic(p - way * (a - 0.5)), pic(p - way * (b - 0.5)), abs(2 * a - 1));
}

// The same for the sky and mist, which must not carry off what stands in front of them.
float3 from(float2 p, float2 q, float3 here) { return lerp(here, pic(q), smoothstep(0.12, 0.50, high(q).r)); }
float3 drifts(float2 p, float2 way, int n, float t, float at)
{
    float a = frac(t * n + at), b = frac(a + 0.5);
    float3 here = pic(p);
    return lerp(from(p, p - way * (a - 0.5), here), from(p, p - way * (b - 0.5), here), abs(2 * a - 1));
}

float wings(float2 q, float beat)
{
    q.x = abs(q.x);
    float bend = lerp(-0.18, 0.42, beat);
    float a = seg(q, 0, float2(0.26, bend * 0.55)), b = seg(q, float2(0.26, bend * 0.55), float2(0.55, bend * 0.25));
    return smoothstep(0.075, 0.03, min(a, b + 0.012));
}

float3 scene(float2 p, float t)
{
    float2 p0 = p;
    // the camera drifts: what's near moves more
    float near_ = high(p).b;
    float2 cam = Camera * float2(0.036 * sin(TAU * t), 0.011 * sin(TAU * 2 * t + 0.6));
    p -= cam * (near_ - 0.30);
    p *= 1 - Camera * 0.018 * (0.5 - 0.5 * cos(TAU * t)) * (0.35 + 0.65 * near_);

    if (Afloat > 0) // what's near floats: up and down, and a slow roll
    {
        float hull = Afloat * smoothstep(0.62, 0.86, high(p).b);
        float2 mid = float2(-0.62, -0.20);
        p -= hull * float2(0.010 * wave(t, 2, 0.15), 0.0125 * wave(t, 3, 0) + 0.005 * wave(t, 5, 0.3));
        p = lerp(p, mul(turn(0.0135 * wave(t, 3, 0.22) + 0.004 * wave(t, 7, 0)), p - mid) + mid, hull);
    }

    float3 up = high(p), down = low(p);
    // cloth, leaves, grass
    float gust = 0.65 + 0.35 * wave(t, 2, p.x * 0.22);
    p += up.g * Sway * gust * float2(
        0.0145 * wave(t, 6, p.x * 0.55 + p.y * 0.8) + 0.0080 * wave(t, 11, p.x * 1.7 - p.y * 1.2) + 0.0034 * wave(t, 21, p.x * 3.9 + p.y * 2.8),
        0.0050 * wave(t, 8, p.x * 1.3 + p.y * 0.4));
    // water
    if (Water > 0 && down.g > 0.003)
    {
        float deep = 1 / max(0.10, spot(p).y - 0.42);
        float2 q = float2(p.x * (1.2 + 0.25 * deep), p.y * (4.5 + 1.8 * deep));
        float2 w = float2(noise3(float3(q * 1.3, t * 14), 14) + 0.5 * noise3(float3(q * 2.9 + 7, t * 22), 22), noise3(float3(q * 1.1 + 31, t * 16), 16));
        float2 run = float2(drift(q * 0.8, float2(3.4, 0.8), t, 2), drift(q * 0.9 + 11, float2(3.0, 1.0), t, 2)); // small waves that travel
        p += (w + 0.75 * run) * down.g * Water * float2(0.030, 0.0125);
    }

    // sky, mist and smoke pass by
    float2 way = SkyWay * 1.7 * up.r * (0.75 + 0.45 * noise2(p0 * 0.9 + 4));
    float3 c;
    float hotter = 1;
    if (dot(way, way) > 1e-8) c = drifts(p, way, 2, t, 0.35 * noise2(p0 * 1.1)); else c = pic(p);

    // fire: climbs, licks and flickers
    if (Fire > 0 && down.r > 0.01)
    {
        float f = down.r;
        float2 lick = float2(drift(p * float2(5.5, 3.2), float2(0, 46), t, 3), drift(p * float2(7.5, 4.4) + 9, float2(0, 66), t, 2));
        float2 q = p + lick * float2(0.034, 0.020) * f * Fire;
        float3 hot = flow(q, float2(0, 0.15) * f * Fire, 15, t, 0.7 * noise2(p0 * 2.6 + 3));
        float beat = noise3(float3(p0 * 1.6, t * 60), 60);
        hotter = 1 + 0.22 * f * Fire * beat + 0.20 * f * Fire * lick.x;
        c = lerp(c, hot, sat(f * 3));
    }
    float3 l = unfilm(c) * hotter;
    if (Water > 0 && down.g > 0.003) // what shines on it comes and goes
    {
        float2 q = float2(p0.x * 7, p0.y * 26);
        float lum = dot(c, 0.33), glint = noise3(float3(q + float2(0, 5), t * 34), 34) + 0.6 * noise3(float3(q * 2.3, t * 52), 52);
        l *= 1 + min(Water, 1.5) * down.g * (0.30 * glint + 1.5 * glint * smoothstep(0.18, 0.62, lum));
    }

    // the fire's light on everything around it
    float2 u = saturate(spot(p0));
    float warm = Mask.SampleLevel(Soft, float2(u.x, clamp(u.y * 0.5 + 0.5, 0.55, 0.95)), 5).r;
    if (Heat > 0)
    {
        float beat = 0.6 * noise3(float3(0.5, 0.5, t * 90), 90) + 0.6 * noise3(float3(3.5, 0.5, t * 38), 38);
        l *= 1 + Heat * beat * (0.05 + 0.40 * warm);
    }
    // light: rays that come and go
    float2 sun = back(Light);
    if (Rays > 0)
    {
        float2 s = p0 - sun;
        float2 a = normalize(s + 1e-4);
        float r = noise3(float3(a * 5.5, t * 4), 4) + 0.6 * noise3(float3(a * 13 + 5, t * 7), 7);
        l *= 1 + Rays * down.b * (0.42 * r + 0.10 * wave(t, 3, 0));
    }
    if (Stars > 0)
    {
        float lum = dot(c, 0.33), around = dot(soft(p, Lod + 4), 0.33);
        float2 g = p0 * 42;
        int2 k = (int2)floor(g);
        float2 r = rnd2(k);
        l *= 1 + Stars * up.r * smoothstep(0.03, 0.22, lum - around) * (0.10 + 0.95 * wave(t, 5 + (int)(r.x * 11), r.y));
    }

    float3 air = unfilm(min(soft(p0, 7.5), 0.93)); // the colour of the light just here
    if (Fog > 0)
    {
        float n = drift(p0 * float2(0.85, 2.0), float2(1.5 * (SkyWay.x < 0 ? -1 : 1), 0.08), t, 5) + 0.6 * drift(p0 * float2(1.7, 3.6) + 5, float2(-1.2, 0), t, 4);
        float where_ = 0.35 + 0.65 * smoothstep(0.75, -0.75, p0.y);
        l = lerp(l, air * 1.30 + 0.004, sat(Fog * where_ * smoothstep(-0.25, 0.95, n)));
    }
    if (Rain > 0) l += rain(p0, t, Rain, Slant) * (air * 0.55 + 0.012);
    if (Birds > 0)
        [loop] for (int i = 0; i < 8; i++)
        {
            float3 r = rnd3(int2(i, 8));
            float2 at = float2(lerp(-1, 1, frac(t * (1 + i % 2) + r.x)) * (Wide + 0.15) * (i % 3 ? 1 : -1), 0.50 + 0.42 * r.y + 0.03 * wave(t, 3, r.z));
            float size = (0.030 + 0.026 * r.z) * Birds;
            l *= 1 - 0.78 * wings((p0 - at) / size, 0.5 + 0.5 * wave(t, 34 + (int)(r.z * 9), r.x));
        }
    if (Leaves > 0)
        [loop] for (int i = 0; i < 4; i++)
        {
            float3 r;
            float far = 1 + i * 0.55;
            float2 d = fleck(p0 + 0.03 * float2(wave(t, 4, p0.y * 0.7), 0), t, 0.55, 0.52 / far, 3 + i, 60 + i, r);
            if (r.z > Leaves) continue;
            float roll = TAU * (t * (6 + (int)(r.x * 9)) + r.y);
            d = mul(turn(roll * 0.5 * (r.y > 0.5 ? 1 : -1) + 0.0), d);
            float size = (0.010 + 0.020 * r.x * r.x) / (0.6 + 0.5 * far);
            float e = length(d / float2(size, size * (0.20 + 0.34 * abs(sin(roll)))));
            float3 gold = lerp(float3(1.9, 0.95, 0.16), float3(2.6, 1.7, 0.45), r.y);
            l = lerp(l, gold * (0.45 + 0.55 * abs(cos(roll))), smoothstep(1.15, 0.80, e));
            l += gold * 0.05 * exp(-length(d) / size * 0.9);
        }
    if (Dust > 0)
        [loop] for (int i = 0; i < 4; i++)
        {
            float3 r;
            float2 d = fleck(p0 + 0.05 * float2(wave(t, 1, p0.y * 0.3), wave(t, 2, p0.x * 0.3)), t, 1.25, 0.17 + 0.09 * i, i % 2 ? 1 : -1, 80 + i, r);
            float size = 0.0016 + 0.0042 * r.x * r.x * (1 + i * 0.5);
            float on = step(r.y, Dust) * (0.35 + 0.65 * sq(0.5 + 0.5 * wave(t, 2 + (int)(r.z * 5), r.x)));
            l += (air + 0.05) * on * 0.60 * smoothstep(size * 1.25, size * 0.55, length(d)) * (0.35 + 0.65 * exp(-length(p0 - sun) * 0.8));
        }
    if (Ash > 0)
        [loop] for (int i = 0; i < 5; i++)
        {
            float3 r;
            float far = 1 + i * 0.5;
            float2 d = fleck(p0 + 0.04 * float2(wave(t, 2, p0.y * 0.5), wave(t, 3, p0.x * 0.4)), t, 0.30, 0.30 / far, 4 + 2 * i, 20 + i, r);
            float size = (0.0030 + 0.0040 * r.x) / (0.7 + 0.35 * far);
            l = lerp(l, air * 1.7 + 0.03, step(r.z, Ash) * 0.75 * smoothstep(size * 1.4, size * 0.5, length(d * float2(1, 1.4))));
        }
    if (Embers > 0)
    {
        float2 q = p0 + 0.045 * float2(noise3(float3(p0 * 1.7, t * 9), 9), 0.4 * noise3(float3(p0 * 1.7 + 8, t * 9), 9));
        [loop] for (int i = 0; i < 6; i++)
        {
            float3 r;
            float far = 1 + i * 0.42;
            float2 d = fleck(q, t, -0.28 - 0.10 * (i % 3), 0.34 / far, -(9 + 4 * i), 40 + i, r);
            float size = (0.0018 + 0.0050 * r.x * r.x * r.x) / (0.75 + 0.2 * far);
            float on = step(r.z, Embers * (0.10 + 0.62 * sat(warm * 3.2) + 0.12 * smoothstep(0.4, -0.9, p0.y))) * (0.55 + 0.45 * wave(t, 30 + (int)(r.y * 40), r.x));
            float e = length(d * float2(1, 0.62));
            l += float3(5.5, 1.55, 0.28) * on * (smoothstep(size, size * 0.3, e) + 0.055 * exp(-e / (size * 3.2)));
        }
    }
    return l;
}
