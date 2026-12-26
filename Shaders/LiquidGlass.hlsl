// Liquid glass: refracts a live capture of whatever is behind the panel.
// Rebuild with build.ps1 (fxc /T ps_3_0 /E main).
sampler2D Input    : register(s0);
sampler2D Backdrop : register(s1);

float4 Shape  : register(c0);  // body width, body height, corner exponent, local -> window scale
float4 Radii  : register(c1);  // top-left, top-right, bottom-right, bottom-left
float4 Map    : register(c2);  // body origin in window units, window size
float4 Tint   : register(c3);  // rgb, amount
float4 Optics : register(c4);  // refraction px, bevel px, chromatic amount, saturation
float4 Light  : register(c5);  // rim, shadow strength, glass on/off, shadow size
float4 Blob   : register(c6);  // second shape: centre from body centre, half size (0 = none)
float4 Blob2  : register(c7);  // second shape: radius, merge softness, overall opacity
float4 Area   : register(c8);  // drawn rectangle relative to the body's top-left
float4 Glow   : register(c9);  // pointer from body centre, radius, strength
float4 Wash   : register(c10); // colour wash rgb, amount

float Box(float2 p, float2 b, float r, float n)
{
    float2 q = abs(p) - b + r, m = max(q, 0);
    // An exponent above 2 gives continuous corners that ease into the straight edges.
    float l = n > 2.02 ? pow(pow(m.x, n) + pow(m.y, n) + 1e-5, 1 / n) : length(m);
    return min(max(q.x, q.y), 0) + l - r;
}

float Sdf(float2 p)
{
    float r = p.x > 0 ? (p.y > 0 ? Radii.z : Radii.y) : (p.y > 0 ? Radii.w : Radii.x);
    float d = Box(p, Shape.xy * 0.5, r, Shape.z);
    float e = Box(p - Blob.xy, Blob.zw, Blob2.x, 2);
    float k = max(Blob2.y, 0.001);
    float h = saturate(0.5 + 0.5 * (e - d) / k);           // smooth union: the two shapes pull together like drops
    return Blob.z > 0 ? lerp(e, d, h) - k * h * (1 - h) : d;
}

float3 Behind(float2 p)
{
    float2 win = Map.xy + (p + Shape.xy * 0.5) * Shape.w;
    return tex2Dlod(Backdrop, float4(saturate(win / Map.zw), 0, 0)).rgb;
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = Area.xy + uv * Area.zw - Shape.xy * 0.5;
    float2 e = float2(0.75, 0);
    float d = Sdf(p);
    float2 g = float2(Sdf(p + e.xy) - Sdf(p - e.xy), Sdf(p + e.yx) - Sdf(p - e.yx)) / 1.5;
    float len = length(g);
    float2 n = g / max(len, 0.0001);
    d /= clamp(len, 0.7, 1.4);                             // true pixel distance near the edge, for clean antialiasing
    float cover = saturate(0.5 - d);

    float s = Light.w > 0 ? saturate(1 - max(d - n.y * Light.w * 0.18, 0) / Light.w) : 0;
    float shadow = s * s * s * Light.y * (1 - cover);

    // Convex bevel: flat in the middle, bending harder toward the rim.
    float t = saturate(1 + d / max(Optics.y, 1));
    float bend = (1 - sqrt(saturate(1 - t * t))) * Optics.x;
    float3 c;
    c.r = Behind(p - n * bend * (1 + Optics.z)).r;
    c.g = Behind(p - n * bend).g;
    c.b = Behind(p - n * bend * (1 - Optics.z)).b;

    float lum = dot(c, float3(0.2126, 0.7152, 0.0722));
    c = saturate(lerp(lum.xxx, c, Optics.w));
    c = lerp(c, Tint.rgb, Tint.a);
    c = lerp(Tint.rgb, c, Light.z);

    float2 wp = (p + Shape.xy * float2(0.36, 0.30)) / (Shape.xy * float2(0.95, 1.05));
    float wash = saturate(1 - dot(wp, wp)) * Wash.a;
    c = lerp(c, Wash.rgb, wash);

    // Two-sided specular rim from the top left, brightened where the pointer is.
    float2 gp = p - Glow.xy;
    float touch = exp(-dot(gp, gp) / max(Glow.z * Glow.z, 1)) * Glow.w;
    float facing = dot(n, float2(-0.552, -0.834));
    float spec = facing * facing * (facing > 0 ? 1 : 0.62) + 0.10 + touch * 0.9;
    float rim = saturate(1.05 - abs(d + 0.75));
    float inner = t * t * t * t;
    c += (rim * spec * 0.9 + inner * spec * 0.17) * Light.x + touch * 0.10 * Light.x;
    c *= 1 - saturate(1 - abs(d + 2.2) / 1.6) * 0.10 * Light.x;   // faint dark line under the rim gives it thickness

    float a = cover * Blob2.z;
    return float4(saturate(c) * a, a + shadow * Blob2.z);
}
