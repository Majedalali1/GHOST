#define GLOW 0.14
float3 stars(float2 p, float t)
{
    float3 c = 0;
    [loop] for (int l = 0; l < 4; l++)
    {
        float2 g = p * (7 + l * 9) + l * 31.7;
        int2 k = (int2)floor(g);
        float3 r = rnd3(k + l * 777);
        float2 d = g - k - 0.15 - 0.7 * r.xy;
        float size = pow(r.z, 14);
        float tw = 0.75 + 0.25 * wave(t, 3 + (int)(r.x * 9), r.y);
        float s = size * exp(-dot(d, d) * lerp(1400, 420, size)) * 9;
        s += size * step(0.985, r.z) * 0.10 * (exp(-abs(d.x) * 90) * exp(-abs(d.y) * 9) + exp(-abs(d.y) * 90) * exp(-abs(d.x) * 9)) * 6;
        c += s * tw * lerp(float3(1, 0.75, 0.55), float3(0.6, 0.8, 1.3), frac(r.x * 7));
    }
    return c;
}

float3 cloud(float2 p, float t)
{
    float2 q = mul(turn(0.45), p) * float2(0.75, 1.25) + float2(3.1, 1.7);
    float2 w = float2(fbmt(q * 1.1, t, 2, 4), fbmt(q * 1.1 + 9.2, t, 2, 4));
    float a = fbmt(q * 1.35 + w * 1.5, t, 2, 6), b = fbmt(q * 2.1 - w * 1.2 + 4.0, t, 2, 6);
    float band = exp(-sq((mul(turn(0.42), p).y - 0.05) * 1.25));
    float gas = smoothstep(-0.25, 0.75, a + 0.22) * band, hot = pow(sat(0.5 + a), 5) * band, dust = smoothstep(0.0, 0.42, b) * band;
    float3 c = float3(0.05, 0.14, 0.42) * gas * 0.9;
    c += float3(0.55, 0.09, 0.42) * sq(gas) * smoothstep(-0.3, 0.5, w.x) * 1.1;
    c += float3(0.04, 0.5, 0.55) * sq(gas) * smoothstep(-0.05, 0.5, w.y) * 0.8;
    c += float3(1.6, 0.75, 0.5) * hot * 0.55;
    return c * (1 - 0.78 * dust);
}

static const float2 Middle = float2(0.80, -0.36);
static const float Radius = 0.70;
static const float3 Sun = float3(-0.80, 0.46, 0.38);

float4 ring(float2 q) // colour, how solid. q: from the planet's middle, turned so that the ring lies flat
{
    float r = length(float2(q.x, q.y / 0.20)) / Radius;
    float in_ = smoothstep(1.28, 1.34, r) * smoothstep(2.22, 2.10, r);
    float lines_ = 0.45 + 0.35 * noise1(r * 34) + 0.35 * noise1(r * 90 + 7) ;
    lines_ *= 1 - 0.85 * smoothstep(0.035, 0.015, abs(r - 1.78));
    float3 c = lerp(float3(0.85, 0.62, 0.45), float3(0.55, 0.62, 0.85), noise1(r * 9 + 3));
    // the planet's shadow falls on the part behind it, away from the sun
    float shade = smoothstep(-0.25, 0.25, length(q - normalize(float2(0.8, -0.05)) * max(0, dot(q, float2(0.8, -0.05)))) / Radius - 1.0);
    shade = q.x > 0 && q.y > 0 ? lerp(0.05, 1, shade) : 1;
    return float4(c * shade * 0.85, sat(in_ * lines_ * 1.05));
}

float3 scene(float2 p, float t)
{
    float3 c = cloud(p, t) + stars(p, t) * (1 - 0.0);
    // a shooting star, once
    float s = frac(t - 0.35) * 14;
    if (s < 1) { float2 head = lerp(float2(-0.2, 0.95), float2(-1.35, 0.25), s), tail = head + float2(0.36, 0.22) * smoothstep(0, 0.4, s); float d = seg(p, head, tail); c += float3(0.8, 0.95, 1.2) * exp(-d * 420) * (1 - sat(length(p - head) / 0.42)) * 3 * smoothstep(1, 0.6, s); }

    float3 light = normalize(Sun);
    float2 q = mul(turn(0.38), p - Middle);
    float4 rg = ring(q);
    if (q.y > 0) c = lerp(c, rg.rgb, rg.a);

    float2 m = (p - Middle) / Radius;
    float r = length(m);
    c += float3(0.18, 0.45, 1.0) * 0.55 * exp(-max(r - 1, 0) * 13) * sat(0.35 + dot(normalize(m), light.xy)) ;
    if (r < 1.003)
    {
        float3 n = float3(m, sqrt(max(0, 1 - r * r)));
        float2 e = mul(turn(0.38), n.xy);
        float lat = asin(clamp(e.y, -1, 1)), lon = atan2(e.x, n.z);
        float2 u = float2(lon * 1.3, lat * 3.2);
        float curl = drift(u * float2(1.6, 2.2), float2(0.5, 0), t, 5);
        float bands = 0.5 + 0.5 * sin(lat * 15 + curl * 2.3 + 1.5 * noise1(lat * 7 + 40));
        float fine = drift(float2(u.x * 2.2, u.y * 6 + curl * 1.6), float2(0.8, 0), t, 5);
        float3 col = lerp(float3(0.30, 0.15, 0.16), float3(0.95, 0.66, 0.45), bands);
        col = lerp(col, float3(0.32, 0.42, 0.62), smoothstep(0.55, 1.15, abs(lat)));
        col *= 0.85 + 0.75 * fine;
        float2 st = float2(lon + 0.35, (lat + 0.36) * 2.1);
        col = lerp(col, float3(0.85, 0.30, 0.20) * (0.8 + 0.6 * fine), smoothstep(0.24, 0.13, length(st)) * 0.8);
        float day = dot(n, light);
        float lit = smoothstep(-0.10, 0.75, day);
        float3 ball = col * lit * 1.25;
        ball += float3(1.0, 0.35, 0.15) * 0.10 * smoothstep(0.22, 0.0, abs(day - 0.02));
        float rim = pow(1 - n.z, 3.2);
        ball += float3(0.25, 0.55, 1.2) * rim * smoothstep(-0.25, 0.5, day) * 0.9;
        // the ring's shadow
        float over = (e.y - 0.05 * light.x + 0.06);
        ball *= 1 - 0.45 * smoothstep(0.05, 0.0, abs(over - 0.10 - 0.05 * sq(e.x))) * lit;
        c = lerp(c, ball, smoothstep(1.003, 0.995, r));
    }
    if (q.y <= 0) c = lerp(c, rg.rgb, rg.a);

    // a small moon
    float2 mo = (p - float2(-1.12, 0.50)) / 0.085;
    float mr = length(mo);
    if (mr < 1) { float3 n = float3(mo, sqrt(1 - mr * mr)); c = lerp(c, float3(0.6, 0.58, 0.62) * (0.75 + 0.5 * fbm(mo * 2.4 + 5, 5)) * sat(dot(n, normalize(float3(0.75, 0.25, 0.5)))) + 0.004, smoothstep(1, 0.96, mr)); }
    return c * 1.35;
}
