// One piece of liquid glass: how far a point is from the edge -> how steep the glass is there -> how much it bends what's
// behind it. Built into Assets/glass.ps by tools/glass.py (Windows' own compiler); WPF runs it on the graphics card.
sampler2D Picture : register(s0); // what's behind this piece, its margin included, already as frosted as it should be

float4 Size : register(c0);  // width and height with the margin around, the margin, one screen pixel
float4 Shape : register(c2); // corner radius, width of the bent edge, how far it bends, how clear the edge is
float4 Tint : register(c3);
float4 Look : register(c4);  // edge light, soft inner light, shadow, saturation
float4 Lamp : register(c5);  // where the light comes from; the mouse's light, its size
float4 Mouse : register(c6); // where the mouse is on this piece

float Edge(float2 p) // below zero inside
{
    float2 q = abs(p - Size.xy * .5) - Size.xy * .5 + Size.z + Shape.x;
    return min(max(q.x, q.y), 0) + length(max(q, 0)) - Shape.x;
}

float3 Behind(float2 p)
{
    return tex2Dlod(Picture, float4(saturate(p / Size.xy), 0, 0)).rgb;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * Size.xy;
    float d = Edge(p);
    float2 n = float2(Edge(p + float2(.5, 0)) - Edge(p - float2(.5, 0)), Edge(p + float2(0, .5)) - Edge(p - float2(0, .5)));
    n /= max(length(n), 1e-4);
    float cover = smoothstep(.6 * Size.w, -.6 * Size.w, d);
    float shadow = Look.z * exp(-max(Edge(p - float2(0, Size.z * .3)), 0) / (Size.z * .3)) * smoothstep(0, .35, min(min(uv.x, 1 - uv.x) * Size.x, min(uv.y, 1 - uv.y) * Size.y) / Size.z);

    float t = saturate(-d / Shape.y);
    float2 off = -n * Shape.z * pow(1 - t, 2.6);
    // Glass bends blue a little more than red.
    float3 c = float3(Behind(p + off * 1.1).r, Behind(p + off).g, Behind(p + off * .9).b);
    c = lerp(dot(c, float3(.3, .59, .11)).xxx, c, Look.w);
    // The middle is calm so that text reads on it; nobody writes on the edge, so the light shows there.
    c = lerp(c, Tint.rgb, Tint.a * (1 - Shape.w * pow(1 - t, 1.8)));

    float to = dot(n, -Lamp.xy);
    float rim = smoothstep(1.6 * Size.w + .4, .1, -d), wide = pow(1 - t, 3);
    float near = exp(-dot(p - Mouse.xy, p - Mouse.xy) / (Lamp.w * Lamp.w)) * Lamp.z;
    float light = rim * (.16 + .95 * pow(max(to, 0), 1.6) + .55 * pow(max(-to, 0), 2.4) + near) + wide * Look.y * (.35 + .65 * max(to, 0) + near) + near * .035;
    c += light * Look.x;
    c *= 1 - .18 * wide * max(-to, 0) * (1 - rim);
    c = saturate(c);
    float a = lerp(shadow, 1, cover);
    return float4(c * cover, a);
}
