#define GLOW 0.22
float4 cell(float2 p) // xy: from the middle of the six-sided tile, zw: which tile
{
    const float2 s = float2(1, 1.7320508);
    float2 a = floor(p / s + 0.5), b = floor(p / s) + 0.5;
    float2 x = p - a * s, y = p - b * s;
    return dot(x, x) < dot(y, y) ? float4(x, a * 2) : float4(y, b * 2);
}
float edge(float2 h) { h = abs(h); return 0.5 - max(h.x, dot(h, float2(0.5, 0.8660254))); }

float lift(int2 id, float t)
{
    float r = rnd(id + 300);
    float a = 0.5 + 0.5 * wave(t, 1 + (int)(r * 2), rnd(id));
    float ring = length(float2(id.x * 0.5, id.y * 0.866)) * 0.09;
    return 0.55 * sq(a) + 0.45 * pow(0.5 + 0.5 * cos(TAU * (ring - t * 2)), 6);
}

float3 scene(float2 p, float t)
{
    // the wall seen a little from the side
    float2 q = mul(turn(-0.21), p);
    float depth = 1 + 0.16 * q.x + 0.10 * q.y;
    q = q / depth * 4.1 + float2(0.3, 0.1);

    float3 c = 0;
    float4 h = cell(q);
    int2 id = (int2)round(h.zw);
    float up = lift(id, t);
    float d = edge(h.xy);
    float2 at = q - h.xy;

    // colour runs over the wall once per loop
    float where_ = at.x * 0.055 + at.y * 0.035 + 0.05 * wave(t, 1, at.y * 0.05);
    float3 glow = hue(where_ - t);
    glow = lerp(glow, dot(glow, 0.33), 0.12);
    glow = pow(glow, 1.5) * float3(1.15, 0.85, 1.25);

    float gap = 0.035;
    float face = smoothstep(gap, gap + 0.012, d);
    // which of the six sides is nearest: for the light on the bevel
    float2 a = h.xy, side = float2(sign(a.x), 0);
    float best = abs(a.x);
    float2 e1 = float2(0.5, 0.8660254) * sign(dot(a, float2(0.5, 0.8660254))), e2 = float2(0.5, -0.8660254) * sign(dot(a, float2(0.5, -0.8660254)));
    if (dot(a, e1) > best) { best = dot(a, e1); side = e1; }
    if (dot(a, e2) > best) side = e2;
    float bevel = smoothstep(0.105, 0.09, d) * face;
    float light = 0.5 + 0.5 * dot(side, normalize(float2(-0.6, 0.8)));

    float brushed = 0.5 + 0.5 * noise2(mul(turn(0.6), q) * float2(3, 60));
    float3 metal = float3(0.020, 0.023, 0.032) * (0.55 + 0.9 * up) * (0.85 + 0.3 * brushed);
    metal *= 0.75 + 0.5 * dot(h.xy, float2(-0.6, 0.9));
    metal += bevel * (0.012 + 0.10 * light * light) * lerp(float3(0.5, 0.6, 0.8), glow * 2, 0.55);
    float sheen = exp(-sq((at.x * 0.9 + at.y * 0.5 + h.x * 0.6 - lerp(-14, 14, t)) * 0.8));
    metal += sheen * 0.05 * float3(0.8, 0.9, 1) * (0.4 + 0.6 * brushed);
    metal += glow * exp(-d * 9) * 0.16 * (0.3 + up);         // light from the gap onto the tile
    c = metal * face;

    float strength = 0.55 + 2.4 * up;
    c += (1 - face) * glow * strength * (0.5 + 0.5 * smoothstep(0, gap, d));
    // some tiles are lit from inside
    float on = smoothstep(0.90, 0.97, rnd(id + 900)) * (0.25 + 0.75 * sq(0.5 + 0.5 * wave(t, 1, rnd(id + 40))));
    float inner = edge(h.xy * 1.45);
    c += on * glow * (smoothstep(0.03, 0.0, abs(inner - 0.03)) * 1.6 + smoothstep(0, 0.2, inner) * 0.10);
    return c * 1.25;
}
