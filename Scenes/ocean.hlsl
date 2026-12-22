#define GLOW 0.20
static const float Horizon = 0.02;
static const float2 Low = float2(0.28, 0.105); // the sun, from the horizon up

float3 heaven(float3 d, float t)
{
    float y = max(d.y, 0);
    float2 a = float2(d.x / max(d.z, 0.05) * 1.35, y / max(d.z, 0.05) * 1.35);
    float3 c = lerp(float3(1.45, 0.50, 0.16), float3(0.95, 0.30, 0.26), smoothstep(0.0, 0.20, a.y));
    c = lerp(c, float3(0.34, 0.17, 0.36), smoothstep(0.12, 0.55, a.y));
    c = lerp(c, float3(0.055, 0.080, 0.22), smoothstep(0.42, 1.15, a.y));
    float s = length(a - Low);
    c += float3(1.7, 0.62, 0.16) * (0.55 * exp(-s * 2.4) + 0.65 * exp(-s * 7));
    // clouds lit from below
    float2 q = d.xz / (y + 0.13);
    float n = fbmt(q * float2(0.42, 0.62) + 2.7, t, 1, 6);
    float n2 = fbmt(q * float2(0.42, 0.62) + 2.7 + normalize(float2(Low.x - a.x, 1)) * 0.22, t, 1, 4);
    float cover = smoothstep(-0.02, 0.42, n + 0.05), edge_ = sat((n - n2) * 2.2 + 0.35);
    float3 col = lerp(float3(0.20, 0.10, 0.20), float3(1.9, 0.62, 0.26), edge_ * exp(-s * 0.65));
    col = lerp(col, float3(0.24, 0.16, 0.28), smoothstep(0.35, 1.2, a.y) * 0.6);
    c = lerp(c, col, cover * smoothstep(0.03, 0.22, a.y) * 0.88);
    return c;
}

static const int Waves = 30;
float3 surface(float2 q, float t, float far) // slope of the water, and its height
{
    float3 sum = 0;
    [loop] for (int i = 0; i < Waves; i++)
    {
        float3 r = rnd3(int2(i, 3));
        float len = 9.5 * pow(0.80, i) * (0.85 + 0.3 * r.x), k = TAU / len;
        float ang = -PI / 2 + (r.y - 0.5) * lerp(0.9, 3.6, i / (float)Waves);
        float2 dir = float2(cos(ang), sin(ang));
        int turns = max(1, (int)round(sqrt(9.8 * k) * 0.80 * Seconds / TAU));    // deep water: short waves run slower, and all of them close the loop
        float x = dot(dir, q) * k - TAU * turns * t + r.z * TAU;
        float steep = 0.070 * smoothstep(0.60, 0.05, far / len * 0.0055);        // waves smaller than a pixel only make noise
        float s = sin(x), e = exp(s - 1);
        sum.xy += dir * e * cos(x) * steep * 1.5;
        sum.z += e * steep / k;
    }
    return sum;
}

float3 scene(float2 p, float t)
{
    float3 rd = normalize(float3(p.x, p.y - Horizon, 1.35));
    float3 c;
    if (rd.y >= 0)
    {
        c = heaven(rd, t);
        float2 a = rd.xy / rd.z * 1.35;
        float s = length(a - Low);
        c = lerp(c, float3(11, 5.6, 1.9), smoothstep(0.088, 0.083, s) * smoothstep(0.0, 0.03, a.y + 0.004));
        // land far away
        float x = p.x + 0.4;
        float hill = 0.105 * smoothstep(0.35, 1.5, -p.x) * (0.45 + 0.9 * noise1(x * 3.2 + 4) + 0.28 * noise1(x * 9 + 1) + 0.10 * noise1(x * 31)) + 0.045 * smoothstep(1.0, 1.8, p.x) * (0.5 + noise1(x * 5));
        float y = p.y - Horizon;
        c = lerp(c, lerp(float3(0.50, 0.17, 0.14), float3(0.17, 0.075, 0.115), smoothstep(-0.2, -1.3, p.x)), smoothstep(0.002, -0.002, y - hill) * step(0.002, hill));
    }
    else
    {
        const float eye = 2.1;
        float far = eye / -rd.y;
        float2 q = rd.xz * far;
        far = min(far, 400);
        float3 w = surface(q, t, far);
        float3 n = normalize(float3(-w.x, 1, -w.y));
        float3 m = reflect(rd, n);
        m.y = abs(m.y);
        float fres = 0.025 + 0.975 * pow(1 - sat(dot(-rd, n)), 5);
        float3 deep = float3(0.006, 0.022, 0.045) + float3(0.02, 0.085, 0.085) * sat(w.z * 0.55 + 0.05);
        c = lerp(deep, heaven(normalize(m), t), fres);
        // the sun in thousands of facets
        float3 sun = normalize(float3(Low.x, Low.y, 1.35));
        float rough = lerp(900, 110, smoothstep(4, 90, far));
        c += float3(9.5, 4.1, 1.15) * pow(sat(dot(m, sun)), rough) * (0.4 + fres * 1.6);
        c += float3(0.9, 0.36, 0.13) * pow(sat(dot(m, sun)), 26) * 0.24;
        c = lerp(c, float3(1.20, 0.42, 0.17), (1 - exp(-far * 0.0052)) * 0.72);
    }
    return c * 0.98;
}
