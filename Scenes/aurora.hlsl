#define GLOW 0.16
#define PRE 1
static const float Shore = -0.30;

float curtain(float2 q, float t)
{
    float2 w = float2(noise3(float3(q * 0.42, t * 2), 2), noise3(float3(q * 0.42 + 7.7, t * 2), 2));
    q += w * 1.25;
    float a = noise3(float3(q * float2(0.75, 0.33) + 3.3, t * 3), 3);
    float line_ = pow(sat(1 - abs(a) * 1.7), 7);
    return line_ * smoothstep(-0.45, 0.25, noise3(float3(q * 0.32 + 20, t * 2), 2) + 0.10);
}

float3 lights(float2 p, float t)
{
    float up = p.y - Shore + 0.02;
    if (up < 0.03) return 0;
    float2 dir = float2(p.x, 1.25) / (up + 0.16);
    float3 sum = 0;
    float shake = rnd((int2)floor(p * 260 + 999));
    [loop] for (int i = 0; i < 44; i++)
    {
        float k = (i + shake) / 44.0, high = 0.62 + 0.55 * k;
        float2 q = dir * high * 0.62;
        float d = curtain(q + float2(0, 1.5), t);
        float rays = 0.70 + 0.75 * noise3(float3(q.x * 5.5, q.y * 0.8, t * 6), 6) + 0.40 * noise3(float3(q.x * 15, q.y * 2, t * 10), 10);
        float3 col = lerp(float3(0.10, 1.0, 0.42), float3(0.10, 0.55, 0.85), smoothstep(0.1, 0.45, k));
        col = lerp(col, float3(0.75, 0.16, 0.75), smoothstep(0.35, 0.95, k));
        sum += col * d * rays * exp(-k * 2.7) * smoothstep(0, 0.05, k);
    }
    sum *= 0.17 * smoothstep(0.03, 0.30, up);
    return sum / (1 + 0.62 * max(sum.g, sum.b));      // never so bright that the colour goes
}

float3 pre(int which, float2 p, float t) { return lights(p, t); }

float3 heaven(float2 p, float t)
{
    float y = p.y - Shore;
    float3 c = lerp(float3(0.020, 0.075, 0.095), float3(0.004, 0.010, 0.032), smoothstep(0, 0.9, y));
    float3 a = early(0, p);
    [loop] for (int l = 0; l < 3; l++)
    {
        float2 g = p * (13 + 13 * l) + l * 9.1;
        int2 k = (int2)floor(g);
        float3 r = rnd3(k + 55 * l);
        float2 d = g - k - 0.15 - 0.7 * r.xy;
        c += pow(r.z, 16) * exp(-dot(d, d) * 520) * 3.2 * (0.7 + 0.3 * wave(t, 3 + (int)(r.x * 7), r.y)) * float3(0.85, 0.93, 1.1) / (1 + dot(a, 2));
    }
    return c + a;
}

float ridge(float x, float seed, int oct = 6) { float s = 0, a = 0.5; x += seed; [loop] for (int i = 0; i < oct; i++) { s += a * (1 - abs(2 * noise1(x) - 1)); x = x * 2.03 + 11.7; a *= 0.5; } return s; }

float pine(float2 p, float w, float tall, int seed) // how much of a tree is here; p.y from the ground
{
    float best = 0;
    int k = (int)floor(p.x / w);
    [loop] for (int i = -2; i <= 2; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        float h = tall * (0.45 + 0.75 * r.x), x = p.x - (k + i + 0.2 + 0.6 * r.y) * w, y = p.y / h;
        if (y > 1.02) continue;
        float tier = frac(y * (8 + 4 * r.z) + 0.12 * sin(x * 260 / tall * 0.2));
        float half_ = h * 0.17 * pow(sat(1 - y), 0.85) * (0.45 + 0.55 * (1 - tier)) + h * 0.006;
        half_ *= 0.85 + 0.3 * noise1(p.y * 230 / tall * 0.4 + r.x * 90 + (x > 0 ? 40 : 0));
        best = max(best, smoothstep(0.0025, -0.0015, abs(x) - half_));
    }
    return best;
}

float3 land(float2 p, float t, float3 c)
{
    float y = p.y - Shore;
    float3 shine = float3(0.05, 0.30, 0.20) * (0.9 + 0.1 * wave(t, 2, 0));
    float far = 0.10 + 0.30 * sq(ridge(p.x * 0.85, 4.1)) * smoothstep(-0.4, 0.8, abs(p.x + 0.15) + 0.35);
    if (y < far)
    {
        float sx = p.x + (far - y) * 0.55 * noise2(p * float2(5, 9)) + (far - y) * 0.35;
        float slope = 1.6 * (ridge((sx + 0.03) * 0.85, 4.1, 3) - ridge((sx - 0.03) * 0.85, 4.1, 3)) + 0.05 * noise2(p * float2(30, 45));
        float snow = smoothstep(0.02, 0.10, y - 0.05 + 0.06 * noise2(p * 22)) ;
        float3 rock = float3(0.010, 0.022, 0.032), white = float3(0.055, 0.105, 0.125) + shine * 0.22;
        c = lerp(rock, white * (0.75 + sat(slope * 7) * 0.9 - sat(-slope * 7) * 0.55), snow);
        c = lerp(c, float3(0.018, 0.055, 0.065), exp(-y * 16) * 0.8);
    }
    float hill = 0.030 + 0.075 * ridge(p.x * 0.6, 21.3) * smoothstep(0.1, 1.5, abs(p.x - 0.1));
    float tr = pine(float2(p.x, y - hill * 0.6), 0.030, 0.085, 5);
    c = lerp(c, float3(0.004, 0.012, 0.015), max(tr, smoothstep(0.002, -0.002, y - hill * 0.6)));
    return c;
}

float3 scene(float2 p, float t)
{
    float3 c;
    if (p.y > Shore) c = land(p, t, heaven(p, t));
    else
    {
        // the lake: everything upside down, stretched by small waves
        float near_ = (Shore - p.y) / (1 + Shore);
        float2 w = float2(p.x / (near_ + 0.10) * 0.9, 1 / (near_ + 0.10));
        float ripple = fbmt(w * float2(2.2, 3.4), t, 8, 3) + 0.5 * fbmt(w * float2(5, 9) + 3, t, 12, 2);
        float2 m = float2(p.x + ripple * 0.010 * (0.4 + near_ * 2), 2 * Shore - p.y + abs(ripple) * 0.05 * (0.15 + near_) );
        c = land(m, t, heaven(m, t));
        c = c * lerp(0.62, 0.36, near_) + float3(0.001, 0.005, 0.008);
        c += float3(0.02, 0.10, 0.09) * exp(-near_ * 30) * 0.45;   // mist where water and land meet
    }
    // trees close by, left and right
    float edge_ = smoothstep(0.62, 1.75, abs(p.x + 0.12));
    float front = pine(float2(p.x * 1.0 + 3.0, p.y + 1.10 - 0.10 * edge_), 0.115, 0.25 + 0.95 * edge_, 77);
    front = max(front, smoothstep(0.004, -0.004, p.y + 1.02 - 0.16 * edge_ - 0.025 * noise1(p.x * 14)));
    return lerp(c, float3(0.0010, 0.0030, 0.0042), front) * 1.5;
}
