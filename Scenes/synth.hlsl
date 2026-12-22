#define GLOW 0.26
static const int Road = 24; // squares driven per loop

float corner_(int2 c)
{
    float side = abs(c.x + 0.5) - 3.2;
    if (side < 0) return 0;
    return smoothstep(0, 7, side) * (0.7 + 4.2 * sq(rnd(int2(c.x, wrap(c.y, Road))))) + 0.12 * side * rnd(int2(c.x + 500, wrap(c.y, Road)));
}
float land(float2 q)
{
    float2 i = floor(q), f = q - i;
    int2 k = (int2)i;
    float a = corner_(k), b = corner_(k + int2(1, 0)), c = corner_(k + int2(0, 1)), d = corner_(k + 1);
    return f.x + f.y < 1 ? a + (b - a) * f.x + (c - a) * f.y : d + (c - d) * (1 - f.x) + (b - d) * (1 - f.y);
}

float3 sky(float2 p, float t)
{
    float y = p.y + 0.12;
    float3 c = lerp(float3(0.95, 0.16, 0.42), float3(0.20, 0.03, 0.34), smoothstep(0, 0.42, y));
    c = lerp(c, float3(0.012, 0.006, 0.05), smoothstep(0.25, 1.05, y));
    float2 g = p * 26;
    int2 k = (int2)floor(g);
    float3 r = rnd3(k);
    float star = exp(-dot(g - k - 0.2 - 0.6 * r.xy, g - k - 0.2 - 0.6 * r.xy) * 260) * step(0.86, r.z) * (0.6 + 0.4 * wave(t, 2 + (int)(r.x * 4), r.y));
    c += star * 3 * smoothstep(0.3, 0.8, y);
    // thin clouds in the last light
    float cl = drift(float2(p.x * 1.1, p.y * 7), float2(0.5, 0), t, 5);
    c += float3(1.0, 0.25, 0.5) * smoothstep(0.12, 0.6, cl) * 0.35 * smoothstep(0.75, 0.2, y) * smoothstep(0.02, 0.2, y);
    // the sun
    float2 s = p - float2(0, 0.27);
    float d = length(s), h = (s.y + 0.46) / 0.92;
    float bars = 1;
    if (s.y < 0.10) { float b = frac(s.y * 13 - t * 6), w = lerp(0.62, 0.10, sat((s.y + 0.46) / 0.56)); bars = smoothstep(w - 0.04, w + 0.04, b) ; }
    float disc = smoothstep(0.462, 0.456, d) * bars;
    c = lerp(c, lerp(float3(1.9, 0.07, 0.62), float3(1.9, 0.92, 0.10), smoothstep(0.12, 0.98, h)), disc);
    c += float3(1.0, 0.18, 0.5) * 0.32 * exp(-max(d - 0.45, 0) * 3.4);
    return c;
}

float3 scene(float2 p, float t)
{
    float3 ro = float3(0, 1.55, 0), rd = normalize(float3(p.x, p.y + 0.12, 1.35));
    float z = t * Road, far = 60, d = 0.8, prev = d;
    bool hit = false;
    if (rd.y < 0.34)
        [loop] for (int i = 0; i < 150; i++)
        {
            float3 q = ro + rd * d;
            if (q.y > 6.5 && rd.y > 0) break;
            float gap = q.y - land(q.xz + float2(0, z));
            if (gap < 0) { hit = true; break; }
            prev = d;
            d += max(0.05, gap * 0.35) + d * 0.008;
            if (d > far) break;
        }
    float3 back = sky(p, t);
    if (!hit) return back;
    [loop] for (int j = 0; j < 7; j++) { float m = (prev + d) / 2; float3 q = ro + rd * m; if (q.y < land(q.xz + float2(0, z))) d = m; else prev = m; }

    float3 q = ro + rd * d;
    float2 g = q.xz + float2(0, z);
    float2 e = float2(0.05, 0);
    float3 n = normalize(float3(land(g - e.xy) - land(g + e.xy), 0.1, land(g - e.yx) - land(g + e.yx)));
    float3 c = float3(0.012, 0.004, 0.035) + float3(0.35, 0.03, 0.22) * sat(dot(n, normalize(float3(0, 0.25, 1)))) * 0.10;
    float side = abs(q.x);
    float w = 0.010 + d * 0.0011;
    float2 l = abs(frac(g + 0.5) - 0.5);
    float3 tint = lerp(float3(0.10, 0.75, 1.5), float3(1.5, 0.12, 1.0), sat(q.y * 0.45 + sat(side - 3) * 0.12));
    if (side > 3.0)
    {
        float grid = max(smoothstep(w * 2, w * 0.5, l.x), smoothstep(w * 2, w * 0.5, l.y));
        c += tint * (grid * 1.7 + 0.05 * exp(-min(l.x, l.y) * 14));
    }
    else
    {
        // the road: wet asphalt with the sky in it
        float2 m = float2(p.x, -0.24 - p.y);
        m += float2(0.010, 0.012) * noise2(g * float2(8, 2.5));
        c = float3(0.006, 0.004, 0.014) + (sky(m, t) + sky(m + float2(0.004, 0.022), t) + sky(m - float2(0.004, 0.020), t)) / 3 * (0.10 + 0.35 * pow(1 - sat(-rd.y * 2.2), 4));
        float dash = smoothstep(0.06, 0.045, side) * step(frac(g.y * 0.5), 0.5);
        c += dash * float3(1.6, 1.3, 0.7);
        c += float3(0.10, 0.9, 1.9) * (smoothstep(0.05 + w, 0.03, abs(side - 2.85)) * 2.2 + 0.10 * exp(-abs(side - 2.85) * 5));
        c += float3(0.10, 0.75, 1.5) * smoothstep(w * 1.6, w * 0.4, l.y) * 0.10;
    }
    float haze = 1 - exp(-sq(d / 30));
    return lerp(c, float3(0.95, 0.16, 0.42), haze * 0.92);
}
