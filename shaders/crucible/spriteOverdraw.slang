// The editor's Overdraw step (ADR 0185): how many sprites are drawn over each
// pixel, counted by their squares as overdraw.slang's particles are. A
// material that moves its corners is counted where they were.
import slag;
import crucible.sprite;

[shader("vertex")]
SpriteVaryings spriteOverdrawVertex(uint vertex : SV_VertexID, uint instance : SV_InstanceID)
{
    return spriteVertexMain<DefaultSprite>(vertex, instance);
}

[shader("fragment")]
float spriteOverdrawPixel(SpriteVaryings v) : SV_Target
{
    return 1.0;
}
