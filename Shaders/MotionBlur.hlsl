// Smears a picture along its own movement: a straight line for travel, outward from a point for growth.
sampler2D Input : register(s0);
float4 Move : register(c0);   // travel xy, growth zw, in texture units
float4 Mid : register(c1);    // the point growth starts from

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 path = Move.xy + (uv - Mid.xy) * Move.zw;
    float4 sum = 0;
    [unroll] for (int i = 0; i < 16; i++) sum += tex2Dlod(Input, float4(uv + path * ((i + 0.5) / 16 - 0.5), 0, 0));
    return sum / 16;          // colours are premultiplied, so a plain average keeps soft edges clean
}
