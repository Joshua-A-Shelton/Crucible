// The editor's Overdraw step (ADR 0185): how many particles are drawn over
// each pixel, counted by their squares; overdrawHeat.slang shows them.
import slag;
import crucible.shared;
import crucible.material;

[shader("vertex")]
ParticleVertex overdrawVertex(uint vertex : SV_VertexID)
{
    return particleVertexMain(vertex);
}

// One layer, added to those under it. A clear corner costs what the middle
// does, so the whole square counts.
[shader("fragment")]
float overdrawPixel(ParticleVertex v) : SV_Target
{
    return 1.0;
}
