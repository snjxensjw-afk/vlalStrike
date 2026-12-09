using System.Numerics;
using VlalStrike.Server;

namespace VlalStrike.Tests;

internal static class BvhRaycastTests
{
    public static void Register()
    {
        Program.AddTest(("raycast: axis-parallel rays on BVH bounds remain valid and distances are metres", AxisParallelBoundaryAndDistance));
        Program.AddTest(("raycast: malformed and zero-length rays fail closed", InvalidRayInputs));
    }

    private static Bvh MakeBoundaryTriangle()
    {
        Tri tri = new()
        {
            A = new Vector3(0f, -1f, 5f),
            B = new Vector3(2f, -1f, 5f),
            C = new Vector3(0f, 1f, 5f),
            Normal = Vector3.UnitZ,
            Min = new Vector3(0f, -1f, 5f),
            Max = new Vector3(2f, 1f, 5f)
        };
        return new Bvh(new[] { tri });
    }

    private static void AxisParallelBoundaryAndDistance()
    {
        Bvh bvh = MakeBoundaryTriangle();
        // X is parallel to the ray and the origin is exactly on the BVH's
        // minimum-X face. The old reciprocal slab test formed 0 * infinity.
        Check.True(bvh.Raycast(Vector3.Zero, new Vector3(0f, 0f, 4f), 10f,
            out float distance, out _), "axis-parallel boundary ray should hit");
        Check.Near(5f, distance, 1e-4f, "non-unit direction must still report metres");
    }

    private static void InvalidRayInputs()
    {
        Bvh bvh = MakeBoundaryTriangle();
        Check.False(bvh.Raycast(new Vector3(float.NaN, 0f, 0f), Vector3.UnitZ, 10f,
            out _, out _), "non-finite origin must be rejected");
        Check.False(bvh.Raycast(Vector3.Zero, new Vector3(float.PositiveInfinity, 0f, 1f), 10f,
            out _, out _), "non-finite direction must be rejected");
        Check.False(bvh.Raycast(Vector3.Zero, Vector3.Zero, 10f,
            out _, out _), "zero direction must be rejected");
        Check.False(bvh.Raycast(Vector3.Zero, Vector3.UnitZ, float.NaN,
            out _, out _), "non-finite distance must be rejected");
        Check.False(bvh.Raycast(Vector3.Zero, Vector3.UnitZ, -1f,
            out _, out _), "negative distance must be rejected");
    }
}
