#define GLOW 0.20
// Night over the roofs: ink-grey mountains, a huge moon, a swordsman on the ridge.
static const float2 Moon = float2(0.30, 0.13);
static const float2 man_[53] = { float2(0,.985), float2(.03,.975), float2(.042,.945), float2(.036,.91), float2(.02,.885), float2(.06,.865), float2(.10,.845), float2(.118,.80), float2(.135,.72), float2(.165,.64), float2(.197,.585), float2(.187,.562), float2(.16,.57), float2(.12,.64), float2(.095,.70), float2(.075,.62), float2(.085,.50), float2(.12,.36), float2(.15,.22), float2(.168,.10), float2(.13,.085), float2(.10,.14), float2(.085,.07), float2(.08,0), float2(.03,0), float2(.03,.10), float2(.005,.17), float2(-.03,.09), float2(-.05,0), float2(-.10,0), float2(-.085,.08), float2(-.10,.15), float2(-.15,.10), float2(-.20,.11), float2(-.25,.16), float2(-.18,.26), float2(-.125,.40), float2(-.085,.52), float2(-.075,.62), float2(-.095,.72), float2(-.125,.64), float2(-.145,.56), float2(-.17,.55), float2(-.178,.575), float2(-.155,.66), float2(-.135,.76), float2(-.115,.82), float2(-.095,.85), float2(-.05,.868), float2(-.02,.885), float2(-.036,.91), float2(-.042,.945), float2(-.03,.975) };
SHAPE(man, 53)

float ribbon(float2 p, float2 at, float2 way, float len, float thick, float t, int beats, float seed)
{
    float d = 9;
    float2 a = at;
    [loop] for (int i = 1; i <= 16; i++)
    {
        float k = i / 16.0;
        float2 b = at + way * len * k + float2(0.02, 0.10) * len * k * (wave(t, beats, seed - k * 0.95) + 0.45 * wave(t, beats * 2 + 1, seed * 2 - k * 1.8)) * 1.2;
        d = min(d, bone(p, a, b, thick * (1 - 0.35 * k), thick * (1 - 0.35 * (k + 0.06))).x);
        a = b;
    }
    return d;
}

float pillar(float x, int seed) // steep mountains like needles
{
    float h = 0;
    [loop] for (int i = 0; i < 9; i++)
    {
        float3 r = rnd3(int2(i, seed));
        float c = lerp(-2.0, 2.0, (i + r.x) / 9), w = 0.10 + 0.16 * r.y;
        float e = (x - c) / w;
        h = max(h, (0.35 + 0.65 * r.z) * exp(-pow(abs(e), 3.2)) * (1 + 0.10 * noise1(x * 17 + seed)));
    }
    return h + 0.03 * noise1(x * 31 + seed) + 0.012 * noise1(x * 90);
}

float roof(float2 p, float2 mid, float w, float h, out float2 at) // a sweeping roof with turned-up ends
{
    float2 q = p - mid;
    float x = abs(q.x) / w;
    float ridge = 0.05 * h * pow(sat(x * 1.9), 6) , eave = -h * (1 - 0.42 * pow(sat(x), 5));
    float half_ = lerp(0.52, 1.04, pow(sat(-q.y / h), 1.7)) * w;
    at = float2(q.x / half_, q.y / h);
    return max(max(q.y - ridge - 0.02 * h, eave - q.y), abs(q.x) - half_ - 0.05 * w * smoothstep(-0.75 * h, -0.55 * h, q.y) * 0);
}

float3 heaven(float2 p, float t)
{
    float d = length(p - Moon);
    float3 c = lerp(float3(0.115, 0.150, 0.180), float3(0.016, 0.026, 0.045), smoothstep(-0.4, 1.0, p.y));
    c += float3(0.42, 0.50, 0.56) * (0.42 * exp(-max(d - 0.42, 0) * 3.0) + 0.05 * exp(-max(d - 0.42, 0) * 0.9));
    float2 m = (p - Moon) / 0.42;
    float sea = fbm(m * 1.7 + 11, 6), pits = fbm(m * 6 + 3, 4);
    float3 face = float3(1.55, 1.52, 1.38) * (0.80 - 0.42 * smoothstep(-0.05, 0.42, sea) + 0.24 * pits) * (1 - 0.30 * dot(m, m));
    c = lerp(c, face, smoothstep(0.422, 0.417, d));
    // thin clouds slide across
    float n = drift(float2(p.x * 0.75, p.y * 3.4) + 3, float2(1.1, 0), t, 6) + 0.10 * sin(p.x * 2 + 1);
    float cover = smoothstep(-0.06, 0.40, n) * smoothstep(0.98, 0.25, p.y);
    c = lerp(c, lerp(float3(0.055, 0.075, 0.095), float3(0.62, 0.68, 0.70), exp(-d * 2.1)), cover * 0.80);
    return c;
}

float pine(float2 p, float t, out float edge) // a branch reaching in from the side, clusters of needles on it
{
    static const float2 limb[6] = { float2(0, 0), float2(0.26, -0.06), float2(0.48, -0.03), float2(0.70, -0.13), float2(0.90, -0.12), float2(1.06, -0.21) };
    float d = 9;
    edge = 0;
    p.y -= 0.012 * p.x * (wave(t, 2, 0) + 0.5 * wave(t, 5, 0.2)) + 0.010 * noise2(p * 14);
    [loop] for (int i = 0; i < 5; i++) d = min(d, bone(p, limb[i], limb[i + 1], 0.030 - 0.005 * i, 0.025 - 0.005 * i).x);
    [loop] for (int k = 0; k < 15; k++)
    {
        float3 r = rnd3(int2(k, 41));
        float at = 0.35 + 4.6 * (k + 0.5 * r.x) / 15;
        int n = min((int)at, 4);
        float2 root = lerp(limb[n], limb[n + 1], at - n), tip = root + float2(0.05 + 0.10 * r.y, (r.z > 0.36 ? 1 : -0.7) * (0.05 + 0.11 * r.x));
        float twig = bone(p, root, tip, 0.0075, 0.0045).x;
        if (twig < d) { d = twig; edge = 0; }
        float2 q = p - tip - float2(0.01, 0.012);
        q.y *= 1.35;
        float l = length(q), big = 0.105 + 0.050 * r.x;
        if (l > big) continue;
        float a = atan2(q.y, q.x) / TAU * 74 + 4 * r.y + 0.35 * wave(t, 6, r.x);
        int id = (int)floor(a);
        float s = rnd(int2(id, k + 60)), reach = big * (0.62 + 0.38 * s) * (q.y > -0.012 ? 1 : 0.52);
        float needle = (abs(frac(a) - 0.5) - 0.26 * (1 - 0.55 * l / big)) * TAU * l / 74;
        needle = max(needle, l - reach);
        if (needle < d) { d = needle; edge = smoothstep(-0.2, 0.9, q.y / big) * smoothstep(0.10, 0.75, l / big); }
    }
    return d;
}

float3 scene(float2 p, float t)
{
    float3 c = heaven(p, t);
    // crows
    [loop] for (int i = 0; i < 11; i++)
    {
        float3 r = rnd3(int2(i, 15));
        float2 at = float2(lerp(2.1, -2.1, frac(t + r.x * 0.35 + 0.2)), 0.36 + 0.34 * r.y + 0.05 * wave(t, 2, r.z));
        float2 q = (p - at) / (0.036 + 0.022 * r.z);
        float beat = 0.5 + 0.5 * wave(t, 26 + (int)(r.x * 9), r.y), bend = lerp(-0.18, 0.42, beat);
        q.x = abs(q.x);
        c *= 1 - 0.92 * smoothstep(0.085, 0.04, min(seg(q, 0, float2(0.26, bend * 0.55)), seg(q, float2(0.26, bend * 0.55), float2(0.55, bend * 0.25)) + 0.012));
    }
    [loop] for (int k = 0; k < 4; k++)
    {
        float f = k / 3.0, high = lerp(-0.42, -0.86, f) + pillar(p.x * (1 - 0.18 * f) + k * 0.7, 30 + k) * lerp(0.92, 0.60, f) * lerp(0.42, 1, smoothstep(0.12, 0.80, abs(p.x - Moon.x))), d = p.y - high;
        float3 col = lerp(float3(0.115, 0.150, 0.178), float3(0.012, 0.020, 0.030), pow(f, 0.7));
        col *= 0.88 + 0.32 * noise2(float2(p.x * 26 + 2 * noise2(p * 5), p.y * 5));
        float mist = drift(float2(p.x * 1.1 + k * 6.1, p.y * 2.7), float2(0.6 * (k % 2 ? 1 : -1), 0), t, 5);
        col = lerp(col, float3(0.24, 0.30, 0.34) * lerp(1, 0.42, f), sat(smoothstep(0.02, 0.62, -d + mist * 0.30) * 1.05));
        c = lerp(c, col, smoothstep(0.003, -0.003, d));
    }
    // roofs further down
    float2 at;
    [loop] for (int j = 0; j < 3; j++)
    {
        float2 mid = j == 0 ? float2(-1.32, -0.34) : j == 1 ? float2(1.42, -0.47) : float2(-1.32, -0.62);
        float w = j == 2 ? 0.62 : 0.44, h = j == 2 ? 0.20 : 0.15;
        float d = roof(p, mid, w, h, at);
        float wall = max(abs(p.x - mid.x) - w * 0.62, abs(p.y - mid.y + h + 0.12) - 0.14);
        float3 dark = float3(0.012, 0.019, 0.027) * (1 + j * -0.15);
        float2 win = float2((frac((p.x - mid.x) / 0.115) - 0.5) * 0.115, p.y - mid.y + h + 0.075);
        float glow = step(max(abs(win.x) - 0.034, abs(win.y) - 0.040), 0) * step(0.3, rnd(int2((int)floor((p.x - mid.x) / 0.115), j))) * (0.4 + 0.6 * step(0.09, frac(win.x * 60 + 0.5)));
        c = lerp(c, dark * 0.7 + float3(1.5, 0.62, 0.16) * glow * 0.55 * (0.9 + 0.1 * wave(t, 9 + j, 0.2)), smoothstep(0.002, -0.002, wall));
        float tile = 0.5 + 0.5 * cos(at.x * w * 260);
        c = lerp(c, dark + float3(0.10, 0.13, 0.15) * tile * smoothstep(-1, 0.1, at.y) * 0.45, smoothstep(0.002, -0.002, d));
        c += float3(1.2, 0.45, 0.12) * 0.030 * exp(-length(p - mid + float2(0, h + 0.1)) * 6);
    }
    float haze = drift(float2(p.x * 0.9, p.y * 2.2) + 7, float2(0.8, 0), t, 5);
    c = lerp(c, float3(0.20, 0.25, 0.285), sat(0.55 + haze) * exp(-sq((p.y + 0.62) * 3.0)) * 0.62);

    // the roof he stands on
    float2 mid = float2(0.18, -0.555);
    float d = roof(p, mid, 1.22, 0.62, at);
    float3 n = float3(0, 0.6, 0.8);
    float run = p.x - mid.x, curve = at.x * 1.22 * 24;
    float ribs = cos(curve * TAU * 0.5), row = frac(at.y * 13 - 0.12 * ribs);
    float3 tiles = float3(0.007, 0.011, 0.016) + float3(0.155, 0.185, 0.205) * pow(sat(0.5 + 0.5 * ribs), 3) * (0.25 + 0.75 * smoothstep(0.0, 0.85, row)) * exp(-abs(p.x - Moon.x) * 0.95) * smoothstep(-1.15, 0.05, at.y);
    tiles *= 0.75 + 0.5 * rnd(int2((int)floor(curve * 0.5), (int)floor(at.y * 13)));
    tiles += float3(0.10, 0.13, 0.15) * pow(sat(0.5 + 0.5 * ribs), 14) * exp(-abs(p.x - Moon.x) * 1.4);
    c = lerp(c, tiles, smoothstep(0.002, -0.002, d));
    float beam = max(abs(p.y - mid.y - 0.018 - 0.030 * pow(sat(abs(run) / 0.64), 6)) - 0.022, abs(run) - 0.655);
    beam = min(beam, min(length((float2(abs(run), p.y) - float2(0.665, mid.y + 0.075)) * float2(1, 0.72)) - 0.034, bone(float2(abs(run), p.y), float2(0.66, mid.y + 0.09), float2(0.72, mid.y + 0.150), 0.016, 0.003).x));
    c = lerp(c, float3(0.006, 0.010, 0.014) + float3(0.38, 0.43, 0.45) * smoothstep(-0.007, -0.001, beam) * smoothstep(mid.y + 0.012, mid.y + 0.045, p.y) * exp(-abs(p.x - Moon.x) * 1.2), smoothstep(0.002, -0.002, beam));

    // the swordsman
    float2 u = (p - float2(0.22, mid.y + 0.036)) / 0.64, v = u;
    float low = sat((0.52 - v.y) * 2.1);
    v.x += low * low * (0.035 * wave(t, 5, v.y * 0.55) + 0.020 * wave(t, 9, v.y * 1.1 + v.x) + 0.02);
    float m = man(v);
    m = min(m, length(u - float2(-0.012, 1.008)) - 0.021);
    m = min(m, ribbon(u, float2(-0.012, 0.992), float2(-0.93, -0.36), 0.40, 0.017, t, 6, 0.4));           // hair
    m = min(m, min(bone(u, float2(0.150, 0.655), float2(0.62, 0.17), 0.0095, 0.0035).x, bone(u, float2(0.168, 0.555), float2(0.232, 0.612), 0.010, 0.010).x));   // the sword
    m *= 0.64;
    float s = min(ribbon(u, float2(-0.02, 0.868), float2(-0.98, 0.16), 0.92, 0.024, t, 5, 0), ribbon(u, float2(-0.02, 0.855), float2(-0.98, -0.02), 0.70, 0.019, t, 6, 0.33)) * 0.64;
    c = lerp(c, float3(0.42, 0.016, 0.018) * (0.65 + 0.6 * smoothstep(0.35, -0.6, u.x)) , smoothstep(0.002, -0.002, s));
    c = lerp(c, float3(0.004, 0.006, 0.009) + float3(0.55, 0.62, 0.64) * smoothstep(-0.0060, -0.0005, m) * 0.42, smoothstep(0.0018, -0.0018, m));
    // lanterns under the ends of the roof
    [loop] for (int side = -1; side <= 1; side += 2)
    {
        float2 hook = float2(mid.x + side * 0.700, mid.y + 0.070);
        float swing = 0.10 * wave(t, 3, side * 0.2) + 0.05 * wave(t, 5, 0.3);
        float2 q = mul(turn(swing), p - hook);
        float body = length(float2(q.x, max(abs(q.y + 0.150) - 0.022, 0)) * float2(0.92, 1.25)) - 0.036, cord = max(abs(q.x) - 0.0013, max(q.y, -q.y - 0.110)), tail = max(abs(q.x) - 0.0045, abs(q.y + 0.232) - 0.030);
        float cap = max(abs(q.x) - 0.021, abs(abs(q.y + 0.150) - 0.054) - 0.0055), flick = 0.92 + 0.08 * noise3(float3(side + 3.5, 0.5, t * 60), 60);
        c += float3(1.35, 0.30, 0.06) * 0.42 * flick * exp(-length(q + float2(0, 0.15)) * 7.5);
        c = lerp(c, float3(3.4, 0.62, 0.10) * flick * (0.45 + 0.75 * exp(-sq(q.x / 0.021))) * (0.72 + 0.28 * smoothstep(-0.6, 0.6, cos(q.x * 330))), smoothstep(0.0018, -0.0018, body));
        c = lerp(c, float3(0.010, 0.007, 0.007), smoothstep(0.0014, -0.0014, min(cap, cord)));
        c = lerp(c, float3(0.70, 0.07, 0.03), smoothstep(0.0014, -0.0014, tail));
    }
    float lit;
    float br = pine((p - float2(-1.86, 0.80)) / 1.05, t, lit) * 1.05;
    c = lerp(c, float3(0.007, 0.012, 0.016) + float3(0.040, 0.056, 0.064) * lit, smoothstep(0.0022, -0.0022, br));
    c = leaf(c, p, t, 0.36, float3(0.30, 0.012, 0.012), float3(0.95, 0.10, 0.045), 0.95);
    return c * 1.35;
}
