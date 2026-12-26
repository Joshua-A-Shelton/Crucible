// The editor's Grid and SelectionOutline steps (ADR 0067).
import slag;
import crucible.shared;

ConstantBuffer<ViewConstants> view : register(b1);

struct OverlayConstants
{
    uint ids;   // SelectionOutline: the Pick step's EntityIds (Texture2D<uint>)
    uint bits;  // the outlined entities, a bit each by index plus one (StructuredBuffer<uint>, ADR 0149)
    uint words; // how many of its words hold bits
    uint pad;
    float4 color; // the outline's, linear
};
[[vk::push_constant]] ConstantBuffer<OverlayConstants> overlay;

// One triangle covering the screen.
[shader("vertex")]
float4 overlayVertex(uint vertex : SV_VertexID) : SV_Position
{
    const float2 corner = float2((vertex << 1) & 2, vertex & 2);
    return float4(corner * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
}

struct GridOutput
{
    float4 color : SV_Target;
    float depth : SV_Depth;
};

// How close a pixel is to a line of a grid of `cell` meters, from 1 on the
// line to 0 a pixel away (antialiased by the coordinate's screen rate).
float gridLine(float2 coordinate, float cell)
{
    const float2 scaled = coordinate / cell;
    const float2 rate = max(fwidth(scaled), 1e-6);
    const float2 distance = abs(frac(scaled - 0.5) - 0.5) / rate;
    return 1.0 - min(min(distance.x, distance.y), 1.0);
}

// The ground plane (y = 0) under the view ray, depth-tested against the
// scene through the depth it writes out: 1 m lines, 10 m lines brighter,
// the X axis red and the Z axis blue, fading with distance and where lines
// would crowd closer than a few pixels. An orthographic camera looking along
// Z, a 2D view, has the same grid on its own plane (z = 0), upright: the Y
// axis green, and as clear from any distance.
[shader("fragment")]
GridOutput gridPixel(float4 position : SV_Position)
{
    const float2 ndc = position.xy / view.viewportSize * float2(2.0, -2.0) + float2(-1.0, 1.0);
    const float4 near = mul(float4(ndc, 1.0, 1.0), view.inverseViewProjection);
    const bool orthographic = view.projection[3][3] == 1.0;
    const float3 nearPoint = near.xyz / near.w;
    const float3 origin = orthographic ? nearPoint : view.cameraPosition;
    const float3 direction = orthographic ? normalize(view.inverseView[2].xyz) : normalize(nearPoint - view.cameraPosition);
    const bool upright = orthographic && abs(direction.z) > 0.9999;
    const float toward = upright ? direction.z : direction.y;
    if (abs(toward) < 1e-6)
    {
        discard;
    }
    const float t = -(upright ? origin.z : origin.y) / toward;
    if (t <= 0.0)
    {
        discard;
    }
    const float3 ground = origin + direction * t;
    const float4 clip = mul(float4(ground, 1.0), view.viewProjection);

    const float2 coordinate = upright ? ground.xy : ground.xz;
    const float2 rate = fwidth(coordinate);
    const float crowding = saturate(1.5 - max(rate.x, rate.y) * 4.0); // 1 m lines fade before they'd blur
    const float minor = gridLine(coordinate, 1.0) * crowding;
    const float major = gridLine(coordinate, 10.0);
    const float xAxis = 1.0 - min(abs(coordinate.y) / max(rate.y, 1e-6), 1.0);
    const float otherAxis = 1.0 - min(abs(coordinate.x) / max(rate.x, 1e-6), 1.0);

    float3 color = float3(0.5, 0.5, 0.5);
    float alpha = max(minor * 0.25, major * 0.5);
    if (xAxis > 0.0 || otherAxis > 0.0)
    {
        const float3 other = upright ? float3(0.15, 0.7, 0.15) : float3(0.15, 0.3, 0.9);
        color = xAxis > otherAxis ? float3(0.8, 0.15, 0.15) : other;
        alpha = max(alpha, max(xAxis, otherAxis) * 0.8);
    }
    const float fade = upright ? 1.0 : saturate(1.0 - length(ground - view.cameraPosition) / 120.0);
    alpha *= fade;
    if (alpha <= 0.002)
    {
        discard;
    }
    GridOutput output;
    output.color = float4(color, alpha);
    output.depth = clip.z / clip.w;
    return output;
}

// Whether an entity (its index plus one; 0 is nothing) is outlined: its bit.
bool isSelected(uint id)
{
    StructuredBuffer<uint> bits = heapResource<StructuredBuffer<uint>>(overlay.bits);
    return id / 32 < overlay.words && ((bits[id / 32] >> (id % 32)) & 1u) != 0;
}

// The selection's outline: pixels within two of an edge between the
// selection's pixels and anything else's, drawn on the backbuffer.
[shader("fragment")]
float4 outlinePixel(float4 position : SV_Position) : SV_Target
{
    Texture2D<uint> ids = heapResource<Texture2D<uint>>(overlay.ids);
    uint width = 0, height = 0;
    ids.GetDimensions(width, height);
    const int2 pixel = int2(position.xy);
    const bool inside = isSelected(ids.Load(int3(pixel, 0)));
    bool edge = false;
    for (int y = -2; y <= 2 && !edge; ++y)
    {
        for (int x = -2; x <= 2 && !edge; ++x)
        {
            const int2 other = clamp(pixel + int2(x, y), int2(0, 0), int2(width - 1, height - 1));
            edge = isSelected(ids.Load(int3(other, 0))) != inside;
        }
    }
    if (!edge)
    {
        discard;
    }
    return overlay.color;
}
