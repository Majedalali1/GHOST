#define GLOW 0.18
#define PRE 2
// A city at night through a wet window. Everything outside is out of focus; the drops show it small and upside down.
float3 disc(float2 p, float2 at, float R, float3 col, float power) // one light, spread over the disc a lens makes of it
{
    float d = length(p - at);
    if (d > R * 1.15) return 0;
    return col * power * min(0.0040 / (R * R), 14) * smoothstep(R * 1.08, R * 0.84, d) * (0.55 + 0.80 * smoothstep(R * 0.30, R * 0.95, d));
}

static const float2 End = float2(0.18, -0.16); // where the street disappears

float3 city(float2 p, float t, float blur)
{
    float2 v = p - End;
    float3 c = lerp(float3(0.024, 0.032, 0.075), float3(0.004, 0.010, 0.030), smoothstep(-0.1, 1.0, p.y));
    // houses left and right, lower towards the end
    float side = abs(v.x), roof = 0.10 + side * (0.62 + 0.30 * noise1(floor(log(side + 0.06) * 3.2) * 7.7 + (v.x > 0 ? 50 : 0)));
    float wall = smoothstep(blur * 0.8, -blur * 0.8, v.y - roof) * smoothstep(0.0, blur + 0.05, side);
    c = lerp(c, float3(0.012, 0.012, 0.026) + float3(0.050, 0.020, 0.012) * exp(-max(v.y, 0) * 2.6) * (0.7 + 0.6 * noise2(p * 4)), wall * 0.9);
    // the wet road, and the light at the end of the street
    float road = smoothstep(blur * 0.6, -blur * 0.6, v.y + 0.02 + side * 0.10);
    c = lerp(c, float3(0.020, 0.017, 0.026), road * 0.8);
    c += float3(0.42, 0.17, 0.060) * exp(-length(v * float2(1.0, 1.5)) * 3.4);
    c += float3(0.28, 0.105, 0.035) * road * exp(-sq(v.x / (0.10 - v.y * 0.75)) * 1.3) * 0.75;

    [loop] for (int i = 0; i < 26; i++) // street lamps
    {
        int k = i / 2;
        float z = 0.42 * pow(1.34, k), s = i % 2 ? 1 : -1;
        float2 at = End + float2(s * 0.80, 0.52) / z * 0.62;
        float R = max(blur * lerp(1.25, 0.42, sat(k / 9.0)), 0.004);
        if (at.y > 1.5) continue;
        c += disc(p, at, R, float3(1.0, 0.45, 0.115), 0.95 * lerp(1.1, 0.30, sat(k / 10.0)));
        c += float3(1.0, 0.42, 0.11) * 0.030 * exp(-length(p - at) * 5) ;
        // their light on the wet road
        float2 q = p - float2(at.x, 2 * End.y - at.y * 0.62 - 0.10);
        c += float3(1.0, 0.42, 0.11) * road * 0.085 * exp(-sq(q.x / (R * 0.9)) - sq(q.y / (R * 4.2)));
    }
    [loop] for (int j = 0; j < 14; j++) // cars: white ones come, red ones go
    {
        bool come = j % 2 == 0;
        float s = frac(t * (come ? 2 : 1) + j / 14.0 * (come ? 2 : 1) + rnd(j) * 0.07);
        float z = come ? 0.50 * pow(16.0, 1 - s) : 0.50 * pow(16.0, s);
        float lane = come ? -0.30 : 0.34, show_ = smoothstep(0, 0.12, s) * smoothstep(1, 0.93, s);
        float R = max(blur * lerp(1.15, 0.36, sat(log(z * 2) / 2.8)), 0.004), power = show_ * lerp(1.15, 0.34, sat(log(z * 2) / 2.8));
        float3 col = come ? float3(1.0, 0.86, 0.66) : float3(1.0, 0.045, 0.035);
        [unroll] for (int w = -1; w <= 1; w += 2)
        {
            float2 at = End + float2(lane + w * 0.105, -0.34) / z * 0.62;
            c += disc(p, at, R, col, power);
            float2 q = p - at + float2(0, R * 3.4);
            c += col * power * 0.075 * exp(-sq(q.x / (R * 0.8)) - sq(q.y / (R * 3.2)));
        }
    }
    [loop] for (int m = 0; m < 58; m++) // windows and signs on the houses
    {
        float3 r = rnd3(int2(m, 11));
        float2 r2 = rnd2(int2(m, 12));
        float z = 0.46 * pow(9.0, r.x), s = m % 2 ? 1 : -1;
        float2 at = End + float2(s * (1.02 + 0.10 * r2.y), 0.06 + 1.05 * r.y * r.y) / z * 0.62;
        float3 col = r.z < 0.55 ? float3(1.0, 0.60, 0.26) : r.z < 0.70 ? float3(0.10, 0.52, 1.0) : r.z < 0.82 ? float3(1.0, 0.10, 0.42) : r.z < 0.91 ? float3(0.06, 0.85, 0.62) : float3(1.0, 0.09, 0.06);
        float power = (0.10 + 0.42 * r2.x * r2.x) * (m % 9 == 0 ? 0.3 + 0.7 * smoothstep(-0.2, 0.2, wave(t, 3 + m % 4, r.x)) : 1);
        c += disc(p, at, max(blur * lerp(1.0, 0.45, sat(log(z * 2) / 2.6)), 0.004), col, power);
    }
    return c;
}

float3 pre(int which, float2 p, float t) { return city(p, t, which == 0 ? 0.088 : 0.030); }

// A drop: part of a ball, R wide, `high` in the middle. Keeps the highest one, with its slope.
void drop(float2 d, float2 shape, float R, float high, inout float3 top)
{
    float2 m = d * shape / max(R, 1e-5);
    float e = dot(m, m);
    if (e >= 1) return;
    float up = sqrt(1 - e);
    if (up * high > top.z) top = float3(-high / max(R, 1e-5) * m * shape / max(up, 0.05), up * high);
}

// The water on the glass: slope, height, and how much of the mist it has wiped away.
float4 water(float2 p, float t)
{
    float3 top = 0;
    float clear_ = 0;
    // small ones that stay, appear and dry up
    [loop] for (int l = 0; l < 3; l++)
    {
        float s = l == 0 ? 0.150 : l == 1 ? 0.070 : 0.030;
        float2 g = p / s + l * 41.3;
        int2 k = (int2)floor(g);
        [loop] for (int y = -1; y <= 1; y++) [loop] for (int x = -1; x <= 1; x++)
        {
            int2 id = k + int2(x, y);
            float3 r = rnd3(id + 400 * l);
            float2 q = rnd2(id + 9000 + l);
            if (q.x > (l == 0 ? 0.40 : l == 1 ? 0.42 : 0.55)) continue;
            float life = frac(t * (1 + (int)(q.y * 2.99)) + r.z);
            float size = (0.11 + 0.24 * r.z * r.z) * smoothstep(0, 0.05, life) * (1 - 0.75 * smoothstep(0.55, 1.0, life)) * smoothstep(1.0, 0.985, life);
            float2 d = (g - id - 0.2 - 0.6 * r.xy) * s;
            drop(d, float2(1, d.y > 0 ? 1 : 0.88), size * s, size * s, top);
        }
    }
    // big ones that run down, stopping and starting
    [loop] for (int m = 0; m < 3; m++)
    {
        float w = m == 0 ? 0.37 : m == 1 ? 0.26 : 0.19;
        int k = (int)floor(p.x / w + m * 7.3);
        [loop] for (int i = -1; i <= 1; i++) [loop] for (int j = 0; j < 2; j++)
        {
            int2 id = int2((k + i) * 2 + j, 60 + m);
            float3 r = rnd3(id);
            float2 q = rnd2(id + 5000);
            int runs = 1 + (int)(q.x * 2.99);
            float life = frac(t * runs + r.z + j * 0.5);
            int stops = 5 + (int)(r.x * 5);
            float y = 1.35 - 2.75 * (life + 0.93 * sin(TAU * stops * life) / (TAU * stops) * (0.5 + 0.5 * r.y)) ;
            float x0 = (k + i + 0.2 + 0.6 * r.x - m * 7.3) * w;
            float bend = (noise1(p.y * 5.5 + r.y * 90) - 0.5) * 0.055 + (noise1(p.y * 17 + r.x * 70) - 0.5) * 0.012;
            float size = w * (0.070 + 0.060 * q.y);
            float2 d = p - float2(x0 + (noise1(y * 5.5 + r.y * 90) - 0.5) * 0.055 + (noise1(y * 17 + r.x * 70) - 0.5) * 0.012, y);
            float tail = d.y > 0 ? 0.62 : 1.0;                                     // pointed at the top
            drop(d, float2(1 + 0.55 * sat(d.y / size), tail), size, size * 1.15, top);
            // the way it came
            float above = p.y - y, side = abs(p.x - x0 - bend);
            if (above > 0)
            {
                float fresh = exp(-above * 1.35);
                clear_ = max(clear_, smoothstep(size * 0.95, size * 0.45, side) * smoothstep(0, size, above) * fresh);
                // small drops left behind
                float gy = p.y / (size * 1.9);
                int bead = (int)floor(gy);
                float2 b = rnd2(int2(bead, id.x * 31 + m));
                float bs = size * (0.18 + 0.32 * b.x) * fresh * smoothstep(0, size * 2, above) * step(b.y, 0.72);
                float2 bd = float2(p.x - x0 - bend - (b.y - 0.35) * size * 0.35, (gy - bead - 0.5) * size * 1.9);
                drop(bd, 1, bs, bs, top);
            }
        }
    }
    return float4(top, clear_);
}

float3 scene(float2 p, float t)
{
    float4 w = water(p, t);
    float wet = smoothstep(0.0003, 0.0022, w.z);
    float2 slope = clamp(w.xy, -2.2, 2.2);

    float mist = 0.5 + 0.5 * fbm(p * 1.4 + 3, 4);
    float3 c = early(0, p);
    float haze = (0.45 + 0.55 * mist) * (1 - 0.90 * w.w);
    c = c * (1 - 0.30 * haze) + (float3(0.018, 0.022, 0.036) + dot(c, 0.33) * 0.10) * haze;       // breath on the glass
    c += rain(p, t, 0.30, 0.10) * float3(0.026, 0.032, 0.046);

    if (wet > 0)
    {
        float2 q = float2(End.x + p.x * 0.25, End.y + 0.06) - slope * float2(0.60, 0.42);
        float3 in_ = early(1, q);
        float round_ = length(slope);
        in_ *= 1 - 0.50 * smoothstep(1.0, 2.2, round_);                                            // dark rim
        in_ += float3(0.45, 0.52, 0.72) * pow(sat(1 - length(slope - float2(-0.55, -0.80)) * 1.8), 3) * 0.5;  // light on top
        in_ += float3(0.040, 0.055, 0.110) * smoothstep(0.1, 1.6, -slope.y);                       // sky, upside down
        c = lerp(c, in_, wet);
    }
    return c * 1.45;
}
