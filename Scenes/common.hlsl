// What all the scenes share. A scene is one function:
//     float3 scene(float2 p, float t)
// p: x from -1.78 to 1.78 on a 16:9 screen, y from -1 (bottom) to 1 (top). t: 0 to 1, and 1 has to look exactly like 0.
// Something soft that takes long to work out can be drawn small beforehand:
//     #define PRE 1 (or 2)     float3 pre(int which, float2 p, float t)
// and read with early(which, p).
cbuffer Numbers : register(b0) { float2 Res; float2 Texel; float Phase; float Seconds; float Frame; float Samples; float Gain; float Wide; float PicWide; float Lod; float4 Fx0, Fx1, Fx2, Fx3, Fx4; };

static int Look; static float2 Spot; // which look at which pixel this is

Texture2D A : register(t0);
Texture2D B : register(t1);
SamplerState Soft : register(s0);
SamplerState Round : register(s1); // goes on from the other side
static const float Margin = 1.1;
float3 early(int which, float2 p) { p = float2(p.x / Wide, -p.y) / Margin * 0.5 + 0.5; return which == 0 ? A.SampleLevel(Soft, p, 0).rgb : B.SampleLevel(Soft, p, 0).rgb; }

static const float PI = 3.14159265, TAU = 6.28318531;

uint H(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
uint H(int2 p) { return H(asuint(p.x) + H(asuint(p.y) + 0x9e3779b9u)); }
uint H(int3 p) { return H(asuint(p.x) + H(asuint(p.y) + H(asuint(p.z) + 0x51ed270bu))); }
float U(uint h) { return (h >> 8) * (1.0 / 16777216.0); }
float rnd(int n) { return U(H(asuint(n))); }
float rnd(int2 n) { return U(H(n)); }
float2 rnd2(int2 n) { uint h = H(n); return float2(U(h), U(H(h + 1u))); }
float3 rnd3(int2 n) { uint h = H(n); return float3(U(h), U(H(h + 1u)), U(H(h + 2u))); }
int wrap(int a, int n) { int r = a % n; return r < 0 ? r + n : r; }

float sq(float x) { return x * x; }
float pick(float3 v, int i) { return i == 0 ? v.x : i == 1 ? v.y : v.z; }
float sat(float x) { return saturate(x); }
float2x2 turn(float a) { float s = sin(a), c = cos(a); return float2x2(c, -s, s, c); }
float wave(float t, int n, float at) { return sin(TAU * (n * t + at)); }          // n whole swings per loop
float3 hue(float h) { return saturate(abs(frac(h + float3(0, 2.0 / 3, 1.0 / 3)) * 6 - 3) - 1); }

float noise1(float x) { float i = floor(x), f = x - i; f = f * f * (3 - 2 * f); return lerp(rnd((int)i), rnd((int)i + 1), f); }

float2 dir2(int2 i) { float a = TAU * rnd(i); return float2(cos(a), sin(a)); }
float noise2(float2 p) // -1..1
{
    float2 i = floor(p), f = p - i, u = f * f * f * (f * (f * 6 - 15) + 10);
    int2 k = (int2)i;
    return 1.4 * lerp(lerp(dot(dir2(k), f), dot(dir2(k + int2(1, 0)), f - float2(1, 0)), u.x),
                      lerp(dot(dir2(k + int2(0, 1)), f - float2(0, 1)), dot(dir2(k + 1), f - 1), u.x), u.y);
}
float3 dir3(int3 i) { uint h = H(i); return float3(U(h), U(H(h + 1u)), U(H(h + 2u))) * 2 - 1; }
float corner(int3 k, float3 f, int3 o, int loop) { return dot(dir3(int3(k.xy + o.xy, wrap(k.z + o.z, loop))), f - o); }
float noise3(float3 p, int loop) // the same again after `loop` steps in z
{
    float3 i = floor(p), f = p - i, u = f * f * f * (f * (f * 6 - 15) + 10);
    int3 k = (int3)i;
    return 1.1 * lerp(
        lerp(lerp(corner(k, f, int3(0, 0, 0), loop), corner(k, f, int3(1, 0, 0), loop), u.x), lerp(corner(k, f, int3(0, 1, 0), loop), corner(k, f, int3(1, 1, 0), loop), u.x), u.y),
        lerp(lerp(corner(k, f, int3(0, 0, 1), loop), corner(k, f, int3(1, 0, 1), loop), u.x), lerp(corner(k, f, int3(0, 1, 1), loop), corner(k, f, int3(1, 1, 1), loop), u.x), u.y), u.z);
}
static const float2x2 Twist = float2x2(1.6, 1.2, -1.2, 1.6);
float fbm(float2 p, int octaves) { float s = 0, a = 0.5; [loop] for (int i = 0; i < octaves; i++) { s += a * noise2(p); p = mul(Twist, p) + 17.3; a *= 0.5; } return s; }
// Changes shape while t goes round; `loop` = how much.
float fbmt(float2 p, float t, int loop, int octaves) { float s = 0, a = 0.5; [loop] for (int i = 0; i < octaves; i++) { s += a * noise3(float3(p, t * loop), loop); p = mul(Twist, p) + 17.3; a *= 0.5; if (i % 2 == 1) loop *= 2; } return s; }
// Drifts by v in one loop and is back without a jump: two copies, one fading into the other.
float drift(float2 p, float2 v, float t, int octaves) { float a = fbm(p - v * t, octaves), b = fbm(p - v * (t - 1), octaves); return lerp(a, b, t) / sqrt(t * t + (1 - t) * (1 - t)); }

float box(float2 p, float2 half_) { float2 d = abs(p) - half_; return length(max(d, 0)) + min(max(d.x, d.y), 0); }
float seg(float2 p, float2 a, float2 b) { float2 q = p - a, d = b - a; return length(q - d * saturate(dot(q, d) / dot(d, d))); }

float2 bone(float2 p, float2 a, float2 b, float r0, float r1) { float2 q = p - a, d = b - a; float k = saturate(dot(q, d) / dot(d, d)); return float2(length(q - d * k) - lerp(r0, r1, k), k); }
float blend(float a, float b, float k) { float h = max(k - abs(a - b), 0) / k; return min(a, b) - h * h * k * 0.25; }
// The outline of a figure: distance to it, below 0 inside.
#define SHAPE(name, N) float name(float2 p) { float d = 1e9; bool in_ = false; [loop] for (int i = 0, j = N - 1; i < N; j = i++) { float2 a = name##_[i], b = name##_[j], e = b - a, w = p - a; float2 q = w - e * saturate(dot(w, e) / dot(e, e)); d = min(d, dot(q, q)); if ((a.y > p.y) != (b.y > p.y) && p.x < e.x * (p.y - a.y) / e.y + a.x) in_ = !in_; } return in_ ? -sqrt(d) : sqrt(d); }

// Blades of grass on a line at height `ground`: below 0 inside.
float tufts(float2 p, float ground, float w, float tall, int seed, float t, float wind)
{
    float d = 9;
    int k = (int)floor(p.x / w);
    if (p.y > ground + tall * 1.35 || p.y < ground - 0.03) return d;
    [loop] for (int g = -5; g <= 5; g++)
    {
        int id = k + g;
        float3 r = rnd3(int2(id, seed));
        float clump = smoothstep(0.38, 0.80, noise1(id * w * 6.5 + seed)), h = tall * (0.30 + 0.95 * r.x * r.x) * clump, y = (p.y - ground) / max(h, 1e-3);
        if (y > 1 || clump <= 0) continue;
        d = min(d, abs(p.x - (id + r.y) * w - ((r.z - 0.5) * 1.1 + wind * (0.35 + 0.65 * wave(t, 3, p.x * 0.5) * 0.6 + 0.16 * wave(t, 8, r.y))) * h * y * abs(y)) - w * 0.20 * (1 - y));
    }
    return d;
}

// Specks in the air, one per cell: the way from the nearest one; r = its own three numbers. rows > 0 falls, < 0 rises.
float2 fleck(float2 p, float t, float lean, float cell, int rows, int seed, out float3 r)
{
    float2 q = mul(turn(lean), p) / cell;
    int c = (int)floor(q.x);
    float sh = rnd(int2(c, seed));
    int n = abs(rows) + (int)(sh * 3);
    float y = q.y + t * n * sign(rows) + sh * 17;
    int k = (int)floor(y);
    r = rnd3(int2(c + seed * 131, wrap(k, n)));
    float2 d = float2(q.x - c, y - k) - 0.5 - 0.5 * (r.xy - 0.5);
    d.x -= 0.13 * wave(t, 3 + (int)(r.z * 5), r.x);
    return d * cell;
}
float3 leaf(float3 l, float2 p, float t, float many, float3 dark, float3 light, float lean) // leaves blown past, tumbling
{
    [loop] for (int i = 0; i < 4; i++)
    {
        float3 r;
        float far = 1 + i * 0.55;
        float2 d = fleck(p + 0.03 * float2(wave(t, 4, p.y * 0.7), 0), t, lean, 0.52 / far, 3 + i, 60 + i, r);
        if (r.z > many) continue;
        float roll = TAU * (t * (6 + (int)(r.x * 9)) + r.y);
        d = mul(turn(roll * 0.5 * (r.y > 0.5 ? 1 : -1)), d);
        float size = (0.011 + 0.020 * r.x * r.x) / (0.6 + 0.5 * far), e = length(d / float2(size, size * (0.20 + 0.34 * abs(sin(roll)))));
        l = lerp(l, lerp(dark, light, r.y) * (0.45 + 0.55 * abs(cos(roll))), smoothstep(1.15, 0.80, e));
    }
    return l;
}
float3 sparks(float2 p, float t, float2 from, float wide, float many) // rise from a fire
{
    float3 l = 0;
    float2 q = p + 0.05 * float2(noise3(float3(p * 1.7, t * 9), 9), 0.4 * noise3(float3(p * 1.7 + 8, t * 9), 9));
    [loop] for (int i = 0; i < 6; i++)
    {
        float3 r;
        float far = 1 + i * 0.42;
        float2 d = fleck(q, t, -0.20 + 0.09 * i, 0.30 / far, -(9 + 4 * i), 40 + i, r);
        float2 s = (p - from) / float2(wide * (0.35 + max(0, p.y - from.y) * 0.9), 1.35);
        float size = (0.0018 + 0.0048 * r.x * r.x * r.x) / (0.75 + 0.2 * far), on = step(r.z, many * exp(-dot(s, s))) * (0.55 + 0.45 * wave(t, 30 + (int)(r.y * 40), r.x)), e = length(d * float2(1, 0.62));
        l += float3(5.5, 1.55, 0.28) * on * (smoothstep(size, size * 0.3, e) + 0.055 * exp(-e / (size * 3.2)) * sq(sat(1 - length(d) / (0.036 / far))));
    }
    return l;
}

// Falling rain in front of everything: brightness. `heavy` 0..1.
float rain(float2 p, float t, float heavy, float slant)
{
    float all = 0;
    [loop] for (int l = 0; l < 5; l++)
    {
        float far = 1 + l * 0.75;
        float2 q = p;
        q.x += q.y * slant * (1 + 0.1 * l);
        q.x *= 11 * far;
        int column = (int)floor(q.x) + l * 1000;
        float shift = rnd(column * 3 + 1);
        int fall = (int)round(Seconds * 60 / 16.0 * (1.35 - 0.12 * l) + shift * 6);      // rows per loop
        float y = q.y * (0.62 * far) + t * fall + shift * 37;
        int row = (int)floor(y);
        float3 r = rnd3(int2(column, wrap(row, fall) + 77));
        float f = frac(y), x = frac(q.x) - 0.15 - 0.7 * r.x;
        float len = 0.22 + 0.3 * r.y;
        float body = smoothstep(0, len * 0.25, f) * smoothstep(len, len * 0.4, f);
        all += body * exp(-sq(x * 26 / (0.6 + 0.3 * far))) * step(r.z, heavy) * (0.35 + 0.65 * r.y) / (0.7 + 0.4 * l);
    }
    return all;
}
