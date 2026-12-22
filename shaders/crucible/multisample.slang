// Reading one sample of a multisampled texture: scene.Load(pixel, index),
// for the engine's own shaders. For Metal, Slang 2026.18.2 writes Load's
// coordinate as signed, which Apple's compiler refuses (shader-slang/slang
// pull request 14971, in 2026.24): with a Slang that has it, use Load again
// and delete this file (docs/open-items.md).

public T loadSample<T : ITexelElement>(Texture2DMS<T> texture, int2 pixel, uint index)
{
    __target_switch
    {
    case metal:
        __intrinsic_asm "$c$0.read(uint2($1), uint($2))$z";
    default:
        return texture.Load(pixel, index);
    }
}
