#define GLOW 0.20
static const float Horizon = -0.44;
static const int Strikes = 3;
static const float When[3] = { 0.14, 0.47, 0.76 }, Where[3] = { -0.62, 0.78, 0.12 }, Long[3] = { 1.0, 0.85, 0.55 };

float flash(float t, int i) // lights up, flutters, fades
{
    float s = frac(t - When[i]) * Seconds;
    float f = exp(-s * 9) + 0.75 * exp(-abs(s - 0.17) * 26) + 0.45 * exp(-abs(s - 0.31) * 20) + 0.10 * exp(-s * 2.2);
    return f * smoothstep(0, 0.02, s) * smoothstep(3.2, 2.0, s);
}
float path(float y, int seed) { float s = 0, a = 0.16, f = 2.1; [loop] for (int i = 0; i < 6; i++) { s += a * (noise1(y * f + seed * 17.7 + i * 3.1) - 0.5); f *= 2.15; a *= 0.56; } return s; }

float bolt(float2 p, int i)
{
    float top = 0.62, bottom = Horizon + 0.01;
    if (p.y > top + 0.05 || p.y < bottom) return 0;
    float x = p.x - Where[i], main_ = abs(x - path(p.y, i) + path(bottom, i));
    float thin = lerp(0.0032, 0.0062, sat((p.y - bottom) / (top - bottom)));
    float b = 1.6 * smoothstep(thin, thin * 0.3, main_) + 0.17 * exp(-main_ * 48) + 0.055 * exp(-main_ * 11);
    [loop] for (int k = 0; k < 7; k++)
    {
        float3 r = rnd3(int2(k, 90 + i));
        float y0 = lerp(0.50, -0.22, (k + r.x) / 7), len = 0.12 + 0.26 * r.y, dir = r.z > 0.5 ? 1 : -1;
        float s = (y0 - p.y) / len;
        if (s < 0 || s > 1) continue;
        float at = path(y0, i) - path(bottom, i) + dir * s * len * (0.55 + 0.6 * r.x) + (path(p.y, i * 9 + k + 20) - path(y0, i * 9 + k + 20)) * 1.1;
        float d = abs(x - at);
        b += (0.62 * smoothstep(thin * 0.6, thin * 0.15, d) + 0.05 * exp(-d * 60)) * (1 - s);
    }
    return b * smoothstep(top + 0.05, top - 0.10, p.y);
}

float3 clouds(float2 p, float t, float3 light_[3])
{
    float y = p.y - Horizon;
    float2 q = float2(p.x, 1.0) / (y * 0.85 + 0.16);
    q = q * float2(0.62, 0.72) + float2(4.0, 1.0);
    float2 w = float2(drift(q * 0.9, float2(0.35, -0.30), t, 4), drift(q * 0.9 + 5.2, float2(0.35, -0.30), t, 4));
    float n = drift(q * 1.25 + w * 0.95, float2(0.55, -0.45), t, 7);
    float thick = smoothstep(-0.55, 0.65, n);
    float3 c = lerp(float3(0.110, 0.140, 0.165), float3(0.016, 0.022, 0.034), thick);
    c *= lerp(1.25, 0.62, smoothstep(0.1, 1.3, y));
    c += float3(0.34, 0.33, 0.27) * exp(-y * 7.5) * 0.62;                      // the last light under the clouds
    [loop] for (int i = 0; i < Strikes; i++)
    {
        float2 d = p - float2(Where[i], 0.42);
        float near_ = exp(-dot(d * float2(1.15, 1.7), d * float2(1.15, 1.7)) * 1.35);
        c += light_[i] * near_ * (0.35 + 1.5 * sq(1 - thick)) * 1.25 + light_[i] * 0.05 * (1.2 - thick);
    }
    return c;
}

float3 scene(float2 p, float t)
{
    float3 light_[3];
    float all = 0;
    [loop] for (int i = 0; i < Strikes; i++) { float f = flash(t, i) * Long[i]; light_[i] = float3(0.50, 0.62, 1.15) * f * 0.62; all += f * 0.42; }

    float3 c;
    float y = p.y - Horizon;
    if (y > 0)
    {
        c = clouds(p, t, light_);
        // rain falling far away
        float veil = smoothstep(0.05, 0.75, 0.5 + 0.8 * drift(float2(p.x * 1.4 + p.y * 0.35, 0.3), float2(0.35, 0), t, 4)) * smoothstep(0.62, 0.05, y);
        c = lerp(c, float3(0.060, 0.075, 0.092) * (1 + 3 * all), veil * 0.62);
        [loop] for (int i = 0; i < Strikes; i++) if (light_[i].b > 0.004) c += light_[i] * bolt(p, i) * 13;
        float hills = 0.030 + 0.060 * noise1(p.x * 1.6 + 3) + 0.018 * noise1(p.x * 6.5) + 0.004 * noise1(p.x * 60);
        c = lerp(c, float3(0.010, 0.014, 0.018) + 0.020 * all, smoothstep(0.002, -0.002, y - hills));
    }
    else
    {
        // open grassland, wind going through it
        float near_ = -y / (1 + Horizon), far = 1 / (near_ + 0.045);
        float2 q = float2(p.x * far, far * 1.6);
        float gust = drift(q * 0.34, float2(1.4, 0.4), t, 3);
        float2 tuft = float2(p.x * far * 9 + gust * 1.2, far * 0 - log(near_ + 0.02) * 46);
        float blades = noise2(tuft) * 0.8 + 0.7 * noise2(tuft * float2(2.3, 0.45) + 9) + 0.6 * noise2(q * float2(2.2, 1.4));
        float3 base = float3(0.020, 0.027, 0.018) * (1 + 0.55 * blades + 0.8 * gust);
        base += float3(0.10, 0.11, 0.10) * exp(-near_ * 20) * 0.45;
        // a track of water that mirrors the sky
        float bend = 0.20 * sin(far * 0.55) - 0.12;
        float track = smoothstep(0.050, 0.030, abs(p.x - bend * near_ * 2.2 - 0.04) / (near_ + 0.02) - 0.05 + 0.03 * noise2(q * 2.2));
        float2 m = float2(p.x + 0.01 * noise2(q * 6), 2 * Horizon - p.y + 0.02);
        base = lerp(base, clouds(m, t, light_) * 0.65, track * 0.85);
        c = base * (1 + 7 * all) + float3(0.03, 0.036, 0.055) * all;
    }
    // a lone tree
    float2 u = (p - float2(0.98, Horizon - 0.055)) / 0.46;
    u.x -= 0.018 * (wave(t, 3, 0) + 0.5 * wave(t, 7, 0.3)) * sq(max(u.y, 0)) ;
    float tree = smoothstep(0.008, -0.004, abs(u.x - 0.02 * sin(u.y * 9)) - 0.030 * (1.35 - u.y) - 0.05 * exp(-u.y * 16)) * step(0, u.y) * step(u.y, 0.78);
    float crown = length((u - float2(0.02, 0.86)) * float2(0.92, 1.25)) + 0.30 * fbm(u * 3.1 + 7, 5) + 0.10 * noise2(u * 26 + 0.4 * wave(t, 5, u.x));
    [loop] for (int b = 0; b < 6; b++) { float2 r = rnd2(int2(b, 44)); tree = max(tree, smoothstep(0.010, -0.002, seg(u, float2(0.0, 0.42 + 0.06 * b), float2((b % 2 ? 1 : -1) * (0.20 + 0.18 * r.x), 0.72 + 0.10 * b * r.y + 0.05)) - 0.010)); }
    float hole = smoothstep(0.32, 0.50, noise2(u * 8.5 + 3));
    tree = max(tree, smoothstep(0.47, 0.43, crown) * (1 - hole));
    c = lerp(c, float3(0.004, 0.006, 0.008) + 0.012 * all, tree);
    c += rain(p, t, 0.85, 0.16) * float3(0.042, 0.050, 0.064) * (1 + 7 * all);
    return c * 1.75;
}
