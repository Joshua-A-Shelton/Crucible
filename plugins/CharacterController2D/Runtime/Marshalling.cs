using System.Runtime.CompilerServices;

// The generated bindings pass blittable structs (a World handle, a RayHit)
// as they are, as the engine's do (ADR 0017).
[assembly: DisableRuntimeMarshalling]
