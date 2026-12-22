#define GLOW 0.24
// The end of a day in dry country: buttes, dust, a rider on the ridge.
static const float2 Sun = float2(-0.38, 0.02);
static const float2 horse_[75] = { float2(1.02,1.02), float2(1.055,1.065), float2(1.035,1.125), float2(.975,1.20), float2(.915,1.29), float2(.895,1.335), float2(.89,1.395), float2(.86,1.335), float2(.80,1.31), float2(.70,1.215), float2(.58,1.075), float2(.47,.99), float2(.30,.945), float2(.10,.935), float2(-.08,.972), float2(-.20,.93), float2(-.27,.84), float2(-.295,.70), float2(-.27,.58), float2(-.305,.46), float2(-.285,.36), float2(-.25,.20), float2(-.262,.08), float2(-.255,0), float2(-.165,0), float2(-.18,.07), float2(-.195,.22), float2(-.205,.36), float2(-.16,.46), float2(-.10,.56), float2(-.075,.48), float2(-.095,.38), float2(-.065,.22), float2(-.08,.06), float2(-.07,0), float2(.02,0), float2(.0,.07), float2(-.012,.22), float2(-.015,.38), float2(.02,.50), float2(.06,.555), float2(.16,.535), float2(.28,.53), float2(.40,.55), float2(.425,.45), float2(.412,.30), float2(.42,.08), float2(.41,0), float2(.50,0), float2(.488,.07), float2(.478,.30), float2(.50,.44), float2(.522,.50), float2(.535,.42), float2(.545,.30), float2(.565,.08), float2(.558,0), float2(.645,0), float2(.628,.07), float2(.605,.30), float2(.605,.46), float2(.635,.60), float2(.665,.72), float2(.705,.86), float2(.755,.975), float2(.79,1.055), float2(.835,1.10), float2(.865,1.085), float2(.90,1.06), float2(.94,1.03), float2(.965,1.0), float2(.985,.992), float2(1.0,.995), float2(1.01,1.005), float2(1.015,1.012) };
SHAPE(horse, 75)

float3 heaven(float2 p, float t)
{
    float y = p.y + 0.10;
    float3 c = lerp(float3(2.0, 0.78, 0.17), float3(1.15, 0.30, 0.16), smoothstep(0.02, 0.36, y));
    c = lerp(c, float3(0.36, 0.105, 0.17), smoothstep(0.25, 0.72, y));
    c = lerp(c, float3(0.055, 0.045, 0.125), smoothstep(0.55, 1.15, y));
    float d = length(p - Sun);
    float2 q = float2(p.x * 0.8 + p.y * 0.8, p.y * 4.2);
    float n = drift(q + 0.5 * noise2(q * 0.7), float2(0.45, 0.04), t, 7), n2 = drift(q + 0.5 * noise2(q * 0.7) + float2(-0.02, 0.34), float2(0.45, 0.04), t, 5);
    float3 lit = lerp(float3(0.30, 0.085, 0.13), float3(2.3, 0.85, 0.25), sat(0.30 + (n - n2) * 1.9) * exp(-d * 0.62));
    c = lerp(c, lit, smoothstep(0.0, 0.42, n) * smoothstep(0.02, 0.32, y) * 0.90);
    c += float3(2.0, 0.85, 0.20) * (0.55 * exp(-d * 2.3) + 0.50 * exp(-d * 6.5));
    c = lerp(c, float3(9.5, 6.0, 2.2), smoothstep(0.176, 0.171, d));
    return c;
}

float butte(float x, int seed) // tables of rock with steep sides
{
    float h = 0;
    [loop] for (int i = 0; i < 7; i++)
    {
        float3 r = rnd3(int2(i, seed));
        float c = lerp(-2.3, 2.3, (i + r.x) / 7), w = 0.07 + 0.22 * r.y * r.y, tall = 0.16 + 0.36 * r.z;
        float e = abs(x - c) + 0.014 * noise1(x * 60 + i) + 0.02 * noise1(x * 19 + i);
        float body = tall * (0.80 * smoothstep(w + 0.018, w, e) + 0.20 * smoothstep(w * 0.72 + 0.01, w * 0.72, e)) * (1 - 0.05 * noise1(x * 24 + i * 3));
        h = max(h, max(body, tall * 0.50 * sat(1 - (e - w) / (tall * 0.95)) * step(0, w * 9 - e)));
    }
    return h;
}

float cactus(float2 p, float h, float3 r)
{
    float d = bone(p, 0, float2(0, h), h * 0.085, h * 0.075).x;
    float a = h * (0.40 + 0.15 * r.x), b = h * (0.52 + 0.15 * r.y), w = h * 0.24;
    d = min(d, min(bone(p, float2(0, a), float2(w, a + h * 0.05), h * 0.05, h * 0.055).x, bone(p, float2(w, a + h * 0.05), float2(w, a + h * 0.34), h * 0.055, h * 0.050).x));
    return min(d, min(bone(p, float2(0, b), float2(-w * 0.9, b + h * 0.04), h * 0.05, h * 0.05).x, bone(p, float2(-w * 0.9, b + h * 0.04), float2(-w * 0.9, b + h * 0.24), h * 0.05, h * 0.046).x));
}

float rider(float2 u, float t)
{
    float nod = 0.010 * wave(t, 3, 0.1);
    float2 v = u;
    v.y -= nod * smoothstep(0.5, 1.0, u.x);
    float d = horse(v);
    // mane, tail
    [loop] for (int i = 0; i < 6; i++) { float k = i / 5.0; float2 a = lerp(float2(0.82, 1.30), float2(0.55, 1.05), k); d = min(d, bone(v, a, a + float2(-0.10 - 0.03 * wave(t, 5, k * 0.6), -0.10 + 0.02 * wave(t, 7, k)), 0.030, 0.004).x); }
    float2 a = float2(-0.235, 0.905);
    [loop] for (int j = 1; j <= 7; j++) { float k = j / 7.0; float2 b = float2(-0.235 - 0.16 * sqrt(k) - 0.055 * k * (wave(t, 4, -k * 0.5) + 0.5 * wave(t, 7, -k)), 0.905 - 0.62 * k); d = min(d, bone(u, a, b, 0.030 + 0.030 * k * (1 - k) * 4, 0.030 + 0.020 * (1 - k)).x + 0.014 * k); a = b; }
    // saddle and rider
    d = min(d, bone(u, float2(0.10, 0.975), float2(0.38, 0.985), 0.045, 0.040).x);
    float m = bone(u, float2(0.225, 1.02), float2(0.262, 1.38), 0.105, 0.118).x;
    m = blend(m, bone(u, float2(0.24, 1.02), float2(0.40, 0.84), 0.070, 0.052).x, 0.05);
    m = min(m, min(bone(u, float2(0.40, 0.84), float2(0.355, 0.60), 0.048, 0.034).x, bone(u, float2(0.345, 0.585), float2(0.435, 0.570), 0.026, 0.018).x));
    m = blend(m, bone(u, float2(0.275, 1.40), float2(0.40, 1.22), 0.050, 0.038).x, 0.03);
    m = min(m, bone(u, float2(0.40, 1.22), float2(0.555, 1.19), 0.036, 0.028).x);
    m = min(m, bone(u, float2(0.272, 1.50), float2(0.285, 1.575), 0.046, 0.058).x);
    // hat
    m = blend(m, bone(u, float2(0.110, 1.612), float2(0.285, 1.600), 0.012, 0.024).x, 0.04);
    m = blend(m, bone(u, float2(0.285, 1.600), float2(0.465, 1.602), 0.024, 0.012).x, 0.03);
    m = blend(m, bone(u, float2(0.250, 1.650), float2(0.322, 1.645), 0.066, 0.058).x, 0.03);
    // coat behind him, rifle, reins
    [loop] for (int c = 0; c < 4; c++) { float k = c / 3.0; m = min(m, bone(u, float2(0.17, 1.08), float2(0.02 - 0.07 * k - 0.028 * wave(t, 5, -k * 0.4), 0.80 + 0.17 * k + 0.02 * wave(t, 6, k * 0.5)), 0.070, 0.022).x); }
    d = min(d, m);
    d = min(d, bone(u, float2(0.06, 1.17), float2(0.40, 1.52), 0.016, 0.007).x);
    return min(d, bone(v, float2(0.555, 1.19), float2(0.96, 1.085), 0.005, 0.005).x);
}

float soil(float2 p, float ridge) // earth in low light from behind: every bump has a bright back
{
    float depth = ridge - p.y;
    float2 q = float2(p.x * 7 / (1 + depth * 1.5), log(depth + 0.06) * 6.5);
    float a = 0, w = 0.62;
    [loop] for (int i = 0; i < 4; i++) { a += w * (noise2(q) - noise2(q + float2(0, 0.24))); q = mul(Twist, q) + 5; w *= 0.66; }
    return sat(0.16 + 1.9 * a);
}

float3 scene(float2 p, float t)
{
    float3 c = heaven(p, t);
    // vultures circle
    [loop] for (int i = 0; i < 4; i++)
    {
        float3 r = rnd3(int2(i, 33));
        float a = TAU * (t * (1 + i % 2) + r.x);
        float2 q = (p - float2(0.62 + (0.24 + 0.10 * r.y) * cos(a), 0.56 + 0.05 * sin(a) + 0.10 * r.z)) / (0.040 + 0.010 * sin(a));
        q = mul(turn(0.35 * cos(a)), q);
        q.x = abs(q.x);
        float bend = 0.10 + 0.12 * pow(0.5 + 0.5 * wave(t, 9 + i, r.y), 6);
        c *= 1 - 0.85 * smoothstep(0.095, 0.045, min(seg(q, 0, float2(0.40, bend)), seg(q, float2(0.40, bend), float2(0.85, bend * 0.5))));
    }
    [loop] for (int k = 0; k < 4; k++)
    {
        float f = k / 3.0, base = lerp(-0.115, -0.34, f), high = base + butte(p.x * (1 + 0.15 * k) + k * 1.9, 70 + k) * lerp(0.62, 1.05, f) + 0.012 * noise1(p.x * 9 + k), d = p.y - high;
        float3 col = lerp(float3(1.02, 0.30, 0.145), float3(0.17, 0.035, 0.050), pow(f, 0.65));
        float bands = noise1(p.y * 46 + 0.8 * noise2(p * 3) + k * 9), cracks = noise1(p.x * 75 + k * 3 + 1.5 * noise2(p * 7));
        col *= 0.76 + 0.30 * bands + 0.22 * cracks * smoothstep(0, 0.12, p.y - base);
        float dust = drift(float2(p.x * 1.1 + k * 3.7, p.y * 3.4), float2(0.75 * (k % 2 ? 1 : -1), 0), t, 5);
        float3 air = lerp(float3(1.75, 0.62, 0.17), float3(0.62, 0.17, 0.12), sat(length(p - Sun) * 0.75));
        col = lerp(col, air * lerp(1, 0.55, f), sat(smoothstep(0.16, -0.10, p.y - base + dust * 0.13) * (0.98 - 0.42 * f)));
        c = lerp(c, col, smoothstep(0.0022, -0.0022, d));
    }
    // open ground
    float ground = -0.33 + 0.012 * noise1(p.x * 3 + 5);
    if (p.y < ground)
    {
        float near_ = (ground - p.y) / 0.67, far = 1 / (near_ + 0.05);
        float2 q = float2(p.x * far, log(near_ + 0.03) * 9);
        float3 col = lerp(float3(0.92, 0.30, 0.10), float3(0.11, 0.026, 0.030), sat(near_ * 1.9)) * (0.80 + 0.30 * noise2(q * float2(3.2, 0.9)) + 0.20 * noise2(q * float2(13, 3.1)) + 0.13 * noise2(q * float2(41, 9)));
        col += float3(1.6, 0.62, 0.15) * exp(-sq((p.x - Sun.x) / (0.16 + near_ * 0.5))) * exp(-near_ * 6.0) * 0.26;
        c = lerp(c, col, smoothstep(0, 0.012, ground - p.y));
    }
    [loop] for (int j = 0; j < 9; j++)
    {
        float3 r = rnd3(int2(j, 91));
        float z = 0.08 + 0.30 * r.y, x = lerp(-1.9, 1.9, frac(r.x + j * 0.618));
        if (abs(x - 0.72) < 0.35 && z > 0.2) continue;
        float2 q = p - float2(x, ground - z * 0.55);
        float d = r.z > 0.45 ? cactus(q, 0.10 + 0.55 * z, r) : length(q * float2(1, 1.7)) - 0.045 * (0.5 + 2 * z) + 0.016 * noise2(q * 55 + j);
        c = lerp(c, lerp(float3(0.44, 0.105, 0.075), float3(0.045, 0.012, 0.022), sat(z * 3)) + float3(1.6, 0.55, 0.12) * smoothstep(-0.006, 0, d) * 0.30 * step(0, (Sun.x - x) * q.x + 0.0), smoothstep(0.002, -0.002, d));
    }
    float blow = drift(float2(p.x * 1.5, p.y * 3.6) + 4, float2(3.4, 0), t, 5);
    c = lerp(c, float3(1.45, 0.50, 0.15), sat(blow * 1.3 + 0.28) * exp(-sq((p.y + 0.37) * 5.6)) * 0.72);

    // the ridge in front, with the rider
    float ridge = -0.70 + 0.17 * exp(-sq((p.x - 0.80) * 1.15)) + 0.022 * noise1(p.x * 6 + 2) + 0.006 * noise1(p.x * 33) - 0.10 * smoothstep(-0.2, -1.8, p.x);
    float d = p.y - ridge;
    d = min(d, tufts(p, ridge, 0.0100, 0.125, 19, t, 1.0));
    d = min(d, length((float2(p.x + 0.93, p.y - ridge - 0.012)) * float2(1, 1.5)) - 0.052 + 0.016 * noise2(p * 24));
    d = min(d, length((float2(p.x + 0.83, p.y - ridge - 0.002)) * float2(1, 1.4)) - 0.030 + 0.010 * noise2(p * 31));
    [loop] for (int g = -4; g <= 4; g++) // dry grass
    {
        int id = (int)floor(p.x / 0.012) + g;
        float3 r = rnd3(int2(id, 17));
        float clump = smoothstep(0.45, 0.8, noise1(id * 0.075));
        float h = (0.02 + 0.085 * r.x) * clump, y = (p.y - ridge) / max(h, 1e-3);
        if (y > 1 || clump <= 0) continue;
        d = min(d, abs(p.x - (id + r.y) * 0.012 - ((r.z - 0.5) * 1.1 + 0.20 * wave(t, 3, p.x * 0.5) + 0.07 * wave(t, 8, r.y)) * h * y * abs(y)) - 0.0024 * (1 - y));
    }
    float2 u = (p - float2(0.62, -0.548)) / 0.40;
    float m = 9;
    if (u.x > -0.7 && u.x < 1.3 && u.y > -0.1 && u.y < 1.9) m = rider(u, t) * 0.40;
    float dark = min(d, m);
    float3 col = float3(0.012, 0.0035, 0.007) + float3(0.30, 0.080, 0.030) * soil(p, ridge) * exp(min(0, p.y - ridge) * 6.5) * exp(-abs(p.x - Sun.x) * 0.55);
    col += float3(2.4, 0.85, 0.20) * smoothstep(-0.0065, -0.0005, dark) * (m < d ? smoothstep(0.75, -0.25, u.x - 0.25 * u.y) * 0.55 : 0.16);
    c = lerp(c, col, smoothstep(0.0018, -0.0018, dark));
    // dust in the light
    [loop] for (int s = 0; s < 4; s++)
    {
        float3 r;
        float2 e = fleck(p + 0.05 * float2(wave(t, 1, p.y * 0.3), wave(t, 2, p.x * 0.3)), t, 1.35, 0.17 + 0.09 * s, 2, 80 + s, r);
        float size = 0.0016 + 0.0046 * r.x * r.x * (1 + s * 0.5);
        c += float3(2.2, 0.95, 0.28) * step(r.y, 0.7) * sq(0.5 + 0.5 * wave(t, 2 + (int)(r.z * 5), r.x)) * 0.55 * smoothstep(size * 1.25, size * 0.55, length(e)) * exp(-length(p - Sun) * 0.9);
    }
    return c * 0.86;
}
