// A domed city on snowy peaks above the clouds, under a planet that fills half the sky. Everything is solid: the mountains are carved once
// (land), the clouds have a real thickness that light gets lost in, the domes are thousands of pieces.
// BAKE foam 128 128 128 10
// BAKE land 4096 4096 1 41
// BAKE land2 2048 2048 1 41
// BAKE heights 1024 1024 1 41
// BAKE tops 512 512 1 41
#define LOOKS 2
#define LOOKS4K 8
#define STRIPS 6
#define GLOW 0.13
#define VIGNETTE 0.22

Texture3D<float4> Foam : register(t4);
Texture2D<float> Land : register(t5);
Texture2D<float> Land2 : register(t6);
Texture2D<float> Heights : register(t7);
Texture2D<float> Tops : register(t8);
RWTexture3D<float4> Out3 : register(u0);
RWTexture2D<float> Out2 : register(u0);

static const float3 Sun = normalize(float3(-0.84, 0.36, 0.40)), SunLight = float3(1.0, 0.89, 0.77) * 7.2;
static const float3 Dome1 = float3(-12.8, -11.4, 36.5), Dome2 = float3(42.9, -32.6, 94.6);
static const float Floor = -70, Rim = 230;
static const float2 Middle = float2(-154, 238);
static const float4 Map1 = float4(-34, 6, 64, 64), Map2 = float4(6, 50, 96, 96), Map3 = float4(-700, 0, 1400, 1400); // x, z, width, depth

// ---------- worked out once ----------

float foamCells(float3 p, int n) // round lumps with creases between them, the same again after 1
{
    p *= n;
    int3 k = (int3)floor(p);
    float3 f = frac(p);
    float d = 9;
    [loop] for (int z = -1; z <= 1; z++) [loop] for (int y = -1; y <= 1; y++) [loop] for (int x = -1; x <= 1; x++)
    {
        int3 o = int3(x, y, z), c = k + o;
        uint h = H(int3(wrap(c.x, n), wrap(c.y, n), wrap(c.z, n) + n * 71));
        float3 e = o + float3(U(h), U(H(h + 1u)), U(H(h + 2u))) - f;
        d = min(d, dot(e, e));
    }
    return saturate(1 - d);
}
float ring3(float3 p, int n) // smooth noise that repeats after 1
{
    p *= n;
    int3 k = (int3)floor(p);
    float3 f = frac(p), u = f * f * f * (f * (f * 6 - 15) + 10);
    float s = 0;
    [loop] for (int i = 0; i < 8; i++)
    {
        int3 o = int3(i & 1, (i >> 1) & 1, i >> 2), c = k + o;
        float3 w = lerp(1 - u, u, o);
        s += w.x * w.y * w.z * dot(dir3(int3(wrap(c.x, n), wrap(c.y, n), wrap(c.z, n) + n * 131)), f - o);
    }
    return s * 1.1;
}
[numthreads(8, 8, 8)] void foam(uint3 id : SV_DispatchThreadID)
{
    float3 p = (id + 0.5) / 128;
    float a = foamCells(p, 4) * 0.62 + foamCells(p, 9) * 0.26 + foamCells(p, 18) * 0.12;
    float b = foamCells(p + 0.37, 7) * 0.60 + foamCells(p + 0.37, 15) * 0.27 + foamCells(p + 0.37, 31) * 0.13;
    Out3[id] = float4(a, b, ring3(p, 4) + 0.5 * ring3(p, 9) + 0.25 * ring3(p, 19), ring3(p + 0.5, 5) + 0.5 * ring3(p + 0.5, 11) + 0.25 * ring3(p + 0.5, 23));
}

float highest(float a, float b, float k) { return -blend(-a, -b, k); }
float ridge(float2 p, float3 a, float3 b, float fall) // a crest from a to b (x, height, z), falling away on both sides
{
    float2 q = p - a.xz, d = b.xz - a.xz;
    float k = saturate(dot(q, d) / dot(d, d));
    return lerp(a.y, b.y, k) - fall * (sqrt(dot(q - d * k, q - d * k) + 1.1) - 1.05);
}
float bones1(float2 p)
{
    float2 w = p + 1.5 * float2(noise2(p * 0.16 + 3), noise2(p * 0.16 + 19)) + 0.5 * float2(noise2(p * 0.5 + 7), noise2(p * 0.5 + 29));
    float r = length(w - Dome1.xz);
    float h = -13.6 - 0.55 * max(0, r - 10.4);
    h = highest(h, ridge(w, float3(-24, -0.9, 13), float3(-13.4, -7.4, 20.5), 0.62), 1.5);
    h = highest(h, ridge(w, float3(-13.4, -7.4, 20.5), float3(-1.5, -14.6, 25.6), 0.70), 1.5);
    h = highest(h, ridge(w, float3(-4.5, -14.4, 35), float3(1.5, -12.0, 32), 0.85), 1.2);
    h = highest(h, ridge(w, float3(1.5, -12.0, 32), float3(9.0, -15.4, 26.5), 0.80), 1.2);
    h = highest(h, ridge(w, float3(9.0, -15.4, 26.5), float3(17, -22, 19), 0.80), 1.5);
    h = highest(h, ridge(w, float3(1.5, -12.2, 32), float3(6, -18, 40), 0.90), 1.2);
    return h;
}
float bones2(float2 p)
{
    float2 w = p + 3.0 * float2(noise2(p * 0.07 + 3), noise2(p * 0.07 + 19)) + 1.0 * float2(noise2(p * 0.22 + 7), noise2(p * 0.22 + 29));
    float r = length(w - Dome2.xz);
    float h = -34.4 - 0.85 * max(0, r - 11.6);
    h = highest(h, ridge(w, float3(36, -34.5, 92), float3(29, -31.6, 92), 1.1), 2);
    h = highest(h, ridge(w, float3(29, -31.6, 92), float3(19, -50, 86), 1.1), 2);
    h = highest(h, ridge(w, float3(38, -36.0, 86), float3(45, -43, 74), 0.95), 2);
    h = highest(h, ridge(w, float3(45, -43, 74), float3(50, -55, 62), 0.95), 2);
    h = highest(h, ridge(w, float3(50, -34.6, 96), float3(80, -43, 88), 0.62), 3);
    h = highest(h, ridge(w, float3(80, -43, 88), float3(110, -56, 84), 0.65), 3);
    return h;
}
float bones(float2 p, int which) { return which == 0 ? bones1(p) : bones2(p); }

// Water's work: stripes that run down the slope, finer and finer, each turning with the ones before.
float3 gullies(float2 p, float2 dir)
{
    float2 i = floor(p), f = p - i;
    float3 s = 0;
    float all = 0;
    [loop] for (int y = -2; y <= 1; y++) [loop] for (int x = -2; x <= 1; x++)
    {
        float2 o = float2(x, y), q = f + o - rnd2((int2)(i - o)) * 0.5;
        float w = exp(-dot(q, q) * 2), m = dot(q, dir) * TAU;
        all += w;
        s += float3(cos(m), -sin(m) * dir) * w;
    }
    return s / all;
}
float carve(float2 p, int which)
{
    float e = which == 0 ? 0.10 : 0.16, size = which == 0 ? 5.2 : 9.0, deep = which == 0 ? 1.15 : 2.1;
    float h = bones(p, which);
    float2 g = float2(bones(p + float2(e, 0), which) - bones(p - float2(e, 0), which), bones(p + float2(0, e), which) - bones(p - float2(0, e), which)) / (2 * e);
    float3 c = which == 0 ? Dome1 : Dome2;
    float open_ = smoothstep(9.6, 12.5, length(p - c.xz)) ;                        // the ground the city stands on stays flat
    float steep = smoothstep(0.10, 0.75, length(g));
    float2 down = g * float2(1, -1);
    down = float2(-g.y, g.x) * 0.9;
    float3 s = 0;
    float a = 0.60, f = 1;
    [loop] for (int i = 0; i < 6; i++)
    {
        float2 d = down + float2(-s.z, s.y) * 0.75;
        s += gullies(p * f / size + i * 13.7, d) * a * float3(1, f, f);
        a *= 0.46; f *= 2.05;
    }
    float rock = 0, amp = 0.5;
    float2 q = p * (which == 0 ? 0.42 : 0.24);
    [loop] for (int k = 0; k < 7; k++) { rock += amp * (1 - 2 * abs(noise2(q))); q = mul(Twist, q) + 5.1; amp *= 0.47; }
    float k0 = which == 0 ? 1 : 1.8;
    float rough = (s.x * deep * steep + rock * 0.80 * k0 * (0.35 + 0.65 * steep)) * open_;
    float level = k0 * (0.10 + 0.55 * noise2(p * 0.23 / k0 + 40) + 0.25 * noise2(p * 0.61 / k0 + 11));
    return h + highest(rough, level * open_, 0.30 * k0) + 0.035 * k0 * noise2(p * 1.1 / k0) * open_;
}
[numthreads(8, 8, 1)] void land(uint3 id : SV_DispatchThreadID) { id.y += (uint)Gain; Out2[id.xy] = carve(Map1.xy + (id.xy + 0.5) / 4096 * Map1.zw, 0); }
[numthreads(8, 8, 1)] void land2(uint3 id : SV_DispatchThreadID) { id.y += (uint)Gain; Out2[id.xy] = carve(Map2.xy + (id.xy + 0.5) / 2048 * Map2.zw, 1); }

float heaps(float2 p, float size, int seed) // cumulus from above: domes of every size, side by side
{
    p /= size;
    int2 k = (int2)floor(p);
    float best = 0;
    [loop] for (int y = -2; y <= 2; y++) [loop] for (int x = -2; x <= 2; x++)
    {
        int2 c = k + int2(x, y);
        float3 r = rnd3(c * int2(1, 1) + seed * 977);
        float2 d = c + r.xy - p;
        float wide = 0.62 + 0.75 * r.z;
        best = max(best, (0.35 + 0.65 * r.z) * sqrt(saturate(1 - dot(d, d) / (wide * wide))));
    }
    return best;
}
[numthreads(8, 8, 1)] void heights(uint3 id : SV_DispatchThreadID)
{
    id.y += (uint)Gain;
    float2 p = Map3.xy + (id.xy + 0.5) / 1024 * Map3.zw;
    float out_ = length(p - Middle) - Rim, h = -200;
    // behind the plain, row upon row, and nothing behind the last
    float grow = smoothstep(-4, 95, out_), end = smoothstep(150, 105, out_ + 34 * noise2(p * 0.012 + 9));
    float wall = Floor - 6 + grow * (6 + 12 * noise2(p * 0.013 + 4) + 5 * smoothstep(60, -160, p.x)) + smoothstep(-2, 24, out_) * (heaps(p, 47, 1) * 17 + heaps(p + 31, 25, 2) * 14 + heaps(p + 7, 12, 3) * 5);
    h = max(h, lerp(-140, wall, smoothstep(-6, 6, out_) * end));
    // the tall one on the right
    float2 a = (p - float2(158, 262)) / float2(62, 56), b = (p - float2(112, 292)) / float2(46, 42), c = (p - float2(205, 232)) / float2(60, 64);
    float tall = max(max(sqrt(saturate(1 - dot(a, a))) * 32, sqrt(saturate(1 - dot(b, b))) * 17), sqrt(saturate(1 - dot(c, c))) * 28);
    h = max(h, -71 + tall + (tall > 0 ? heaps(p + 90, 30, 5) * 13 + heaps(p, 15, 6) * 6 : -140));
    // the sea of cloud the second city stands in
    float2 q = p - float2(9, 100), e = normalize(float2(34, 43));
    float side = q.x * e.y - q.y * e.x + 9 * noise2(p * 0.035) + 4 * noise2(p * 0.09);
    float sea = -47.5 - 6 * exp(-dot(p - float2(44, 76), p - float2(44, 76)) / 90) + heaps(p + 50, 30, 7) * 7 + heaps(p, 14, 8) * 2.6 + smoothstep(110, 190, p.y) * 4 + smoothstep(50, 130, p.x) * 3;
    h = max(h, lerp(-200, sea, smoothstep(-3, 9, side) * smoothstep(48, 60, p.y)));
    Out2[id.xy] = h;
}
[numthreads(8, 8, 1)] void tops(uint3 id : SV_DispatchThreadID) // no side steeper than 3 to 2, so that the way down also says how far it is
{
    id.y += (uint)Gain;
    float h = -200;
    [loop] for (int y = -16; y <= 16; y++) [loop] for (int x = -16; x <= 16; x++)
    {
        int2 q = clamp(int2(id.xy) * 2 + int2(x, y) * 3 / 1, 0, 1023);
        h = max(h, Heights.Load(int3(q, 0)) - 1.5 * length(float2(x, y) * 3) * Map3.z / 1024);
    }
    Out2[id.xy] = h;
}

// ---------- the light in the air ----------

float3 skyAt(float3 d)
{
    float3 c = lerp(float3(0.135, 0.225, 0.345), float3(0.026, 0.064, 0.108), smoothstep(-0.07, 0.13, d.y));
    return lerp(c, float3(0.007, 0.023, 0.048), 0.96 * smoothstep(-0.17, 0.10, d.x));
}
float3 hazeOver(float3 c, float far, float3 d)
{
    float k = 1 - exp(-pow(far / 700, 1.35));
    return lerp(c, lerp(float3(0.115, 0.195, 0.300), float3(0.085, 0.145, 0.225), smoothstep(-0.05, 0.30, d.x)), k);
}

// ---------- the mountains ----------

float landAt(float2 p, int which)
{
    float4 m = which == 0 ? Map1 : Map2;
    float2 u = (p - m.xy) / m.zw;
    if (any(abs(u - 0.5) > 0.499)) return -1000;
    return which == 0 ? Land.SampleLevel(Soft, u, 0) : Land2.SampleLevel(Soft, u, 0);
}
float grit(float2 p, float far) { return 0.012 * noise2(p * 7.3) + (far < 45 ? 0.014 * noise2(p * 17 + 4) + 0.006 * noise2(p * 41 + 9) : 0); }
float marchLand(float3 o, float3 d, float from, float to, int which, int steps, float fine)
{
    float top = which == 0 ? 2 : -26;
    if (o.y > top) { if (d.y >= 0) return -1; from = max(from, (top - o.y) / d.y); }
    float t = from, was = from;
    [loop] for (int i = 0; i < steps; i++)
    {
        float3 p = o + d * t;
        float h = p.y - landAt(p.xz, which);
        if (h < fine * t)
        {
            float a = was, b = t; // close in on it
            [loop] for (int k = 0; k < 6; k++) { float m = (a + b) * 0.5; float3 q = o + d * m; if (q.y - landAt(q.xz, which) < fine * m) b = m; else a = m; }
            return b;
        }
        was = t;
        t += h > 900 ? 1.2 : max(h * 0.42, fine * t * 1.5 + 0.004);
        if (t > to || p.y > top + 0.1) return -1;
    }
    return -1;
}

// ---------- the city ----------

static const float Radius[6] = { 12.3, 10.0, 7.55, 4.75, 3.05, 0 }, Edge[5] = { -2.75, 0.0, 2.35, 4.75, 5.55 }, Rise[5] = { 1.30, 1.55, 1.95, 0.22, 0.25 };
static const float Ribs[5] = { 72, 60, 45, 24, 18 }, Row = 0.84;

float cap(float r, int i) // the roof of a tier
{
    float u = saturate((Radius[i] - r) / (Radius[i] - Radius[i + 1]));
    return Edge[i] + Rise[i] * sin(u * PI * 0.5);
}
float angle(float3 p) { return atan2(p.x, -p.z) + PI; } // from behind, round to behind
// Pieces on a wall: how far each stands out. u along it, v up.
float pieces(float2 u, int seed, float fine)
{
    float s = 0;
    int2 a = (int2)floor(u / float2(0.62, 0.41));
    float3 r = rnd3(a + seed * 101);
    s += r.x * r.x * 0.34 - (r.y > 0.72 ? 0.10 : 0);
    float2 w = u / float2(0.21, 0.13) + r.yz * 5;
    int2 b = (int2)floor(w);
    r = rnd3(b + seed * 211);
    s += (r.x - 0.35) * 0.085;
    if (fine > 0.5) { r = rnd3((int2)floor(u / float2(0.075, 0.058) + r.yz * 3) + seed * 307); s += (r.x - 0.5) * 0.030 * step(0.35, r.y); }
    return s;
}
float2 near(float2 a, float2 b) { return a.x < b.x ? a : b; }

// The plates of a roof. x: how much higher or lower, y: 1 in the gaps between them, z: 1 where one is gone and what's under it shows
float3 plates(float3 p, float r, float ang, int i, int seed, float fine)
{
    float n = Ribs[i];
    float2 c = float2(ang / TAU * n, (Radius[i] - r) / Row), size = float2(TAU * r / n, Row);
    int2 id = (int2)floor(c);
    float3 h = rnd3(int2(id.x + seed * 91, id.y + i * 17));
    float2 f = 0.5 - abs(frac(c) - 0.5), g = 0.5 - abs(frac(c * float2(3, 2)) - 0.5);
    float gap = smoothstep(0.050, 0.022, min(f.x * size.x, f.y * size.y)), small_ = smoothstep(0.018, 0.007, min(g.x * size.x / 3, g.y * size.y / 2));
    float ruin = noise2(p.xz * 0.34 + seed * 9 + 2) + 0.5 * noise2(p.xz * 0.95 + 5), hole = step(0.86, h.y + 1.15 * max(0, ruin));
    float up = 0.030 * h.x - 0.055 * gap - 0.012 * small_;
    if (hole > 0.5) up += -0.09 + pieces(float2(ang * Radius[i], c.y * Row) * 1.35, seed + 40, fine) * 0.62;
    float rib = abs(frac(c.x / 3 + 0.5) - 0.5) * 3 * size.x;
    up += 0.075 * smoothstep(0.075, 0.050, rib);
    return float3(up, max(gap, smoothstep(0.085, 0.060, rib)), hole);
}

// A ring of n places at radius r: the nearest few get a building. x = distance, y = what it is.
float2 block(float3 p, float ang, float r, int n, float base, int seed, float often, float tall, float wide)
{
    float cell = TAU / n;
    int k = (int)floor(ang / cell);
    float2 best = float2(1e3, 0);
    [loop] for (int i = -1; i <= 1; i++)
    {
        int id = wrap(k + i, n);
        float3 a = rnd3(int2(id, seed)), b = rnd3(int2(id, seed + 50));
        if (a.x > often) continue;
        float m = (k + i + 0.5 + (a.y - 0.5) * 0.35) * cell, sn = sin(m), cs = cos(m);
        float3 q = float3(p.z * cs - p.x * sn - (r + (b.x - 0.5) * wide * 0.6), p.y - base, p.x * cs + p.z * sn);
        float h = tall * (0.25 + 0.75 * a.z * a.z), w = wide * (0.45 + 0.55 * b.y), l = min(r * cell * 0.46, wide * (0.5 + 0.7 * b.z));
        float step_ = q.y > h * 0.62 ? 0.62 : 1; // narrower on top
        float3 e = abs(float3(q.x, q.y - h * 0.5, q.z)) - float3(w * 0.5 * step_, h * 0.5, l * 0.5 * step_);
        float d = length(max(e, 0)) + min(max(e.x, max(e.y, e.z)), 0);
        best = near(best, float2(d, 3));
        if (b.x > 0.60) // an aerial
        {
            float up = h + tall * (0.25 + 0.6 * b.y), k2 = saturate(q.y / up);
            d = max(length(q.xz) - 0.045 * (1.15 - k2) - (frac(q.y * 3.1) > 0.8 ? 0.018 : 0), q.y - up);
            best = near(best, float2(max(d, -q.y), 4));
        }
    }
    return best;
}
float2 spire(float3 p, float ang, float r, int n, int seed, float tall)
{
    float cell = TAU / n;
    int k = (int)floor(ang / cell);
    float2 best = float2(1e3, 0);
    [loop] for (int i = -1; i <= 1; i++)
    {
        int id = wrap(k + i, n);
        float3 a = rnd3(int2(id, seed));
        float m = (k + i + 0.5) * cell;
        float3 q = float3(p.x + (r + (a.x - 0.5) * 0.5) * sin(m), p.y - 5.4, p.z - (r + (a.x - 0.5) * 0.5) * cos(m));
        float h = tall * (0.45 + 0.55 * a.y), u = saturate(q.y / h);
        float w = 0.165 * (0.7 + 0.6 * a.z) * (u < 0.34 ? 1 : u < 0.52 ? 0.62 : u < 0.70 ? 0.30 : 0.30 * (1.03 - u) / 0.33) + (frac(q.y * 2.3 + a.x) > 0.86 && u < 0.7 ? 0.035 : 0);
        float d = max(max(abs(q.x), abs(q.z)) * 0.72 + length(q.xz) * 0.28 - w, q.y - h);
        best = near(best, float2(d * 0.9, u < 0.6 ? 3 : 4));
    }
    return best;
}
// p: from the middle of the lowest rim. x = distance, y = what it is: 1 wall, 2 roof, 3 building, 4 aerial.
float2 city(float3 p, int seed, float fine)
{
    float r = length(p.xz), ang = angle(p);
    float2 best = float2(1e3, 0);
    if (r > 14.6) return float2(r - 13.7, 0);
    [loop] for (int i = 0; i < 5; i++)
    {
        float R = Radius[i], low = i == 0 ? -5.5 : cap(R, max(i, 1) - 1) - 0.1, d1 = r - R - 0.6;
        if (d1 > best.x) continue;
        float out_ = 0;
        if (abs(r - R) < 0.8 && p.y < Edge[i] + 0.3) out_ = pieces(float2(ang * R, p.y - Edge[i]), seed + i, fine) * smoothstep(Edge[i] + 0.02, Edge[i] - 0.06, p.y);
        float lid = cap(r, i), slope = i < 3 ? 0.80 : 0.97;
        // the roof: plates with gaps between them, ribs, and holes with machines in them
        if (abs(p.y - lid) < 0.5 && r < R)
        {
            lid += plates(p, r, ang, i, seed, fine).x;
        }
        float d = max((p.y - lid) * slope, r - R - out_);
        d = max(d, low - p.y);
        best = near(best, float2(d, p.y > lid - 0.10 && r < R - 0.02 ? 2 : 1));
        // a hoop where the wall meets the roof
        float2 e = abs(float2(r - R - 0.02, p.y - Edge[i] + 0.02)) - float2(0.10, 0.05);
        best = near(best, float2(length(max(e, 0)) + min(max(e.x, e.y), 0), 1));
    }
    if (best.x < 3.2)
    {
        if (abs(r - 9.9) < 2.4 && p.y < 4) { best = near(best, block(p, ang, 9.92, 96, -0.5, seed + 1, 0.72, 0.95, 0.55)); best = near(best, block(p, ang, 10.55, 38, -2.4, seed + 2, 0.42, 3.4, 0.95)); }
        if (abs(r - 7.4) < 1.6 && p.y > 1) { best = near(best, block(p, ang, 7.50, 80, 1.9, seed + 3, 0.70, 0.95, 0.48)); best = near(best, block(p, ang, 7.65, 21, 1.4, seed + 4, 0.50, 2.4, 0.62)); }
        if (abs(r - 4.6) < 1.6 && p.y > 3) best = near(best, block(p, ang, 4.65, 44, 4.4, seed + 5, 0.72, 0.85, 0.42));
        if (r < 4.6 && p.y > 4)
        {
            best = near(best, block(p, ang, 3.0, 26, 4.8, seed + 6, 0.85, 1.35, 0.55));
            best = near(best, block(p, ang, 1.9, 17, 5.2, seed + 7, 0.9, 1.7, 0.62));
            best = near(best, spire(p, ang, 2.35, 17, seed + 8, 2.3));
            best = near(best, spire(p, ang, 1.25, 11, seed + 9, 3.2));
            best = near(best, spire(p, ang, 0.15, 2, seed + 10, 3.9));
        }
        // boxes on the roofs
        if (p.y > 0 && p.y < 4.6 && r < 9.6 && r > 4.8)
        {
            int i = r > 7.55 ? 1 : 2;
            float2 c = float2(ang * 7, r * 1.35);
            int2 id = (int2)floor(c);
            float3 h = rnd3(id + seed * 57);
            if (h.x > 0.74)
            {
                float2 f = (frac(c) - 0.5) * float2(r / 7, 1 / 1.35);
                float3 e = abs(float3(f.x, p.y - cap(r, i), f.y)) - float3(0.06 + 0.22 * h.y * h.y, 0.05 + 0.16 * h.z, 0.06 + 0.13 * h.z);
                best = near(best, float2((length(max(e, 0)) + min(max(e.x, max(e.y, e.z)), 0)) * 0.9, 3));
            }
        }
    }
    return best;
}
bool drum(float3 o, float3 d, float r, float low, float high, out float a, out float b) // where a ray goes into a standing cylinder and out
{
    float A = dot(d.xz, d.xz), B = dot(o.xz, d.xz), C = dot(o.xz, o.xz) - r * r, D = B * B - A * C;
    a = b = 0;
    if (D < 0) return false;
    D = sqrt(D);
    a = (-B - D) / A; b = (-B + D) / A;
    float2 s = (float2(low, high) - o.y) / d.y;
    a = max(max(a, min(s.x, s.y)), 0); b = min(b, max(s.x, s.y));
    return a < b;
}
float marchCity(float3 o, float3 d, float far, int seed, int steps, out float kind)
{
    float a, b;
    kind = 0;
    if (!drum(o, d, 13.6, -5, 9.8, a, b)) return -1;
    b = min(b, far);
    float t = a;
    [loop] for (int i = 0; i < steps && t < b; i++)
    {
        float2 c = city(o + d * t, seed, 1);
        if (c.x < 0.00035 * t) { kind = c.y; return t; }
        t += max(c.x * 0.62, 0.0006 * t);
    }
    return -1;
}

// How much of the sun gets to a point near a city or a mountain.
float sunAt(float3 p, int which, float soft)
{
    float s = 1, t = 0.03;
    float3 c = which == 0 ? Dome1 : Dome2;
    [loop] for (int i = 0; i < 46 && t < 26; i++)
    {
        float3 q = p + Sun * t;
        float h = (q.y - landAt(q.xz, which)) * 0.7;
        h = min(h, city(q - c, which, 0).x);
        s = min(s, 0.5 + 0.5 * h * soft / t);
        if (s < 0.02) break;
        t += clamp(h * 0.8, 0.03 + t * 0.02, 1.6);
    }
    s = saturate(s);
    return s * s * (3 - 2 * s);
}
float corners(float3 p, float3 n, int which) // how open it is to the sky
{
    float s = 0, w = 1;
    float3 c = which == 0 ? Dome1 : Dome2;
    [loop] for (int i = 1; i <= 5; i++)
    {
        float e = 0.045 * i * i + 0.02;
        float3 q = p + n * e;
        float d = min(city(q - c, which, 0).x, (q.y - landAt(q.xz, which)) * 0.8);
        s += w * saturate((e - d) / e);
        w *= 0.72;
    }
    return saturate(1 - s * 0.36);
}

// ---------- the clouds ----------

static float Now;
float2 around(float a) { return float2(cos(TAU * (Now + a)), sin(TAU * (Now + a))); }
// Below 0 inside. Lumps on lumps on lumps; the small ones roll over the big ones.
float cloudAt(float3 p, float detail)
{
    float d = (p.y - Tops.SampleLevel(Soft, (p.xz - Map3.xy) / Map3.zw, 0)) * 0.555;
    if (d > 12) return d - 7;
    float3 q = p + float3(around(0) * 1.6, 0).xzy;
    float4 a = Foam.SampleLevel(Round, q / 92, 0);
    d -= (a.r - 0.42) * 12.5 + a.b * 4;
    if (detail < 0.5 || abs(d) > 7) return d;
    float4 b = Foam.SampleLevel(Round, (q + float3(a.b, a.a, -a.b) * 5) / 36 + float3(around(0.3) * 0.05, 0).xzy, 0);
    d -= (b.r - 0.42) * 5.6;
    if (detail < 1.5 || abs(d) > 3.5) return d;
    float4 c = Foam.SampleLevel(Round, (q + float3(b.b, b.a, -b.b) * 2.4) / 17 + float3(Now, -Now, 0), 0);
    d -= (c.g - 0.40) * 2.3;
    if (detail < 2.5 || abs(d) > 1.3) return d;
    c = Foam.SampleLevel(Round, (q + float3(c.b, c.a, -c.b) * 0.8) / 5.3 + float3(-Now, -2 * Now, Now), 0);
    return d - (c.g - 0.40) * 0.75;
}
float misty(float3 p) { return smoothstep(165, 100, p.z); } // the near ones are softer
float thickAt(float3 p, float detail) { float m = misty(p); return saturate(-cloudAt(p, detail) / lerp(1.1, 5.0, m)) * lerp(0.60, 0.24, m); }
float henyey(float c, float g) { return (1 - g * g) / (4 * PI * pow(abs(1 + g * g - 2 * g * c), 1.5)); }

// c: what's behind, `far` away. Gives back the clouds in front of it.
float3 throughClouds(float3 c, float3 o, float3 d, float far)
{
    far = min(far, 1150);
    float t = 52;
    if (d.y > -0.01) return c;
    t = max(t, (-7 - o.y) / d.y);
    far = min(far, (Floor - 2 - o.y) / d.y);
    if (t >= far) return c;
    float jump = frac(frac(52.9829189 * frac(dot(floor(Spot), float2(0.06711056, 0.00583715)))) + Look * 0.61803);
    float3 light_ = 0;
    float left = 1, seen = 0, at = 0, mu = dot(d, Sun);
    bool first = true;
    [loop] for (int i = 0; i < 260 && t < far; i++)
    {
        float3 p = o + d * t;
        float detail = t < 420 ? 3 : t < 800 ? 2.2 : 1.6, e = cloudAt(p, detail), small_ = 0.30 + t * 0.0021;
        if (e > 0.05) { t += max(e * 0.55, small_); first = true; continue; }
        if (first) { t += small_ * (jump - 0.6); p = o + d * t; e = cloudAt(p, detail); first = false; }
        float m = misty(p), thick = saturate(-e / lerp(1.1, 5.0, m)) * lerp(0.60, 0.24, m), len = small_ * lerp(1, 1.6, saturate(-e / 6));
        if (thick > 0.001)
        {
            // towards the sun: what it has to come through
            float deep = 0, s = 0.8;
            [loop] for (int k = 0; k < 6; k++) { float w = s * 0.95; deep += thickAt(p + Sun * (s + w * (jump - 0.5) * 0.4), k < 3 ? 1.2 : 0) * w; s *= 2.1; }
            float in_ = saturate(-e / 3.5), lit = 0.80 * exp(-deep * 0.62) + 0.20 * exp(-deep * 0.07);
            lit *= 0.55 + 0.45 * saturate(in_ + 0.35 * deep);                    // edges are thin, they send less light back
            float facing = saturate(0.30 + 0.85 * (cloudAt(p + Sun * 1.7, t < 420 ? 2.2 : 1.6) - e) / 1.7);
            float open_ = saturate(1 + e / 16) * saturate(0.40 + (p.y + 66) / 50);
            // creases see less sky and less sun: a point of the surface that lies inside the plainer shape is in one
            float big = (p.y - Tops.SampleLevel(Soft, (p.xz - Map3.xy) / Map3.zw, 0)) * 0.555;
            float hollow = saturate(0.5 + 0.5 * (cloudAt(p + float3(0, 3.2, 0), 1.2) - e) / 1.9) * lerp(smoothstep(-3.6, 1.6, 0.62 * cloudAt(p, 0) + 0.38 * big + 0.4), 1, 0.65 * m);
            float3 l = float3(1.02, 0.905, 0.83) * lit * lerp(0.40, 1.10, smoothstep(-0.30, 0.22, noise2(p.xz * float2(0.021, 0.016) + float2(p.y * 0.012, 5)))) * (0.22 + 1.05 * hollow) * lerp(0.30 + 0.95 * facing, 1, 0.5 * m) + float3(0.082, 0.132, 0.200) * (0.30 + 0.75 * open_) * (0.40 + 0.80 * hollow);
            l = hazeOver(l, t, d);
            float gone = exp(-thick * len);
            light_ += l * left * (1 - gone);
            at += t * left * (1 - gone);
            seen += left * (1 - gone);
            left *= gone;
            if (left < 0.012) { left = 0; break; }
        }
        t += len;
    }
    return c * left + light_;
}

// ---------- far away ----------

static const float3 Planet = normalize(float3(0.1266, 0.5036, 0.8547));
static const float Across = 0.5765;                              // sine of half its size
float lamps(float2 u, float2 cell, float many, int seed, int loop) // lights along a line: u.x goes round after `loop` cells
{
    float2 q = u / cell;
    int2 k = (int2)floor(q);
    float s = 0;
    [loop] for (int y = -1; y <= 1; y++) [loop] for (int x = -1; x <= 1; x++)
    {
        int2 c = k + int2(x, y);
        float3 r = rnd3(int2(wrap(c.x, loop), c.y + seed * 999));
        if (r.z > many) continue;
        float2 e = (c + 0.5 + (r.xy - 0.5) * 0.8 - q);
        s += exp(-dot(e, e) * 14) * (0.4 + 2.2 * r.x * r.x * r.x);
    }
    return s;
}
float3 planet(float3 c, float3 d)
{
    float m = dot(d, Planet), side = sqrt(max(0, 1 - m * m));
    float3 glow = float3(0.30, 0.55, 0.95);
    float3 east = normalize(cross(float3(0, 1, 0), Planet)), north = cross(Planet, east);
    float2 u = float2(dot(d, east), dot(d, north)) / side;
    float lit = saturate(0.5 - 0.5 * (u.x * 0.86 + u.y * 0.52));
    if (side > Across || m < 0)
    {
        float e = side - Across;
        return c + (float3(0.62, 0.80, 1.05) * 0.40 * exp(-e * 110) + glow * (0.17 * exp(-e * 34) + 0.055 * exp(-e * 8))) * smoothstep(0.30, 0.95, lit);
    }
    // where on the ball
    float D = 1 / Across, h = m * D - sqrt(max(0, m * m * D * D - D * D + 1));
    float3 n = normalize(d * h - Planet * D), sun = normalize(-0.72 * east - 0.52 * north + 0.22 * Planet);
    float face = saturate(-dot(n, d)), day = dot(n, sun);
    // it turns about an axis that leans towards us
    float3 axis = normalize(0.16 * east + 0.62 * north - 0.76 * Planet), ax = normalize(cross(axis, float3(0.3, 1, 0.2))), az = cross(axis, ax);
    float lat = acos(clamp(dot(n, axis), -1, 1)), lon = atan2(dot(n, az), dot(n, ax));
    float2 q = float2(lon * 7.5, lat * 22);
    float2 w = float2(fbm(q * float2(0.55, 0.8) + 3, 4), fbm(q * float2(0.55, 0.8) + 23, 4));
    q += w * float2(1.1, 0.8);
    float puff = 1 - abs(fbm(q * float2(5.5, 8.5) + w * 1.5, 5)) * 2.6; // curdled: small round heads with dark seams
    float t = Now;
    float a = drift(q * float2(1.05, 1.75) + w * float2(0.6, 0.3), float2(0.10, 0), t, 8), b = drift(q * float2(3.1, 6.4) + w * 0.6 + 7, float2(0.16, 0), t, 8);
    float field = a * 1.05 + b * 0.62 + 0.16 * (puff - 0.55) + 0.10 * sin(lat * 21 + w.x * 4) + 0.09 + 0.20 * smoothstep(0.55, 0.15, face), white = smoothstep(-0.14, 0.40, field);
    white = lerp(white * lerp(0.40, 1.12, smoothstep(-0.05, 0.62, field + 0.30 * (puff - 0.6))), 0.86, smoothstep(0.17, 0.05, face));
    float3 ground = lerp(float3(0.010, 0.030, 0.070), float3(0.030, 0.050, 0.075), smoothstep(-0.2, 0.4, b));
    float light_ = smoothstep(-0.12, 0.75, day);
    float3 k = lerp(ground, float3(0.76, 0.82, 0.92), white * 0.92) * (light_ * 1.9 + 0.020);
    // roads of light on its night side
    float dark = smoothstep(0.55, -0.05, day);
    float3 lamp = 0;
    static const float Where[7] = { 0.70, 0.84, 0.90, 1.000, 1.075, 1.150, 1.21 }, Much[7] = { 0.3, 0.3, 0.2, 0.7, 1.15, 0.5, 0.15 }, Broad[7] = { 0.004, 0.003, 0.003, 0.0034, 0.0075, 0.0026, 0.002 };
    [loop] for (int i = 0; i < 7; i++)
    {
        float e = (lat - Where[i] - 0.012 * sin(lon * 3 + i)) / Broad[i];
        if (abs(e) > 5) continue;
        int turn_ = 8200;
        float s = lamps(float2(lon / TAU * turn_, lat * 1400), float2(1, 1), 0.30, i, turn_);
        lamp += float3(1.0, 0.42, 0.13) * s * exp(-e * e * 0.8) * Much[i] * (0.86 + 0.14 * sin(lon * 60 + TAU * t * (i % 2 ? 3 : -3) + i)) * (0.35 + 0.65 * smoothstep(-0.25, 0.35, noise2(float2(lon * 5, i * 7))));
    }
    k += lamp * 7.0 * (0.25 + 0.75 * smoothstep(-0.05, 0.45, u.x)) * (0.12 + 0.88 * dark) * (1 - 0.55 * white * light_);
    // its air
    float edge = pow(1 - face, 3.2);
    k += float3(0.42, 0.66, 1.0) * edge * 1.5 * smoothstep(-0.25, 0.6, day);
    return k * lerp(float3(0.80, 0.95, 1.18), float3(1.04, 1, 0.97), light_) + float3(0.004, 0.013, 0.027);
}

float3 plain(float3 p, float3 d, float far)
{
    float2 q = p.xz - Middle;
    float r = length(q), ang = atan2(q.y, q.x);
    float turn_ = r + 9 * ang / TAU * 2; // rings that wind in slowly
    float n = fbm(q * 0.021 + 3, 5), n2 = fbm(float2(r * 0.16, ang * 3.2), 5);
    float3 c = lerp(float3(0.036, 0.066, 0.108), float3(0.088, 0.140, 0.208), smoothstep(-0.45, 0.5, n * 0.7 + n2 * 0.7));
    c *= 0.86 + 0.24 * smoothstep(0.2, 0.5, abs(frac(r / 7.5) - 0.5));
    // streets: rings and spokes full of lamps
    float3 lamp = 0;
    [loop] for (int i = 0; i < 13; i++)
    {
        float at = 40 + i * 14.6 + 6 * rnd(i * 7 + 2), wide = 0.9 + 3.9 * sq(rnd(i * 5 + 1)) * (i % 2 ? 0.55 : 1.15);
        float bend = r - at - 4.5 * sin(ang + i * 1.1) - 1.6 * sin(ang * 3 + i) - 1.2 * noise2(float2(ang * 9, i * 5));
        float e = bend / wide;
        if (abs(e) > 3.2) continue;
        int loop_ = (int)(at * TAU / 0.8);
        float s = lamps(float2(ang / TAU * loop_, bend / 0.8), float2(1, 1), 0.80, i, loop_);
        lamp += float3(1.0, 0.44, 0.15) * s * exp(-e * e * 0.9) * (0.80 + 0.20 * sin(ang * 48 + TAU * Now * (i % 2 ? 4 : -4) + i * 2)) * (0.45 + 0.9 * smoothstep(-0.3, 0.4, noise2(float2(ang * 6, i * 3))));
    }
    int all = 1400;
    float s = lamps(float2(ang / TAU * all, r / 1.15), float2(1, 1), 0.04 + 0.12 * smoothstep(-0.2, 0.4, n), 77, all);
    lamp += lerp(float3(1.0, 0.55, 0.28), float3(0.75, 0.85, 1.0), rnd((int)(ang * 40))) * s * 0.16;
    c += lamp * 4.2;
    c *= 0.55 + 0.45 * smoothstep(-0.35, 0.35, noise2((p.xz + 30) * 0.011) + 0.35); // the shade of clouds
    return hazeOver(c, far, d);
}

// ---------- ships ----------

float3 metal(float3 n, float3 d, float3 base)
{
    float3 h = normalize(Sun - d);
    return base * (SunLight * 0.32 * saturate(dot(n, Sun)) + float3(0.20, 0.32, 0.48) * (0.6 + 0.4 * n.y)) + SunLight * 0.35 * pow(saturate(dot(n, h)), 60);
}
void ship(float3 o, float3 d, float3 c, float r, inout float far, inout float3 got) // a flat lens with a small dome
{
    float3 e = o - c;
    float b = dot(e, d);
    if (dot(e, e) - b * b > r * r * 1.1 || b > 0) return;
    float hit = 1e9;
    float3 n = 0;
    float shine = 0;
    [loop] for (int i = 0; i < 2; i++)
    {
        float3 k = i == 0 ? float3(1, 11, 1) / r : float3(3.0, 7.2, 3.0) / r, q = e * k, v = d * k;
        float A = dot(v, v), B = dot(q, v), C = dot(q, q) - 1, D = B * B - A * C;
        if (D < 0) continue;
        float t = (-B - sqrt(D)) / A;
        if (t > 0 && t < hit) { hit = t; n = normalize((e + d * t) * k * k); shine = i; }
    }
    if (hit < far)
    {
        float3 p = e + d * hit;
        float ringed = 0.72 + 0.28 * step(0.12, frac(length(p.xz) / r * 5));
        far = hit;
        got = metal(n, d, float3(0.62, 0.66, 0.70) * ringed);
        got = hazeOver(got, hit, d);
    }
}
float carrier(float3 p) // the big one: a disc with rings and towers on it
{
    float r = length(p.xz), a = atan2(p.z, p.x);
    float d = max(abs(p.y + 0.10) - 0.30 * saturate(1.12 - r / 9.4) - 0.05, r - 9);
    float rings = 0.10 * step(0.55, frac(r * 0.62)) + 0.06 * step(0.8, frac(a / TAU * 36)) * step(3, r);
    d = min(d, max(abs(p.y) - 0.30 * saturate(1.1 - r / 9.4) - rings, r - 8.8));
    float2 u = float2(a / TAU * 14, 0);
    int k = (int)floor(u.x);
    float m = (k + 0.5) / 14 * TAU;
    float3 q = float3(p.x - 3.3 * cos(m), p.y, p.z - 3.3 * sin(m));
    float h = 0.5 + 0.9 * rnd(wrap(k, 14) + 40);
    d = min(d, max(max(abs(q.x), abs(q.z)) - 0.34, abs(q.y) - h));
    d = min(d, max(r - 1.5 + 0.5 * p.y, abs(p.y) - 1.7));
    return d * 0.7;
}

// ---------- all of it ----------

void camera(float2 p, float t, out float3 o, out float3 d)
{
    float go = 0.5 - 0.5 * cos(TAU * t), by = sin(TAU * t);
    o = float3(-1.4, -0.1, 0) + go * float3(2.54, 0.73, 8.08) + by * float3(0.35, 0.30, -0.55);
    float yaw = -0.0477 * go + 0.022, pitch = -0.187 -0.0387 * go;
    d = normalize(float3(p, 2.7));
    d.yz = float2(d.y * cos(pitch) + d.z * sin(pitch), d.z * cos(pitch) - d.y * sin(pitch));
    d.xz = float2(d.x * cos(yaw) + d.z * sin(yaw), d.z * cos(yaw) - d.x * sin(yaw));
}

float3 snowOrRock(float3 p, float3 n, float far, int which, out float white)
{
    float k = which == 0 ? 1 : 0.55;
    float blot = 0.80 * noise2(p.xz * 0.33 * k) + 0.55 * noise2(p.xz * 0.9 * k) + 0.28 * noise2(p.xz * 2.7 * k + 5) + 0.18 * noise2(p.xz * 8.1 * k + 9) + (far < 60 ? 0.12 * noise2(p.xz * 23 + 2) : 0);
    white = smoothstep(0.56, 0.70, n.y + blot * 0.12);
    float3 rock = lerp(float3(0.020, 0.026, 0.038), float3(0.082, 0.084, 0.092), smoothstep(-0.5, 0.7, noise2(p.xz * 1.9 * k + p.y * 0.7) + 0.5 * noise2(p.xy * 6 * k)));
    return lerp(rock, float3(0.80, 0.85, 0.92), white);
}

float3 scene(float2 p, float t)
{
    Now = t;
    float3 o, d;
    camera(p, t, o, d);
    float far = 1e5;
    int what = 0, which = 0;
    float kind = 0;

    float a = marchLand(o, d, 7, 75, 0, 210, 0.0005);
    if (a > 0) { far = a; what = 1; }
    a = marchCity(o - Dome1, d, far, 0, 230, kind);
    if (a > 0) { far = a; what = 2; }
    if (what == 0)
    {
        a = marchLand(o, d, 60, 185, 1, 170, 0.0004);
        if (a > 0) { far = a; what = 1; which = 1; }
        float k2;
        a = marchCity(o - Dome2, d, far, 1, 200, k2);
        if (a > 0) { far = a; what = 2; which = 1; kind = k2; }
    }

    float3 c;
    if (what > 0)
    {
        float3 q = o + d * far, home = which == 0 ? Dome1 : Dome2, l = q - home, n, base;
        float e = max(0.0011 * far, 0.012), white = 0, lamp = 0, shine = 0;
        if (what == 1)
        {
            float2 g = float2(landAt(q.xz + float2(e, 0), which) + grit(q.xz + float2(e, 0), far) - landAt(q.xz - float2(e, 0), which) - grit(q.xz - float2(e, 0), far),
                              landAt(q.xz + float2(0, e), which) + grit(q.xz + float2(0, e), far) - landAt(q.xz - float2(0, e), which) - grit(q.xz - float2(0, e), far));
            n = normalize(float3(-g.x, 2 * e, -g.y));
            base = snowOrRock(q, n, far, which, white);
        }
        else
        {
            float s = max(0.0006 * far, 0.006);
            n = 0;
            [loop] for (int i = 0; i < 4; i++) { float3 v = 0.5773 * (2 * float3((((i + 3) >> 1) & 1), ((i >> 1) & 1), (i & 1)) - 1); n += v * city(l + v * s, which, 1).x; }
            n = normalize(n);
            float r = length(l.xz), ang = angle(l);
            int tier = r > 10.0 ? 0 : r > 7.55 ? 1 : r > 4.75 ? 2 : r > 3.05 ? 3 : 4;
            float2 u = float2(ang * (kind == 2 ? Radius[tier] : r > 10.7 ? 12.3 : r > 8.3 ? 10.0 : r > 5.4 ? 7.55 : r > 3.6 ? 4.75 : 3.05), kind == 2 ? r : l.y);
            float3 plate = kind == 2 ? plates(l, r, ang, tier, which, 1) : float3(0, 0, 0);
            float3 h = rnd3((int2)floor(u / float2(0.33, 0.27)) + 13);
            base = lerp(float3(0.035, 0.042, 0.052), float3(0.13, 0.135, 0.14), h.x * h.x) * (0.75 + 0.5 * noise2(u * 9));
            float dirt = 0.6 * noise2(l.xz * 0.75 + which * 9) + 0.45 * noise2(l.xz * 2.3) + 0.35 * noise2(l.xz * 7.1) + 0.22 * noise2(l.xz * 21);
            white = smoothstep(0.52, 0.80, n.y + dirt * 0.42 - (kind == 2 ? 0 : 0.08)) * (kind == 4 ? 0 : 1);
            if (kind == 2)
            {
                base = lerp(lerp(float3(0.050, 0.060, 0.075), float3(0.17, 0.18, 0.20), h.y), float3(0.030, 0.036, 0.046), max(plate.y, plate.z * 0.7));
                white *= smoothstep(-0.75, -0.30, dirt) * (1 - 0.92 * plate.y) * (1 - 0.85 * plate.z);
            }
            base = lerp(base, float3(0.78, 0.83, 0.90), white * 0.93);
            shine = (1 - white) * 0.5;
            // windows
            if (n.y < 0.45 && kind != 4)
            {
                float2 w = u / float2(0.092, 0.066);
                int2 id = (int2)floor(w);
                float2 f = abs(frac(w) - 0.5);
                float3 z = rnd3(id + 7);
                float busy = smoothstep(0.50, 0.92, 0.5 + 0.6 * noise2(u * float2(0.42, 0.9) + which * 5) + 0.5 * noise2(u * 1.7));
                lamp = step(f.x, 0.33) * step(f.y, 0.27) * step(z.x, 0.50 * busy) * (0.25 + 2.0 * z.y * z.y * z.y) * (0.92 + 0.08 * wave(t, 2 + (int)(z.z * 5), z.x));
            }
        }
        float sun = sunAt(q + n * (0.012 + 0.0008 * far), which, 26), sky = corners(q, n, which), face = saturate(dot(n, Sun));
        float3 view = -d, half_ = normalize(Sun + view);
        c = base * SunLight * 0.40 * face * sun;
        c += base * (float3(0.120, 0.195, 0.315) * (0.62 + 0.38 * n.y) + float3(0.07, 0.07, 0.07) * saturate(0.5 - 0.5 * n.y)) * sky;
        c += white * float3(0.05, 0.09, 0.16) * pow(1 - saturate(dot(n, view)), 3) * sky;
        c += SunLight * (shine * 0.35 * pow(saturate(dot(n, half_)), 40) + white * 0.05 * pow(saturate(dot(n, half_)), 12)) * sun;
        c += lerp(float3(1.0, 0.50, 0.17), float3(1.0, 0.72, 0.38), rnd((int2)floor(q.xy * 9))) * lamp * 3.4;
        c = hazeOver(c, far, d);
    }
    else
    {
        c = skyAt(d);
        // thin high cloud
        if (d.y > -0.12)
        {
            float2 u = d.xz / (d.y + 0.30);
            float s = drift(mul(turn(0.5), u) * float2(0.8, 3.2) + 0.7 * fbm(u * 1.6 + 2, 4), float2(0.12, 0), t, 6);
            c += float3(0.30, 0.38, 0.46) * smoothstep(-0.02, 0.75, s) * 0.55 * smoothstep(-0.12, 0.05, d.y) * smoothstep(0.35, -0.5, d.x);
        }
        c = planet(c, d);
        float s = (Floor - o.y) / d.y;
        if (d.y < 0)
        {
            float3 q = o + d * s;
            float r = length(q.xz - Middle);
            if (r < Rim) { far = s; c = plain(q, d, s); }
            else c = lerp(c, lerp(float3(0.125, 0.210, 0.325), float3(0.016, 0.038, 0.068), smoothstep(-0.17, 0.12, d.x)), 0.75 * smoothstep(0.01, -0.07, d.y));
        }
        // the towers along its edge
        [loop] for (int i = 0; i < 3; i++)
        {
            float R = Rim - 2 - i * 5;
            float2 e = o.xz - Middle;
            float A = dot(d.xz, d.xz), B = dot(e, d.xz), C = dot(e, e) - R * R, D = B * B - A * C;
            if (D < 0) continue;
            float s2 = (-B + sqrt(D)) / A;
            float3 q = o + d * s2;
            float u = atan2(q.z - Middle.y, q.x - Middle.x) * R / (1.1 + 0.5 * i), y = q.y - Floor;
            float h = 3.4 * pow(rnd((int)floor(u) + i * 5000), 6) + 1.0 * rnd((int)floor(u / 3) + i * 9000);
            if (y > 0 && y < h && frac(u) > 0.18)
            {
                c = lerp(float3(0.030, 0.050, 0.080), float3(0.08, 0.12, 0.17), rnd((int)floor(u) + 77));
                c += float3(1.0, 0.45, 0.17) * 2.6 * step(0.80, rnd(int2((int)floor(u * 3), (int)floor(y * 3)))) * step(y, 2.2);
                c = hazeOver(c, s2, d);
                far = s2;
            }
        }
    }

    // ships
    float3 got = 0;
    float was = far, open_ = far;
    [loop] for (int i = 0; i < 26; i++) // they follow the rings, each taking the next one's place
    {
        int lane = i < 12 ? 0 : i < 20 ? 1 : 2, n = lane == 0 ? 20 : lane == 1 ? 16 : 14;
        int k = i - (lane == 0 ? 0 : lane == 1 ? 12 : 20);
        float g = TAU * ((k + t * (lane == 1 ? -1 : 1)) / n) - 0.9, R = lane == 0 ? 118 : lane == 1 ? 168 : 196;
        float3 at = float3(Middle.x + R * cos(g), (lane == 0 ? -60 : lane == 1 ? -52 : -34) + 5 * sin(g * 3 + lane), Middle.y + R * sin(g));
        ship(o, d, at, lane == 0 ? 1.7 : lane == 1 ? 1.7 : 2.2, open_, got);
    }
    [loop] for (int j = 0; j < 9; j++) // and some hang in the sky
    {
        float3 r = rnd3(int2(j, 4100)), r2 = rnd3(int2(j, 4200));
        float z = 210 + 420 * r.z;
        float3 at = float3((r.x * 1.7 - 0.72) * z * 0.62, (r.y * 0.30 - 0.055) * z, z);
        at.xy += float2(cos(TAU * (t + r2.x)), 0.25 * sin(TAU * (t + r2.x))) * z * 0.018;
        ship(o, d, at, 2.4 + 3.4 * r2.y, open_, got);
    }
    if (open_ < was) { far = open_; c = got; }
    // the carrier over the edge of the plain
    {
        float3 at = float3(27 - 14 * cos(TAU * t), -40 + 3 * cos(TAU * t) + 0.5 * sin(TAU * t), 181 + 9.5 * cos(TAU * t) + 9 * sin(TAU * t)), e = o - at;
        float b = dot(e, d);
        if (dot(e, e) - b * b < 90)
        {
            float s = max(0, -b - 10), end = -b + 10;
            [loop] for (int i = 0; i < 70 && s < end; i++)
            {
                float h = carrier(e + d * s);
                if (h < 0.03)
                {
                    if (s < far)
                    {
                        float3 q = e + d * s, n = 0;
                        [loop] for (int k = 0; k < 4; k++) { float3 v = 0.5773 * (2 * float3((((k + 3) >> 1) & 1), ((k >> 1) & 1), (k & 1)) - 1); n += v * carrier(q + v * 0.07); }
                        far = s;
                        c = metal(normalize(n), d, float3(0.55, 0.62, 0.68));
                        c += float3(0.75, 0.9, 1.0) * 1.3 * step(8.6, length(q.xz)) ;
                        c = hazeOver(c, s, d);
                    }
                    break;
                }
                s += max(h, 0.05);
            }
        }
    }
    return throughClouds(c, o, d, far);
}
