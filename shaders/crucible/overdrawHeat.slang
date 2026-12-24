// The second half of the editor's Overdraw step (ADR 0185): the layers
// overdraw.slang counted, as colors. A file of its own: the engine's modules
// have constants too, and D3D12 numbers them all together.
import slag;

struct HeatConstants
{
    uint layers; // Texture2D<float>
};
[[vk::push_constant]] ConstantBuffer<HeatConstants> heat;

[shader("vertex")]
float4 heatVertex(uint vertex : SV_VertexID) : SV_Position
{
    const float2 corner = float2((vertex << 1) & 2, vertex & 2);
    return float4(corner * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
}

// Dark to light, so more is always brighter: 1 layer indigo, 4 magenta,
// 8 orange, 16 and more pale yellow; nothing, near black.
[shader("fragment")]
float4 heatPixel(float4 position : SV_Position) : SV_Target
{
    static const float3 colors[5] = { float3(0.004, 0.004, 0.008), float3(0.035, 0.012, 0.16), float3(0.42, 0.03, 0.2),
                                      float3(0.95, 0.24, 0.03), float3(1.0, 0.95, 0.6) };
    static const float stops[5] = { 0.0, 1.0, 4.0, 8.0, 16.0 };
    const float count = heapResource<Texture2D<float>>(heat.layers).Load(int3(int2(position.xy), 0));
    float3 color = colors[0];
    for (int i = 1; i < 5; ++i)
    {
        color = lerp(color, colors[i], saturate((count - stops[i - 1]) / (stops[i] - stops[i - 1])));
    }
    return float4(color, 1.0);
}
