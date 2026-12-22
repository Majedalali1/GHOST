#define GLOW 0.24
// A narrow street at night, wet ground, signs, rain.
static const float Side = 3.6, Deep = 7.0;

float3 neon(float h)
{
    if (h < 0.30) return float3(1.0, 0.07, 0.42);
    if (h < 0.58) return float3(0.05, 0.72, 1.0);
    if (h < 0.74) return float3(0.55, 0.14, 1.0);
    if (h < 0.88) return float3(1.0, 0.36, 0.05);
    return float3(0.08, 1.0, 0.55);
}
float flicker(float t, int id) { float r = rnd(id + 71); if (r < 0.72) return 1; float n = noise3(float3(id, 0.5, t * 48), 48); return r < 0.9 ? 0.75 + 0.25 * smoothstep(-0.1, 0.1, n) : 0.15 + 0.85 * smoothstep(-0.45, -0.3, n); }

// made-up letters: strokes on a 3 x 4 grid
float letter(float2 u, int id)
{
    float d = 9;
    [loop] for (int i = 0; i < 5; i++)
    {
        uint h = H(int2(id, i));
        float2 a = float2(h % 3u, (h >> 4) % 4u), b = a + ((h >> 9) % 2u ? float2(1 + (h >> 12) % 2u, 0) : float2(0, 1 + (h >> 12) % 3u));
        d = min(d, seg(u * float2(2, 3), min(a, float2(2, 3)), min(b, float2(2, 3))));
    }
    return d;
}

float3 sign_(float2 q, float2 size, float3 col, int id, float t, out float solid) // q from the middle
{
    float b = box(q, size);
    solid = smoothstep(0.01, -0.01, b);
    float3 c = float3(0.010, 0.010, 0.016) * solid;
    c += col * smoothstep(0.035, 0.012, abs(b + 0.07)) * 2.6;
    int n = max(1, (int)round(size.y / size.x));
    float2 g = float2(q.x / size.x, (q.y / size.y) * n);
    int k = (int)floor((g.y + n) / 2);
    float2 u = float2(g.x * 0.5 + 0.5, frac((g.y + n) / 2));
    if (k >= 0 && k < n && b < -0.08)
    {
        float2 v = (u - float2(0.24, 0.16)) / float2(0.52, 0.68);
        float d = letter(v, id * 17 + k);
        float3 other = rnd(id + 5) < 0.5 ? col : float3(1.0, 0.93, 0.85);
        c += other * (smoothstep(0.24, 0.10, d) * 3.0 + 0.16 * exp(-d * 2.2));
    }
    c += col * 0.05 * solid;
    return c * flicker(t, id);
}

float3 front(float2 q, int side, int house, float t, float far) // a house: q.x along the street 0..Deep, q.y up
{
    int id = house * 2 + side;
    float3 r = rnd3(int2(id, 21)), own = neon(rnd(int2(id, 22)));
    float3 c = lerp(float3(0.012, 0.014, 0.024), float3(0.024, 0.018, 0.028), r.x);
    c *= 0.7 + 0.4 * noise2(q * float2(3, 1.2) + id * 5);
    // floors and windows
    float2 g = float2(q.x / (0.85 + 0.35 * r.y), (q.y - 3.1) / 1.45);
    int2 k = (int2)floor(g);
    float2 f = g - k;
    if (q.y > 3.1)
    {
        float3 w = rnd3(int2(k.x + id * 40, k.y + 9));
        float in_ = smoothstep(0.02, 0.0, box(f - float2(0.5, 0.5), float2(0.31, 0.32)));
        float lit = step(0.63, w.x);
        float3 warm = w.y < 0.72 ? float3(1.0, 0.56, 0.22) : w.y < 0.88 ? float3(0.45, 0.72, 1.0) : own;
        float curtain = 0.55 + 0.45 * noise1(f.x * 14 + w.z * 60);
        c = lerp(c, lit * warm * (0.22 + 0.34 * w.z) * curtain * (0.6 + 0.6 * f.y) + float3(0.008, 0.011, 0.018), in_);
        c += smoothstep(0.05, 0.02, abs(f.y - 0.06)) * 0.008;
        // an air conditioner here and there
        float ac = smoothstep(0.02, 0, box(f - float2(0.5, 0.02), float2(0.20, 0.10))) * step(0.72, w.z);
        c = lerp(c, float3(0.026, 0.028, 0.034), ac);
    }
    else
    {
        // a shop
        float2 s = float2(q.x / Deep, q.y / 3.1);
        float open_ = house > 1 ? step(0.28, r.z) : 1;
        float glass = smoothstep(0.02, 0.0, box(s - float2(0.5, 0.42), float2(0.40, 0.30)));
        // shelves with things on them, lamps above
        float2 sh = float2(q.x * 3.4, (q.y - 0.45) * 2.1);
        int2 si = (int2)floor(sh);
        float2 sf = sh - si;
        float3 th = rnd3(int2(si.x + id * 90, si.y + 40));
        float thing = smoothstep(0.02, -0.02, box(sf - float2(0.5, 0.34 * th.x + 0.10), float2(0.16 + 0.24 * th.y, 0.34 * th.x + 0.08)));
        float3 warm_ = lerp(own, float3(1, 0.50, 0.17), 0.78);
        float3 inside = warm_ * (0.10 + 0.24 * s.y) * (0.75 + 0.35 * noise1(q.x * 1.7 + id));
        inside = lerp(inside, lerp(hue(th.z), warm_, 0.55) * (0.05 + 0.20 * th.y) * (0.5 + s.y), thing * 0.85);
        inside *= 1 - 0.7 * smoothstep(0.06, 0.03, sf.y);
        inside += float3(1, 0.80, 0.55) * smoothstep(0.075, 0.03, length(float2((frac(q.x * 0.72) - 0.5) / 0.72, q.y - 2.05))) * 1.6;
        if (r.z < 0.44 && house > 1) inside = float3(0.035, 0.036, 0.044) * (0.7 + 0.5 * smoothstep(0.3, 0.5, abs(frac(q.y * 5.5) - 0.5)));                 // closed: a shutter
        c = lerp(c, inside * open_ * 0.95 + float3(0.010, 0.012, 0.018), glass);
        c = lerp(c, c * 0.25, smoothstep(0.02, 0.01, abs(frac(s.x * 5) - 0.5) - 0.015 + 0.0) * glass * 0.7);
        // awning light
        float strip = smoothstep(0.06, 0.02, abs(q.y - 2.72));
        c += own * strip * 1.9 * flicker(t, id + 900) * step(0.2, r.y);
        c += own * 0.13 * exp(-abs(q.y - 2.72) * 1.6);
    }
    return c;
}

float3 world(float3 ro, float3 rd, float t, out float dist)
{
    // sky: low clouds lit by the city
    float3 haze = lerp(float3(0.125, 0.050, 0.130), float3(0.045, 0.075, 0.140), sat(0.5 + rd.x * 1.3));
    float3 c = lerp(haze * 0.95, float3(0.014, 0.014, 0.034), smoothstep(0.0, 0.75, rd.y));
    dist = 90;
    float s = rd.x >= 0 ? 1 : -1;
    int side = rd.x >= 0 ? 1 : 0;
    // houses: two rows, the taller ones behind
    [loop] for (int row = 1; row >= 0; row--)
    {
        float wall = Side + row * 3.2;
        float d = (wall * s - ro.x) / (abs(rd.x) < 1e-4 ? 1e-4 * s : rd.x);
        float3 q = ro + rd * d;
        if (d <= 0 || q.z > 85 || q.y < 0) continue;
        int house = (int)floor(q.z / Deep);
        float high = (row ? 15 : 7.5) + (row ? 15 : 7) * rnd(int2(house * 2 + side, 31 + row));
        if (q.y > high) continue;
        float3 w = front(float2(q.z - house * Deep, q.y), side, house + row * 60, t, d);
        w *= 1 + 0.8 * smoothstep(0.12, 0.0, high - q.y);
        c = lerp(haze, w, exp(-d * (0.021 + 0.010 * row)));
        dist = d;
    }
    // signs that stick out into the street, near ones over far ones
    [loop] for (int i = 11; i >= 0; i--)
    {
        float z = 5.4 + i * 2.9;
        float d = (z - ro.z) / max(rd.z, 1e-3);
        if (d > dist || d <= 0) continue;
        float2 q = (ro + rd * d).xy;
        float3 r = rnd3(int2(i, 51));
        int id = 200 + i;
        float at = i % 2 ? 1 : -1;
        float2 size = float2(0.36 + 0.20 * r.x, 1.0 + 1.25 * r.y);
        if (r.z > 0.72) size = float2(0.72, 0.42);
        float2 mid = float2(at * (Side - 0.12 - size.x), 3.7 + 2.9 * rnd(int2(i, 52)));
        float solid;
        float3 w = sign_(q - mid, size, neon(rnd(int2(i, 53))), id, t, solid);
        float fog = exp(-d * 0.020);
        c = lerp(c, 0, solid * fog);
        c += w * fog;
        c += neon(rnd(int2(i, 53))) * 0.045 * exp(-max(box(q - mid, size), 0) * 1.5) * fog * flicker(t, id); // light in the wet air
        if (solid > 0.5) dist = d;
    }
    // cables across
    [loop] for (int j = 0; j < 5; j++)
    {
        float z = 6 + j * 5.5, d = (z - ro.z) / max(rd.z, 1e-3);
        if (d > dist) continue;
        float2 q = (ro + rd * d).xy;
        float y = 6.4 + rnd(j + 5) * 2.2 + (rnd(j + 9) - 0.5) * q.x * 0.25 + 0.045 * q.x * q.x + 0.02 * wave(t, 2, j * 0.3);
        c *= 1 - 0.85 * smoothstep(0.035, 0.012, abs(q.y - y)) * step(abs(q.x), Side);
    }
    return c;
}

float someone(float2 q, float t) // a person under an umbrella, 1.95 high with it
{
    float step_ = sin(TAU * t * 14);
    q.y -= 0.012 * abs(step_);
    float u = length((q - float2(0.04, 1.62)) * float2(1, 1.35));
    float d = max(u - 0.56, 1.60 - q.y + 0.035 * abs(sin(q.x * 11)));
    d = min(d, seg(q, float2(0.10, 1.0), float2(0.05, 2.06)) - 0.012);
    d = min(d, length(q - float2(0, 1.50)) - 0.105);
    d = min(d, seg(q, float2(0, 1.28), float2(0, 0.78)) - 0.17 + 0.05 * (q.y - 0.8));
    d = min(d, seg(q, float2(0.10, 1.22), float2(0.12, 1.0)) - 0.05);
    d = min(d, seg(q, float2(-0.06, 0.72), float2(-0.07 + 0.045 * step_, 0.03)) - 0.062);
    d = min(d, seg(q, float2(0.06, 0.72), float2(0.07 - 0.045 * step_, 0.03)) - 0.062);
    return d;
}

float3 rings(float2 q, float t) // drops hitting the puddles: slope, brightness
{
    float3 sum = 0;
    [loop] for (int l = 0; l < 2; l++)
    {
        float2 g = q * (1.5 + l * 0.9) + l * 5.5;
        int2 k = (int2)floor(g);
        [loop] for (int y = -1; y <= 1; y++) [loop] for (int x = -1; x <= 1; x++)
        {
            int2 id = k + int2(x, y);
            float3 r = rnd3(id + 70 * l);
            float life = frac(t * (14 + (int)(r.z * 8)) + r.x * 3.7 + r.y);
            float2 d = g - id - r.xy;
            float e = length(d), R = life * 0.95;
            float w = exp(-sq((e - R) * 13)) * sq(1 - life) * step(e, 1);
            sum.xy += d / max(e, 1e-3) * w * sin((e - R) * 34);
            sum.z += w;
        }
    }
    return sum;
}

float3 scene(float2 p, float t)
{
    float3 ro = float3(0.35 + 0.05 * wave(t, 1, 0), 1.75 + 0.02 * wave(t, 2, 0), 0);
    float3 rd = normalize(float3(p.x - 0.10, p.y + 0.24, 1.22));
    float d;
    float3 c = world(ro, rd, t, d);
    float man = 9.4;
    if (rd.y < 0)
    {
        float g = -ro.y / rd.y;
        if (g < d)
        {
            float3 q = ro + rd * g;
            float walk = smoothstep(Side - 1.0, Side - 1.04, abs(q.x));
            float puddle = smoothstep(-0.12, 0.22, fbm(q.xz * float2(0.55, 0.30) + 4.4, 4) + 0.02);
            float rough = lerp(0.105, 0.014, puddle);
            float3 rg = rings(q.xz, t) * exp(-g * 0.07);
            float2 n = float2(noise2(q.xz * float2(7, 7)), noise2(q.xz * float2(7, 7) + 31)) * rough * 0.35 + rg.xy * lerp(0.03, 0.11, puddle);
            float3 sum = 0;
            [loop] for (int i = 0; i < 5; i++)
            {
                float3 m = normalize(float3(rd.x + n.x, -rd.y + n.y * 0.6 + (i - 1.2) * rough * 0.55, rd.z));
                m.y = abs(m.y);
                float far;
                float3 w = world(float3(q.x, 0.01, q.z), m, t, far);
                // the walker, upside down
                float dm = (man - q.z) / max(m.z, 1e-3);
                if (dm > 0 && dm < far) { float2 u = (float3(q.x, 0, q.z) + m * dm).xy - float2(-0.55, 0); w = lerp(w, float3(0.004, 0.004, 0.008), smoothstep(0.03, -0.03, someone(u, t))); }
                sum += w;
            }
            sum /= 5;
            float fres = 0.10 + 0.75 * pow(1 - sat(-rd.y), 3.5);
            float3 stone = float3(0.012, 0.013, 0.018) * (0.8 + 0.5 * noise2(q.xz * 9));
            float2 tile = abs(frac(float2(q.x * 1.1, q.z * 0.8)) - 0.5);
            stone *= 1 - 0.5 * smoothstep(0.47, 0.49, max(tile.x, tile.y)) * (1 - walk);
            float3 w = stone + sum * fres * lerp(0.85, 1.15, puddle);
            w += rg.z * 0.035 * float3(0.8, 0.85, 1.1) * exp(-g * 0.10);
            float3 haze = lerp(float3(0.125, 0.050, 0.130), float3(0.045, 0.075, 0.140), sat(0.5 + rd.x * 1.3));
            c = lerp(haze, w, exp(-g * 0.018));
            d = g;
        }
    }
    float dm = man / rd.z;
    if (dm < d + 0.4)
    {
        float2 u = (ro + rd * dm).xy - float2(-0.55, 0);
        float a = someone(u, t);
        float3 dark = float3(0.006, 0.005, 0.010) + float3(0.30, 0.08, 0.24) * smoothstep(-0.05, 0.0, a) * smoothstep(-0.2, 0.7, u.y - 0.9) * 0.55;
        c = lerp(c, dark, smoothstep(0.012, -0.012, a));
    }
    // the rain, in the colour of the light behind it
    float r = rain(p, t, 0.62, 0.07);
    c += r * (0.030 + 0.20 * sat(c)) * float3(0.85, 0.9, 1.15) ;
    c += float3(0.030, 0.018, 0.040) * (0.5 + 0.5 * fbmt(p * float2(1.1, 1.6), t, 4, 3)) * smoothstep(0.7, -0.4, abs(p.y + 0.2)); // spray
    return c * 1.55;
}
