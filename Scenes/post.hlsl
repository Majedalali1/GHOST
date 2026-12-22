// The way from a scene's light to the finished picture: several looks per pixel, glow, film curve.
float4 cover(uint i : SV_VertexID) : SV_Position { return float4(i == 1 ? 3 : -1, i == 2 ? -3 : 1, 0, 1); }

float4 draw(float4 at : SV_Position) : SV_Target
{
    static const float2 Spots[4] = { float2(-0.125, -0.375), float2(0.375, -0.125), float2(-0.375, 0.125), float2(0.125, 0.375) };
    float3 sum = 0;
    float weight = 0;
    int n = (int)Samples;
    [loop] for (int i = 0; i < n; i++)
    {
        float2 q = at.xy + (n == 1 ? 0 : n == 2 ? (i ? 0.25 : -0.25) : n > 4 ? frac(0.5 + (i + 1) * float2(0.7548777, 0.5698403)) - 0.5 : Spots[i]);
        Look = i; Spot = at.xy;
        float3 c = max(0, scene(float2(2 * q.x - Res.x, Res.y - 2 * q.y) / Res.y, frac(Phase + Frame * 0.5 * i / n)));
        float w = 1 / (1 + max(c.r, max(c.g, c.b)));   // so that one very bright look doesn't leave a jagged edge
        sum += c * w;
        weight += w;
    }
    return float4(min(sum / weight, 60), 1);
}

#ifdef PRE
float4 before(float4 at : SV_Position) : SV_Target
{
    float2 p = float2(2 * at.x - Res.x, Res.y - 2 * at.y) / Res.y * Margin;
    return float4(clamp(pre((int)Gain, p, frac(Phase + Frame * 0.25)), 0, 60), 1);
}
#endif

float4 shrink(float4 at : SV_Position) : SV_Target
{
    float2 uv = at.xy / Res;
    float3 c = 0;
    float2 s = max(Texel, 0.5 / Res);
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++) c += A.SampleLevel(Soft, uv + float2(x, y) * s, 0).rgb * (2 - abs(x)) * (2 - abs(y));
    c /= 16;
    return float4(c, 1);
}

float4 grow(float4 at : SV_Position) : SV_Target
{
    float2 uv = at.xy / Res;
    float3 c = 0;
    [unroll] for (int y = -1; y <= 1; y++) [unroll] for (int x = -1; x <= 1; x++) c += A.SampleLevel(Soft, uv + float2(x, y) * Texel, 0).rgb * (2 - abs(x)) * (2 - abs(y));
    return float4(lerp(B.SampleLevel(Soft, uv, 0).rgb, c / 16, 0.62), 1);
}

float3 film(float3 x) { x *= 0.62; return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14)); }

#ifndef GLOW
#define GLOW 0.16
#endif
#ifndef VIGNETTE
#define VIGNETTE 0.32
#endif

float4 finish(float4 at : SV_Position) : SV_Target
{
    float2 uv = at.xy / Res, p = uv * 2 - 1;
    float3 c = lerp(A.Load(int3(at.xy, 0)).rgb, B.SampleLevel(Soft, uv, 0).rgb, GLOW);
    c *= 1 - VIGNETTE * sq(dot(p, p) * 0.5);
    c = pow(film(c), 1 / 2.2);
    // Dark skies have fewer than ten steps in 8 bits: a pattern that stands still hides them, and costs the video next to nothing.
    float grain = frac(52.9829189 * frac(dot(floor(at.xy), float2(0.06711056, 0.00583715))));
    return float4(c + (grain - 0.5) / 255 * 1.6, 1);
}
