#define GLOW 0.26
#define PRE 2
// A tree of light over ruined lands.
static const float2 Foot = float2(0.42, -0.16);
static const float2 knight_[58] = { float2(0,1), float2(.035,.985), float2(.055,.95), float2(.055,.90), float2(.04,.872), float2(.085,.862), float2(.135,.845), float2(.16,.80), float2(.168,.74), float2(.186,.64), float2(.205,.55), float2(.215,.50), float2(.195,.48), float2(.175,.50), float2(.155,.58), float2(.137,.66), float2(.127,.60), float2(.15,.42), float2(.175,.25), float2(.195,.12), float2(.165,.10), float2(.14,.13), float2(.115,.085), float2(.095,.11), float2(.088,.03), float2(.10,0), float2(.045,0), float2(.04,.03), float2(.035,.11), float2(.01,.14),
    float2(-.02,.10), float2(-.035,.03), float2(-.045,0), float2(-.10,0), float2(-.09,.03), float2(-.085,.10), float2(-.12,.07), float2(-.15,.12), float2(-.19,.08), float2(-.18,.25), float2(-.148,.42), float2(-.127,.60), float2(-.137,.66), float2(-.16,.56), float2(-.175,.47), float2(-.195,.46), float2(-.21,.49), float2(-.20,.60), float2(-.182,.72), float2(-.166,.80), float2(-.135,.845), float2(-.085,.862), float2(-.04,.872), float2(-.055,.90), float2(-.055,.95), float2(-.035,.985), float2(-.02,.995), float2(-.01,1) };
SHAPE(knight, 58)

float2 boughs(float2 p, float t) // the tree: distance to its wood, and how far out
{
    p = (p - Foot) / 0.98;
    p.x += 0.018 * noise2(p * 3.1 + 3) + 0.03 * p.y * noise1(p.y * 3 + 2) - 0.012;
    float d = bone(p, float2(0, -0.1), float2(0, 0.40), 0.060 + 0.05 * exp(-max(p.y, 0) * 9), 0.036).x, out_ = 0;
    float2 q = p - float2(0, 0.36);
    float size = 0.30, w = 0.030;
    [loop] for (int i = 0; i < 7; i++)
    {
        float side = q.x < 0 ? -1 : 1;
        float a = 0.34 + 0.09 * (i % 3) + 0.42 * noise1(i * 7.3 + side * 3.1 + floor(q.y * 3) * 1.7) + 0.012 * wave(t, 2 + i % 3, i * 0.21);
        q.x = abs(q.x);
        q = mul(turn(a), q);
        q += 0.030 * float2(noise2(q * 7 + i * 5 + side), 0);
        float2 b = bone(q, 0, float2(0, size), w, w * 0.62);
        if (b.x < d) { d = b.x; out_ = i + b.y; }
        q.y -= size * 0.93;
        size *= 0.77; w *= 0.57;
    }
    return float2(d * 0.98, out_);
}

float crown(float2 p, float t)
{
    float2 q = (p - Foot - float2(0, 0.86)) / float2(0.86, 0.47);
    q.y += 0.22 * q.x * q.x;
    return smoothstep(1.12, 0.55, length(q) + 0.36 * fbmt(p * 3.0 + 2, t, 2, 5));
}

float3 pre(int which, float2 p, float t)
{
    if (which == 1)
    {
        // rays that fall from the crown
        float2 s = p - Foot - float2(0, 0.95);
        float a = s.x / (0.22 + abs(s.y));
        float r = smoothstep(-0.1, 0.75, noise3(float3(a * 5, 0.5, t * 3), 3) + 0.45 * noise3(float3(a * 14, 3.5, t * 5), 5));
        return r * exp(-length(s * float2(1.1, 0.85)) * 1.15) * smoothstep(0.10, -0.35, s.y);
    }
    // sky
    float y = p.y + 0.2;
    float3 c = lerp(float3(0.42, 0.40, 0.17), float3(0.045, 0.105, 0.095), smoothstep(0, 0.95, y));
    float2 q = float2(p.x * 0.9, 1.1) / (0.55 + max(y, 0) * 0.7);
    float n = drift(q * 1.5 + 0.6 * noise2(q * 1.3), float2(0.35, 0.05), t, 7);
    float n2 = drift(q * 1.5 + 0.6 * noise2(q * 1.3) + float2(-0.13, 0.10) * sign(p.x - Foot.x), float2(0.35, 0.05), t, 5);
    float d = length(p - Foot - float2(0, 0.75));
    float3 cloud = lerp(float3(0.030, 0.060, 0.055), float3(1.15, 0.85, 0.30), sat(0.35 + (n - n2) * 2.4) * exp(-d * 0.85));
    c = lerp(c, cloud, smoothstep(-0.05, 0.42, n) * 0.85);
    c += float3(1.25, 0.86, 0.26) * (0.55 * exp(-d * 1.7) + 0.40 * exp(-d * 4.2));
    return c;
}

float tower(float2 p, float x, float w, float h, int id)
{
    float2 q = p - float2(x, 0);
    float broken = 0.05 * noise1(q.x * 90 + id * 7) + 0.03 * step(0.5, frac(q.x / w * 1.6));
    float d = max(abs(q.x) - w * (1 + 0.10 * smoothstep(h * 0.8, h, q.y)), q.y - h + broken);
    float2 win = float2(abs(q.x) - w * 0.38, q.y - h * 0.68);
    return max(d, -max(abs(win.x) - w * 0.10, abs(win.y) - w * 0.42));
}
float ruins(float2 p, int seed) // walls, arches and towers in a row
{
    float d = 9;
    int k = (int)floor(p.x / 0.62);
    [loop] for (int i = -1; i <= 1; i++)
    {
        float3 r = rnd3(int2(k + i, seed));
        float x = (k + i + 0.5) * 0.62 + (r.x - 0.5) * 0.2;
        d = min(d, tower(p, x, 0.030 + 0.022 * r.y, 0.16 + 0.20 * r.z, k + i + seed));
        // a bridge of arches next to it
        float2 q = p - float2(x + 0.17, 0);
        float top = 0.115 + 0.035 * r.y - 0.05 * smoothstep(0.02, 0.15, q.x) * noise1(q.x * 40 + r.x * 9);
        float wall = max(abs(q.x) - 0.145, q.y - top);
        float cx = (frac(q.x / 0.058) - 0.5) * 0.058;
        float hole = max(abs(cx) - 0.019, q.y - top + 0.052);
        hole = min(hole, length(float2(cx, q.y - top + 0.052)) - 0.019);
        if (r.z > 0.25) d = min(d, max(wall, -hole));
    }
    return d;
}

float2 hem(int i, float t) // the outline of the cape: down its left side, along the torn end, up the other side
{
    float k = i < 5 ? 0 : i > 12 ? 1 : (i - 4) / 9.0, l = i < 5 ? i / 4.0 : i > 12 ? (17 - i) / 5.0 : 1;
    float2 o = float2(-0.05 - 0.08 * (1 - k) * 0.4, 0.86 - 0.05 * (1 - k)) + float2(-0.40 * l * (1.25 - 0.95 * k), -l * (0.36 + 0.42 * k));
    if (i > 4 && i < 13) o += float2(-0.035, -0.045) * (i % 2 ? 1 : -0.4) * (0.6 + 0.8 * rnd(int2(i, 77)));
    return o + l * l * float2(0.016, 0.060) * (wave(t, 4, 0.42 * k - 0.45 * l) + 0.45 * wave(t, 9, 0.7 * k - 0.8 * l));
}
float stone(float2 p) // cracked rock with the light from the upper right
{
    float2 q = p * float2(6.0, 8.5) + 0.22 * noise2(p * 3) + 4;
    float a = 0, w = 0.6;
    [loop] for (int i = 0; i < 4; i++) { float n = noise2(q), m = noise2(q - float2(0.10, 0.14)); a += w * (1.6 * (n - m) + 0.55 * smoothstep(0.07, 0.0, abs(n)) * -0.55); q = mul(Twist, q) + 9; w *= 0.62; }
    return sat(0.42 + 1.5 * a);
}

float3 scene(float2 p, float t)
{
    float3 c = early(0, p), ray = early(1, p);
    // stars of dust around the crown, then the tree itself
    float cr = crown(p, t);
    float2 b = boughs(p, t);
    float shine = 0.85 + 0.15 * wave(t, 2, p.y * 0.5);
    float3 gold = lerp(float3(1.7, 0.72, 0.10), float3(3.2, 2.2, 0.85), smoothstep(0.75, 0.05, length((p - Foot - float2(0, 0.80)) * float2(0.8, 1.2))));
    float tuft = 0.5 + 0.5 * noise2(p * 26 + 0.5 * float2(wave(t, 3, p.x), wave(t, 4, p.y))), small = 0.5 + 0.5 * noise2(p * 61 + 0.7 * wave(t, 5, p.x * 0.7));
    float heap = noise2(p * 7.5 + 2) + 0.5 * noise2(p * 15 + 7), heap2 = noise2((p + float2(0.02, 0.035)) * 7.5 + 2) + 0.5 * noise2((p + float2(0.02, 0.035)) * 15 + 7); // clumps, lit from inside and above
    float leafy = cr * smoothstep(0.02, 0.50, tuft * 0.5 + small * 0.4 + cr * 0.45 + heap * 0.30);
    float3 leafs = gold * (0.22 + 0.80 * tuft * small + 0.30 * tuft) * (0.95 + 0.95 * clamp(heap - heap2, -0.7, 0.9)) * shine;
    c = lerp(c, leafs, leafy * 0.90);
    c += float3(3.0, 2.15, 0.90) * shine * (smoothstep(0.0025, -0.0035, b.x) * (0.62 + 0.38 * noise2(float2(p.x * 75 + 2 * noise2(p * 9), p.y * 7))) * max(0.10, 1.05 - 0.17 * b.y) + 0.20 * exp(-max(b.x, 0) * 46) * exp(-b.y * 0.40)) * (1 - 0.62 * leafy * smoothstep(0.4, 1.4, b.y));
    c += float3(1.25, 0.92, 0.36) * ray * 0.62;

    // the lands: rows of hills with ruins on them, mist between
    [loop] for (int k = 0; k < 5; k++)
    {
        float f = k / 4.0, base = lerp(-0.17, -0.70, f);
        float hill = base + 0.075 * (1 + f) * noise1(p.x * (1.5 + f) + k * 11.3) + 0.022 * noise1(p.x * 7 + k * 5) + 0.006 * noise1(p.x * 41 + k);
        float d = p.y - hill;
        float2 q = float2(p.x + k * 3.17, (p.y - base - 0.02) / (0.75 + 0.65 * f));
        q.x /= 0.75 + 0.65 * f;
        if (k < 4) d = min(d, ruins(q, 200 + k));
        // trees: round heads
        float g = p.x / (0.10 + 0.06 * f);
        int id = (int)floor(g);
        float3 r = rnd3(int2(id, 500 + k));
        if (r.z > 0.52 && k > 0) { float2 m = float2((g - id - 0.5) * (0.10 + 0.06 * f), p.y - hill - (0.010 + 0.012 * r.x) * (0.7 + f)); float up = 1 + 0.5 * r.x; d = min(d, length(m * float2(0.95 + 5 * max(m.y, 0) * r.x, 1.15 / up)) - (0.024 + 0.018 * r.y) * (0.7 + f) + 0.007 * noise2(m * 55 + id)); }
        float3 col = lerp(float3(0.30, 0.30, 0.13), float3(0.008, 0.016, 0.016), pow(f, 0.55));
        col *= 0.85 + 0.25 * noise2(p * float2(11, 26));
        col += float3(0.75, 0.52, 0.16) * exp(-abs(p.x - Foot.x) * 1.5) * smoothstep(0.02, -0.002, abs(d + 0.004)) * (0.5 - 0.35 * f);
        float mist = drift(float2(p.x * 1.2 + k * 4.4, p.y * 3.2), float2(0.45 * (k % 2 ? 1 : -1), 0), t, 5);
        col = lerp(col, lerp(float3(0.62, 0.52, 0.21), float3(0.075, 0.13, 0.105), sat(f * 0.75 + 0.25 * abs(p.x - Foot.x))), sat(smoothstep(0.0, 0.26, -d + 0.14 * mist) * (0.80 - 0.55 * f)));
        c = lerp(c, col, smoothstep(0.0022, -0.0022, d));
    }
    c += float3(1.1, 0.8, 0.3) * ray * 0.16;
    // a rock, and someone looking at it all
    float rock = p.y + 0.70 + 0.15 * smoothstep(-0.52, -0.22, p.x) + 0.9 * sq(max(0, p.x + 0.36)) * 3 - 0.05 * noise1(p.x * 5.3) - 0.014 * noise1(p.x * 23) - 0.09 * smoothstep(-1.0, -1.8, p.x);
    float2 u = (p - float2(-0.86, -0.675)) / 0.50;
    float2 v = u;
    float low = sat((0.55 - v.y) * 2);
    v.x += low * low * (0.030 * wave(t, 4, v.y * 0.5) + 0.016 * wave(t, 7, v.y * 0.9 + v.x) - 0.03);
    float man = knight(v) * 0.50;
    float2 sw = bone(u, float2(0.20, 0.52), float2(0.37, 0.02), 0.011, 0.006);
    man = min(man, min(sw.x, bone(u, float2(0.165, 0.475), float2(0.262, 0.508), 0.009, 0.009).x) * 0.50);
    man = min(man, bone(u, float2(0.02, 0.985), float2(-0.075 + 0.012 * wave(t, 5, 0), 0.90 + 0.01 * wave(t, 6, 0.3)), 0.020, 0.004).x * 0.50);   // the plume
    // a cape, blown to the left
    float cape = 9;
    if (u.x > -1.0 && u.x < 0.2 && u.y > -0.2 && u.y < 1.1)
    {
        bool in_ = false;
        float2 e = hem(17, t);
        [loop] for (int ci = 0; ci < 18; ci++)
        {
            float2 n = hem(ci, t), g = e - n, w = u - n, q = w - g * sat(dot(w, g) / dot(g, g));
            cape = min(cape, dot(q, q));
            if ((n.y > u.y) != (e.y > u.y) && u.x < g.x * (u.y - n.y) / g.y + n.x) in_ = !in_;
            e = n;
        }
        cape = in_ ? -sqrt(cape) : sqrt(cape);
    }
    man = min(man, cape * 0.50);
    rock = min(rock, tufts(p, p.y - rock, 0.0105, 0.105, 23, t, 0.9));
    float dark = min(rock, man);
    float3 col = float3(0.004, 0.007, 0.007) + float3(0.115, 0.098, 0.042) * stone(p) * step(rock, man) * exp(rock * 4.2);
    col += float3(1.5, 1.05, 0.36) * smoothstep(-0.010, -0.001, dark) * (0.16 + 0.55 * sat(noise2(p * 9 + 2) + 0.4)) * smoothstep(-1.75, -0.6, p.x) * (man < rock ? smoothstep(-0.10, 0.12, u.x) * smoothstep(0.02, 0.30, u.y) * 0.9 + 0.04 : 0.8);
    c = lerp(c, col, smoothstep(0.0020, -0.0020, dark));
    c = leaf(c, p, t, 0.34, float3(1.7, 0.75, 0.10), float3(3.0, 1.95, 0.5), 0.55);
    return c * 1.05;
}
