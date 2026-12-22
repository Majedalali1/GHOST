#define GLOW 0.24
// The sun has gone out over a dead city; one fire is left.
static const float2 Dark = float2(0.40, 0.44);
static const float2 Hearth = float2(-0.40, -0.70);

float3 heaven(float2 p, float t)
{
    float2 s = p - Dark;
    float d = length(s), y = p.y;
    float3 c = lerp(float3(0.42, 0.215, 0.095), float3(0.040, 0.032, 0.036), smoothstep(-0.35, 0.95, y));
    float2 q = float2(p.x, 1.0) / (0.70 + max(y, -0.4) * 0.55);
    float2 w = float2(noise2(q * 1.4 + 3), noise2(q * 1.4 + 9)) * 0.55;
    float n = drift(q * float2(1.3, 2.1) + w, float2(0.32, 0.06), t, 7), n2 = drift(q * float2(1.3, 2.1) + w - s / (d + 0.2) * 0.20, float2(0.32, 0.06), t, 5);
    float3 lit = lerp(float3(0.040, 0.030, 0.034), float3(1.55, 0.72, 0.27), sat(0.30 + (n - n2) * 2.0) * exp(-d * 1.05));
    c = lerp(c, lit, smoothstep(-0.10, 0.42, n) * 0.85);
    // what's left of the light: a ring, with flames that lean away from it
    float a = atan2(s.y, s.x);
    float2 dir = s / max(d, 1e-3);
    float lick = noise3(float3(dir * 2.6, t * 5), 5) + 0.55 * noise3(float3(dir * 7 + 4, t * 9), 9) + 0.3 * noise3(float3(dir * 17 + 1, t * 14), 14);
    float r = d - 0.178;
    float ring = exp(-max(r, 0) * lerp(40, 15, sat(0.5 + 0.55 * lick))) * step(0, r);
    c += float3(3.6, 1.85, 0.72) * ring * (0.95 + 0.40 * lick);
    c += float3(1.35, 0.55, 0.17) * (0.60 * exp(-max(r, 0) * 4.6) + 0.22 * exp(-max(r, 0) * 1.7));
    // it drips
    float col_ = floor(p.x * 34), px = frac(p.x * 34) - 0.5;
    float h = rnd((int)col_ + 4000), under = -sqrt(max(0, 0.032 - sq((col_ + 0.5) / 34 - Dark.x)));
    float run = s.y - under;
    if (abs((col_ + 0.5) / 34 - Dark.x) < 0.172 && run < 0) c += float3(2.6, 1.15, 0.36) * exp(-abs(px) * 7) * exp(run * lerp(4.0, 15, h)) * (0.55 + 0.45 * wave(t, 3 + (int)(h * 5), run * 2.2 + h)) * 0.55;
    return lerp(c, float3(0.004, 0.003, 0.004), smoothstep(0.181, 0.176, d));
}

float spire(float2 q, float w, float h, int id) // a tower with a steep roof and small turrets
{
    float body = max(abs(q.x) - w, q.y - h);
    float roof = max(abs(q.x) - w * 1.12 * sat((h * 1.62 - q.y) / (h * 0.62)), h * 0.985 - q.y);
    roof = max(roof, q.y - h * 1.62);
    float x = abs(q.x) - w * 0.98;
    float side = max(abs(x) - w * 0.20 * sat((h * 1.22 - q.y) / (h * 0.24)), q.y - h * 1.22);
    float d = min(min(body, roof), side);
    d = min(d, max(abs(q.x) - 0.0022, q.y - h * 1.72));
    float win = max(abs(abs(q.x) - w * 0.36) - w * 0.10, abs(q.y - h * 0.76) - h * 0.075);
    return max(d, -win);
}
float city(float2 p, float cell, int seed)
{
    float d = 9;
    int k = (int)floor(p.x / cell);
    [loop] for (int i = -1; i <= 1; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        float x = p.x - (k + i + 0.3 + 0.4 * r.x) * cell;
        d = min(d, spire(float2(x, p.y), cell * (0.09 + 0.09 * r.y), cell * (0.45 + 1.0 * r.z * r.z), k + i));
        // the nave between them: a steep roof, buttresses
        float n = x - cell * 0.42, high = cell * (0.30 + 0.18 * r.y);
        d = min(d, max(abs(n) - cell * 0.30, p.y - high - max(0, 0.13 * cell - abs(frac(n / (cell * 0.15)) - 0.5) * cell * 0.30) * step(0.4, r.x)));
    }
    return d;
}

float figure(float2 u, float t) // kneels, both hands on a sword planted in the ground
{
    float breath = 0.006 * wave(t, 4, 0);
    float2 v = u - float2(0, breath);
    float d = bone(v, float2(0.005, 0.70), float2(-0.045, 0.38), 0.098, 0.092).x;
    d = blend(d, bone(v, float2(0.00, 0.735), float2(-0.10, 0.70), 0.052, 0.060).x, 0.05);
    d = blend(d, bone(v, float2(0.045, 0.79), float2(0.060, 0.862), 0.040, 0.052).x, 0.025);                  // head, bowed
    d = min(d, bone(v, float2(0.052, 0.90), float2(-0.085 + 0.01 * wave(t, 5, 0.2), 0.845 + 0.012 * wave(t, 6, 0)), 0.018, 0.004).x);
    d = blend(d, bone(u, float2(-0.03, 0.36), float2(0.17, 0.375), 0.075, 0.056).x, 0.03);
    d = min(d, bone(u, float2(0.17, 0.375), float2(0.155, 0.055), 0.052, 0.038).x);
    d = min(d, bone(u, float2(0.145, 0.028), float2(0.235, 0.022), 0.030, 0.022).x);
    d = blend(d, bone(u, float2(-0.06, 0.34), float2(-0.03, 0.075), 0.072, 0.050).x, 0.03);
    d = min(d, bone(u, float2(-0.03, 0.055), float2(-0.25, 0.040), 0.046, 0.030).x);
    d = blend(d, bone(v, float2(0.04, 0.685), float2(0.165, 0.540), 0.048, 0.038).x, 0.02);
    d = min(d, bone(v, float2(0.165, 0.540), float2(0.268, 0.640), 0.036, 0.028).x);
    // the cape
    [loop] for (int i = 0; i < 6; i++) { float k = i / 5.0; d = blend(d, bone(u, float2(-0.075, 0.70), float2(-0.13 - 0.27 * k - 0.030 * k * wave(t, 3, -k * 0.3), 0.045 + 0.03 * sq(k)), 0.052, 0.034).x, 0.02); }
    // the sword
    d = min(d, bone(u, float2(0.270, -0.03), float2(0.270, 0.56), 0.017, 0.020).x);
    d = min(d, bone(u, float2(0.180, 0.575), float2(0.360, 0.575), 0.013, 0.013).x);
    d = min(d, bone(u, float2(0.270, 0.56), float2(0.270, 0.735), 0.011, 0.011).x);
    return min(d, length(u - float2(0.270, 0.750)) - 0.021);
}

float3 flame(float2 p, float t)
{
    float2 q = (p - Hearth) / float2(0.115, 0.30);
    if (q.y < -0.12 || q.y > 1.7 || abs(q.x) > 2) return 0;
    float up = max(q.y, 0);
    float n = drift(float2(q.x * 1.3, q.y * 1.25), float2(0, 34), t, 4), n2 = drift(float2(q.x * 2.9, q.y * 2.1) + 7, float2(0, 58), t, 3);
    float x = q.x + (0.55 * n + 0.30 * n2) * up * 1.5;
    float body = 1 - abs(x) / (0.80 * (1 - 0.62 * up) + 0.05) - up * 0.62 + 0.40 * n;
    float f = smoothstep(0.0, 0.55, body) * smoothstep(-0.12, 0.05, q.y);
    return lerp(float3(2.6, 0.42, 0.04), float3(6.5, 3.6, 0.95), smoothstep(0.25, 1.0, body)) * f;
}

float bumps(float2 p) // ash and rubble, lit from the fire
{
    float near_ = max(-0.62 - p.y, 0.0) + 0.05;
    float2 q = float2(p.x * 1.15 / (near_ + 0.16), log(near_) * 5.5), way = normalize(float2((Hearth.x - p.x) * 1.4, 0.55)) * 0.22;
    float a = 0, w = 0.62;
    [loop] for (int i = 0; i < 4; i++) { a += w * (noise2(q) - noise2(q + way)); q = mul(Twist, q) + 3; w *= 0.68; }
    return sat(0.34 + 1.75 * a);
}

float3 scene(float2 p, float t)
{
    float3 c = heaven(p, t);
    float beat = 1 + 0.16 * noise3(float3(0.5, 0.5, t * 90), 90) + 0.14 * noise3(float3(3.5, 0.5, t * 38), 38);
    [loop] for (int k = 0; k < 4; k++)
    {
        float f = k / 3.0, base = lerp(-0.34, -0.62, f), cell = lerp(0.34, 0.86, f);
        float d = min(city(float2(p.x + k * 2.31 + 0.2, p.y - base), cell, 120 + k), p.y - base - 0.05 * noise1(p.x * 3 + k * 5));
        float3 col = lerp(float3(0.235, 0.125, 0.070), float3(0.016, 0.011, 0.013), pow(f, 0.6));
        col *= 0.82 + 0.32 * noise2(p * float2(40, 13) / (0.5 + f));
        float2 brick = (p - float2(0, base)) * float2(1, 1) / (cell * 0.030); // rows of stone
        brick.x = brick.x * 0.55 + 0.5 * wrap((int)floor(brick.y), 2);
        col *= 1 + (0.30 * (rnd(int2((int)floor(brick.x), (int)floor(brick.y) + k * 77)) - 0.5) - 0.30 * smoothstep(0.12, 0.04, min(frac(brick.y), frac(brick.x)))) * smoothstep(0.004, 0.012, -d) * smoothstep(0.0, 0.7, f + 0.2);
        // someone's still there: a few small windows
        int2 wi = (int2)floor(float2(p.x, p.y - base) / float2(cell * 0.115, cell * 0.170));
        float2 wq = (frac(float2(p.x, p.y - base) / float2(cell * 0.115, cell * 0.170)) - 0.5) * float2(cell * 0.115, cell * 0.170);
        float3 wr = rnd3(int2(wi.x + k * 50, wi.y + 900));
        float pane = max(abs(wq.x) - cell * 0.0085, abs(wq.y) - cell * 0.019 + 1.2 * abs(wq.x) * step(0, wq.y));
        if (wr.x < 0.075 && d < -cell * 0.022) col += float3(2.7, 1.05, 0.25) * smoothstep(0.0016, -0.0016, pane) * (0.72 + 0.28 * noise3(float3(wr.y * 90, 0.5, t * 40), 40)) + float3(0.55, 0.19, 0.04) * sq(sat(1 - length(wq) / (cell * 0.055))) * 0.34;
        col += float3(1.3, 0.55, 0.18) * smoothstep(-0.005, 0, d) * exp(-length(p - Dark) * 1.4) * (0.55 - 0.3 * f);
        float mist = drift(float2(p.x * 1.1 + k * 4.7, p.y * 2.9), float2(0.5 * (k % 2 ? 1 : -1), 0), t, 5);
        col = lerp(col, lerp(float3(0.40, 0.205, 0.095), float3(0.075, 0.048, 0.042), f), sat(smoothstep(0.42, -0.10, p.y - base + 0.22 * mist) * (0.92 - 0.42 * f)));
        c = lerp(c, col, smoothstep(0.0020, -0.0020, d));
    }
    // the ground: ash, stones, broken blades
    float ground = -0.69 + 0.035 * noise1(p.x * 2.2 + 3) + 0.010 * noise1(p.x * 13) + 0.05 * smoothstep(0.5, 1.8, abs(p.x));
    float d = p.y - ground;
    [loop] for (int j = 0; j < 9; j++)
    {
        float3 r = rnd3(int2(j, 61));
        float x = lerp(-1.75, 1.75, (j + r.x) / 9);
        if (abs(x + 0.55) < 0.42) continue;
        float2 a = float2(x, -0.72), b = a + float2((r.y - 0.5) * 0.16, 0.17 + 0.20 * r.z), way = normalize(b - a);
        d = min(d, min(bone(p, a, b, 0.0062, 0.0050).x, bone(p, b - way * 0.055 + float2(way.y, -way.x) * 0.030, b - way * 0.055 - float2(way.y, -way.x) * 0.030, 0.0042, 0.0042).x));
    }
    float2 h = p - Hearth;
    float glow = exp(-length(h * float2(0.85, 1.25)) * 3.4) * beat;
    float3 soil = float3(0.010, 0.0075, 0.008) * (0.6 + 1.5 * bumps(p));
    soil += float3(1.9, 0.62, 0.13) * glow * (0.06 + 0.62 * bumps(p)) * smoothstep(0.0, -0.05, d);
    soil += float3(0.55, 0.23, 0.08) * smoothstep(-0.006, 0, d) * 0.22 * exp(-abs(p.x - Dark.x));
    c = lerp(c, soil, smoothstep(0.0022, -0.0022, d));
    c += float3(1.7, 0.52, 0.10) * exp(-length(h - float2(0, 0.08)) * 5.2) * 0.34 * beat;
    // stones around the fire
    [loop] for (int s = 0; s < 9; s++) { float3 r = rnd3(int2(s, 72)); float2 at = Hearth + float2(lerp(-0.155, 0.155, s / 8.0), -0.030 - 0.016 * cos((s / 8.0 - 0.5) * PI)); float e = length((p - at) * float2(1, 1.3)) - 0.017 - 0.008 * r.x; c = lerp(c, float3(0.012, 0.009, 0.009) + float3(1.5, 0.48, 0.10) * sat((p.y - at.y) * 22 + 0.15) * 0.42 * beat, smoothstep(0.002, -0.002, e)); }
    c += flame(p, t) * beat;
    // the one who keeps it
    float2 u = (p - float2(-0.80, -0.690)) / 0.52;
    float m = figure(u, t) * 0.52;
    float side = smoothstep(-0.05, 0.22, u.x + 0.10 * noise2(u * 9));
    float3 col = float3(0.0060, 0.0045, 0.0055) + float3(1.9, 0.62, 0.13) * beat * (0.34 * smoothstep(-0.018, -0.001, m) * side + 0.030 * side * (0.6 + noise2(u * float2(24, 40))));
    col += float3(0.8, 0.36, 0.14) * smoothstep(-0.005, -0.0005, m) * smoothstep(0.45, 0.95, u.y) * 0.25;
    c = lerp(c, col, smoothstep(0.0018, -0.0018, m));
    // ash comes down, sparks go up
    [loop] for (int i = 0; i < 5; i++)
    {
        float3 r;
        float far = 1 + i * 0.5;
        float2 e = fleck(p + 0.04 * float2(wave(t, 2, p.y * 0.5), wave(t, 3, p.x * 0.4)), t, 0.30, 0.30 / far, 4 + 2 * i, 20 + i, r);
        float size = (0.0026 + 0.0040 * r.x) / (0.7 + 0.35 * far);
        c = lerp(c, float3(0.34, 0.25, 0.20), step(r.z, 0.42) * 0.62 * smoothstep(size * 1.4, size * 0.5, length(e * float2(1, 1.4))));
    }
    c += sparks(p, t, Hearth + float2(0, 0.05), 0.55, 0.95);
    return c * 1.25;
}
