using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Vulkan;

namespace PmndrsSky.Demos;

[StructLayout(LayoutKind.Sequential)]
public struct MeshVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 Uv;
}

public sealed class SceneMesh : IDisposable
{
    public VulkanBuffer VertexBuffer { get; }
    public VulkanBuffer IndexBuffer { get; }
    public uint IndexCount { get; }

    public SceneMesh(GraphicsDevice device, ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        VertexBuffer = VulkanBuffer.CreateDeviceLocal(device, vertices, VkBufferUsageFlags.VertexBuffer);
        IndexBuffer = VulkanBuffer.CreateDeviceLocal(device, indices, VkBufferUsageFlags.IndexBuffer);
        IndexCount = (uint)indices.Length;
    }

    public void Dispose()
    {
        VertexBuffer.Dispose();
        IndexBuffer.Dispose();
    }
}

public readonly record struct PlanetCameraFrame(float AltitudeM, Vector3 Up, Vector3 PositionKm, float ViewHeightKm);
public readonly record struct PlanetSurfaceFrame(Vector3 Normal, Vector3 Position);

/// <summary>
/// Direct C# port of pmndrs/sky/src/demo/planetScaleUtils.ts.
/// </summary>
public static class PlanetScaleUtils
{
    private static readonly Vector3 DefaultOriginNormal = Vector3.UnitY;
    private static readonly Vector3 DefaultBearingRef = Vector3.UnitZ;

    public static float GetPlanetAltitudeM(in Vector3 position, in Vector3 planetCenter, float bottomRadiusM)
        => Vector3.Distance(position, planetCenter) - bottomRadiusM;

    public static PlanetCameraFrame GetPlanetCameraFrame(in Vector3 position, in Vector3 planetCenter, float bottomRadiusM)
    {
        Vector3 relativeM = position - planetCenter;
        float radiusM = relativeM.Length();
        float altitudeM = radiusM - bottomRadiusM;
        Vector3 up = radiusM > 1e-6f ? relativeM / radiusM : DefaultOriginNormal;
        Vector3 posKm = relativeM * 0.001f;
        return new PlanetCameraFrame(altitudeM, up, posKm, posKm.Length());
    }

    public static PlanetSurfaceFrame GetPlanetSurfaceFrame(
        in Vector3 planetCenter,
        float bottomRadiusM,
        float distanceM,
        float bearingRad,
        float altitudeM = 0.0f)
    {
        Vector3 originUp = DefaultOriginNormal;
        Vector3 east = Vector3.Cross(DefaultBearingRef, originUp);
        if (east.LengthSquared() < 1e-10f) east = Vector3.Cross(Vector3.UnitX, originUp);
        east = Vector3.Normalize(east);
        Vector3 north = Vector3.Normalize(Vector3.Cross(originUp, east));

        Vector3 tangent = Vector3.Normalize(north * MathF.Cos(bearingRad) + east * MathF.Sin(bearingRad));
        float angularDist = distanceM / bottomRadiusM;
        Vector3 normal = Vector3.Normalize(originUp * MathF.Cos(angularDist) + tangent * MathF.Sin(angularDist));
        Vector3 position = planetCenter + normal * (bottomRadiusM + altitudeM);
        return new PlanetSurfaceFrame(normal, position);
    }

    public static Matrix4x4 PlaceOnPlanetSurfaceMatrix(
        in Vector3 planetCenter,
        float bottomRadiusM,
        float distanceM,
        float bearingRad,
        Vector3 scale,
        float baseOffsetM)
    {
        PlanetSurfaceFrame frame = GetPlanetSurfaceFrame(planetCenter, bottomRadiusM, distanceM, bearingRad, baseOffsetM);
        Quaternion q = FromToRotation(Vector3.UnitY, frame.Normal);
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(frame.Position);
    }

    public static Quaternion FromToRotation(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        float d = Vector3.Dot(from, to);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f)
        {
            Vector3 axis = Vector3.Cross(Vector3.UnitX, from);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(Vector3.UnitZ, from);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        Vector3 c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1.0f + d));
    }
}

public sealed class SceneAssets : IDisposable
{
    private readonly GraphicsDevice _device;
    private float _builtPlanetRadiusKm = -1.0f;

    public SceneMesh SphereMesh { get; }
    public SceneMesh BoxMesh { get; }
    public SceneMesh ConeMesh { get; }
    public SceneMesh CylinderMesh { get; }
    public SceneMesh DodecahedronMesh { get; }
    public SceneMesh PlaneMesh { get; }
    public SceneMesh SkyboxSphereMesh { get; }
    public SceneMesh PlanetGroundMesh { get; private set; }
    public SceneMesh PlanetPatchMesh { get; private set; }

    public SceneAssets(GraphicsDevice device)
    {
        _device = device;
        SphereMesh = CreateUvSphere(device, 1.0f, 48, 24);
        BoxMesh = CreateBox(device, 1.0f, 1.0f, 1.0f);
        ConeMesh = CreateCone(device, 1.0f, 1.0f, 12);
        CylinderMesh = CreateCylinder(device, 1.0f, 1.0f, 12);
        DodecahedronMesh = CreateIcosahedronRock(device, 1.0f);
        PlaneMesh = CreatePlane(device, 1.0f, 48);
        SkyboxSphereMesh = CreateUvSphere(device, 1.0f, 48, 24, inward: true);
        PlanetGroundMesh = CreatePlanetSphereCap(device, 6360.0f, MathF.PI);
        PlanetPatchMesh = CreatePlanetSphereCap(device, 6360.0f, 25000.0f / 6360000.0f);
        _builtPlanetRadiusKm = 6360.0f;
    }

    public SceneMesh CreateHeightField(
        float minX, float maxX,
        float minZ, float maxZ,
        int segsX, int segsZ,
        Func<float, float, float> heightFn,
        float uvScale = 1.0f)
    {
        var verts = new MeshVertex[(segsZ + 1) * (segsX + 1)];
        var indices = new uint[segsZ * segsX * 6];
        float dx = (maxX - minX) / segsX;
        float dz = (maxZ - minZ) / segsZ;

        for (int iz = 0; iz <= segsZ; iz++)
        {
            float vz = (float)iz / segsZ;
            float z = minZ + vz * (maxZ - minZ);
            for (int ix = 0; ix <= segsX; ix++)
            {
                float ux = (float)ix / segsX;
                float x = minX + ux * (maxX - minX);
                float h = heightFn(x, z);
                verts[iz * (segsX + 1) + ix] = new MeshVertex
                {
                    Position = new Vector3(x, h, z),
                    Normal = Vector3.UnitY,
                    Uv = new Vector2(ux * uvScale, vz * uvScale)
                };
            }
        }

        // Central-difference smooth normals
        int stride = segsX + 1;
        for (int iz = 0; iz <= segsZ; iz++)
        {
            int iz0 = Math.Max(0, iz - 1);
            int iz1 = Math.Min(segsZ, iz + 1);
            for (int ix = 0; ix <= segsX; ix++)
            {
                int ix0 = Math.Max(0, ix - 1);
                int ix1 = Math.Min(segsX, ix + 1);
                float hL = verts[iz * stride + ix0].Position.Y;
                float hR = verts[iz * stride + ix1].Position.Y;
                float hD = verts[iz0 * stride + ix].Position.Y;
                float hU = verts[iz1 * stride + ix].Position.Y;
                float spanX = MathF.Max((ix1 - ix0) * dx, 1e-4f);
                float spanZ = MathF.Max((iz1 - iz0) * dz, 1e-4f);
                verts[iz * stride + ix].Normal = Vector3.Normalize(new Vector3((hL - hR) / spanX, 1.0f, (hD - hU) / spanZ));
            }
        }

        int k = 0;
        for (int z = 0; z < segsZ; z++)
        {
            for (int x = 0; x < segsX; x++)
            {
                uint a = (uint)(z * stride + x);
                uint b = a + 1;
                uint c = a + (uint)stride;
                uint d = c + 1;
                indices[k++] = a; indices[k++] = c; indices[k++] = b;
                indices[k++] = b; indices[k++] = c; indices[k++] = d;
            }
        }

        return new SceneMesh(_device, verts, indices);
    }

    public void EnsurePlanetRadius(float bottomRadiusKm)
    {
        if (MathF.Abs(bottomRadiusKm - _builtPlanetRadiusKm) < 1.0f)
            return;

        _device.WaitIdle();
        PlanetGroundMesh.Dispose();
        PlanetPatchMesh.Dispose();
        PlanetGroundMesh = CreatePlanetSphereCap(_device, bottomRadiusKm, MathF.PI);
        PlanetPatchMesh = CreatePlanetSphereCap(_device, bottomRadiusKm, 25000.0f / (bottomRadiusKm * 1000.0f));
        _builtPlanetRadiusKm = bottomRadiusKm;
    }

    private static SceneMesh CreateUvSphere(GraphicsDevice device, float radius, int segs, int rings, bool inward = false)
    {
        var verts = new List<MeshVertex>((rings + 1) * (segs + 1));
        var indices = new List<uint>(rings * segs * 6);

        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = v * MathF.PI;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            for (int x = 0; x <= segs; x++)
            {
                float u = (float)x / segs;
                float theta = u * MathF.PI * 2.0f;
                Vector3 n = new(
                    MathF.Cos(theta) * sinPhi,
                    cosPhi,
                    MathF.Sin(theta) * sinPhi);

                verts.Add(new MeshVertex
                {
                    Position = n * radius,
                    Normal = inward ? -n : n,
                    Uv = new Vector2(u, v)
                });
            }
        }

        int stride = segs + 1;
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < segs; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = a + (uint)stride;
                uint d = c + 1;

                if (inward)
                {
                    indices.Add(a); indices.Add(c); indices.Add(b);
                    indices.Add(b); indices.Add(c); indices.Add(d);
                }
                else
                {
                    indices.Add(a); indices.Add(b); indices.Add(c);
                    indices.Add(b); indices.Add(d); indices.Add(c);
                }
            }
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreateBox(GraphicsDevice device, float w, float h, float d)
    {
        float hx = w * 0.5f, hy = h * 0.5f, hz = d * 0.5f;
        var verts = new List<MeshVertex>(24);
        var indices = new List<uint>(36);

        void AddFace(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n)
        {
            uint baseIdx = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = p0, Normal = n, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = p1, Normal = n, Uv = new(1, 0) });
            verts.Add(new MeshVertex { Position = p2, Normal = n, Uv = new(1, 1) });
            verts.Add(new MeshVertex { Position = p3, Normal = n, Uv = new(0, 1) });
            indices.Add(baseIdx + 0); indices.Add(baseIdx + 1); indices.Add(baseIdx + 2);
            indices.Add(baseIdx + 0); indices.Add(baseIdx + 2); indices.Add(baseIdx + 3);
        }

        AddFace(new(-hx, -hy,  hz), new( hx, -hy,  hz), new( hx,  hy,  hz), new(-hx,  hy,  hz),  Vector3.UnitZ);
        AddFace(new( hx, -hy, -hz), new(-hx, -hy, -hz), new(-hx,  hy, -hz), new( hx,  hy, -hz), -Vector3.UnitZ);
        AddFace(new( hx, -hy,  hz), new( hx, -hy, -hz), new( hx,  hy, -hz), new( hx,  hy,  hz),  Vector3.UnitX);
        AddFace(new(-hx, -hy, -hz), new(-hx, -hy,  hz), new(-hx,  hy,  hz), new(-hx,  hy, -hz), -Vector3.UnitX);
        AddFace(new(-hx,  hy,  hz), new( hx,  hy,  hz), new( hx,  hy, -hz), new(-hx,  hy, -hz),  Vector3.UnitY);
        AddFace(new(-hx, -hy, -hz), new( hx, -hy, -hz), new( hx, -hy,  hz), new(-hx, -hy,  hz), -Vector3.UnitY);

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreateCone(GraphicsDevice device, float radius, float height, int radialSegs)
    {
        var verts = new List<MeshVertex>();
        var indices = new List<uint>();
        float hy = height * 0.5f;
        float slopeLen = MathF.Sqrt(radius * radius + height * height);
        float ny = radius / slopeLen;
        float nr = height / slopeLen;

        // Side triangles (CCW from outside)
        for (int i = 0; i < radialSegs; i++)
        {
            float a0 = (float)i / radialSegs * MathF.PI * 2.0f;
            float a1 = (float)(i + 1) / radialSegs * MathF.PI * 2.0f;
            float am = 0.5f * (a0 + a1);

            Vector3 p0 = new(MathF.Cos(a0) * radius, -hy, MathF.Sin(a0) * radius);
            Vector3 p1 = new(MathF.Cos(a1) * radius, -hy, MathF.Sin(a1) * radius);
            Vector3 apex = new(0.0f, hy, 0.0f);

            Vector3 n0 = new(MathF.Cos(a0) * nr, ny, MathF.Sin(a0) * nr);
            Vector3 n1 = new(MathF.Cos(a1) * nr, ny, MathF.Sin(a1) * nr);
            Vector3 nm = new(MathF.Cos(am) * nr, ny, MathF.Sin(am) * nr);

            uint b = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = p1, Normal = n1, Uv = new(1, 0) });
            verts.Add(new MeshVertex { Position = p0, Normal = n0, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = apex, Normal = nm, Uv = new(0.5f, 1) });
            indices.Add(b); indices.Add(b + 1); indices.Add(b + 2);
        }

        // Bottom cap
        uint centerIdx = (uint)verts.Count;
        verts.Add(new MeshVertex { Position = new(0, -hy, 0), Normal = -Vector3.UnitY, Uv = new(0.5f, 0.5f) });
        for (int i = 0; i < radialSegs; i++)
        {
            float a0 = (float)i / radialSegs * MathF.PI * 2.0f;
            float a1 = (float)(i + 1) / radialSegs * MathF.PI * 2.0f;
            uint b = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = new(MathF.Cos(a0) * radius, -hy, MathF.Sin(a0) * radius), Normal = -Vector3.UnitY, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = new(MathF.Cos(a1) * radius, -hy, MathF.Sin(a1) * radius), Normal = -Vector3.UnitY, Uv = new(1, 0) });
            indices.Add(centerIdx); indices.Add(b); indices.Add(b + 1);
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreateCylinder(GraphicsDevice device, float radius, float height, int radialSegs)
    {
        var verts = new List<MeshVertex>();
        var indices = new List<uint>();
        float hy = height * 0.5f;

        for (int i = 0; i < radialSegs; i++)
        {
            float a0 = (float)i / radialSegs * MathF.PI * 2.0f;
            float a1 = (float)(i + 1) / radialSegs * MathF.PI * 2.0f;
            Vector3 n0 = new(MathF.Cos(a0), 0, MathF.Sin(a0));
            Vector3 n1 = new(MathF.Cos(a1), 0, MathF.Sin(a1));

            uint b = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = new(n1.X * radius, -hy, n1.Z * radius), Normal = n1, Uv = new(1, 0) });
            verts.Add(new MeshVertex { Position = new(n0.X * radius, -hy, n0.Z * radius), Normal = n0, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = new(n0.X * radius,  hy, n0.Z * radius), Normal = n0, Uv = new(0, 1) });
            verts.Add(new MeshVertex { Position = new(n1.X * radius,  hy, n1.Z * radius), Normal = n1, Uv = new(1, 1) });
            indices.Add(b + 0); indices.Add(b + 1); indices.Add(b + 2);
            indices.Add(b + 0); indices.Add(b + 2); indices.Add(b + 3);
        }

        // Top & bottom caps
        uint topCenter = (uint)verts.Count;
        verts.Add(new MeshVertex { Position = new(0, hy, 0), Normal = Vector3.UnitY, Uv = new(0.5f, 0.5f) });
        uint botCenter = (uint)verts.Count;
        verts.Add(new MeshVertex { Position = new(0, -hy, 0), Normal = -Vector3.UnitY, Uv = new(0.5f, 0.5f) });

        for (int i = 0; i < radialSegs; i++)
        {
            float a0 = (float)i / radialSegs * MathF.PI * 2.0f;
            float a1 = (float)(i + 1) / radialSegs * MathF.PI * 2.0f;
            float c0 = MathF.Cos(a0) * radius, s0 = MathF.Sin(a0) * radius;
            float c1 = MathF.Cos(a1) * radius, s1 = MathF.Sin(a1) * radius;

            uint t = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = new(c1, hy, s1), Normal = Vector3.UnitY, Uv = new(1, 0) });
            verts.Add(new MeshVertex { Position = new(c0, hy, s0), Normal = Vector3.UnitY, Uv = new(0, 0) });
            indices.Add(topCenter); indices.Add(t); indices.Add(t + 1);

            uint bt = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = new(c0, -hy, s0), Normal = -Vector3.UnitY, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = new(c1, -hy, s1), Normal = -Vector3.UnitY, Uv = new(1, 0) });
            indices.Add(botCenter); indices.Add(bt); indices.Add(bt + 1);
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreateIcosahedronRock(GraphicsDevice device, float radius)
    {
        float t = (1.0f + MathF.Sqrt(5.0f)) * 0.5f;
        Vector3[] raw =
        [
            new(-1,  t,  0), new( 1,  t,  0), new(-1, -t,  0), new( 1, -t,  0),
            new( 0, -1,  t), new( 0,  1,  t), new( 0, -1, -t), new( 0,  1, -t),
            new( t,  0, -1), new( t,  0,  1), new(-t,  0, -1), new(-t,  0,  1),
        ];
        for (int i = 0; i < raw.Length; i++) raw[i] = Vector3.Normalize(raw[i]) * radius;

        int[] tris =
        [
            0,11,5,  0,5,1,   0,1,7,   0,7,10,  0,10,11,
            1,5,9,   5,11,4,  11,10,2, 10,7,6,  7,1,8,
            3,9,4,   3,4,2,   3,2,6,   3,6,8,   3,8,9,
            4,9,5,   2,4,11,  6,2,10,  8,6,7,   9,8,1
        ];

        var verts = new List<MeshVertex>(tris.Length);
        var indices = new List<uint>(tris.Length);
        for (int i = 0; i < tris.Length; i += 3)
        {
            Vector3 a = raw[tris[i]];
            Vector3 b = raw[tris[i + 1]];
            Vector3 c = raw[tris[i + 2]];
            Vector3 n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            uint idx = (uint)verts.Count;
            verts.Add(new MeshVertex { Position = a, Normal = n, Uv = new(0, 0) });
            verts.Add(new MeshVertex { Position = b, Normal = n, Uv = new(1, 0) });
            verts.Add(new MeshVertex { Position = c, Normal = n, Uv = new(0.5f, 1) });
            indices.Add(idx); indices.Add(idx + 1); indices.Add(idx + 2);
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreatePlane(GraphicsDevice device, float halfSize, int subdivisions)
    {
        int n = subdivisions;
        var verts = new List<MeshVertex>((n + 1) * (n + 1));
        var indices = new List<uint>(n * n * 6);

        for (int z = 0; z <= n; z++)
        {
            float vz = (float)z / n;
            float pz = (vz * 2.0f - 1.0f) * halfSize;
            for (int x = 0; x <= n; x++)
            {
                float ux = (float)x / n;
                float px = (ux * 2.0f - 1.0f) * halfSize;
                verts.Add(new MeshVertex
                {
                    Position = new Vector3(px, 0.0f, pz),
                    Normal = Vector3.UnitY,
                    Uv = new Vector2(ux, vz)
                });
            }
        }

        int stride = n + 1;
        for (int z = 0; z < n; z++)
        {
            for (int x = 0; x < n; x++)
            {
                uint a = (uint)(z * stride + x);
                uint b = a + 1;
                uint c = a + (uint)stride;
                uint d = c + 1;
                indices.Add(a); indices.Add(c); indices.Add(b);
                indices.Add(b); indices.Add(c); indices.Add(d);
            }
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    private static SceneMesh CreatePlanetSphereCap(GraphicsDevice device, float radiusKm, float thetaLength)
    {
        float radiusM = radiusKm * 1000.0f;
        const int segs = 160;
        const int rings = 72;
        var verts = new List<MeshVertex>((rings + 1) * (segs + 1));
        var indices = new List<uint>(rings * segs * 6);

        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = v * thetaLength;
            float sinPhi = MathF.Sin(phi);
            float cosPhi = MathF.Cos(phi);

            for (int x = 0; x <= segs; x++)
            {
                float u = (float)x / segs;
                float theta = u * MathF.PI * 2.0f;
                Vector3 n = new(
                    MathF.Cos(theta) * sinPhi,
                    cosPhi,
                    MathF.Sin(theta) * sinPhi);

                verts.Add(new MeshVertex
                {
                    Position = n * radiusM - new Vector3(0.0f, radiusM, 0.0f),
                    Normal = n,
                    Uv = new Vector2(u * 40.0f, v * 20.0f)
                });
            }
        }

        int stride = segs + 1;
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < segs; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = a + (uint)stride;
                uint d = c + 1;

                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(b); indices.Add(d); indices.Add(c);
            }
        }

        return new SceneMesh(device, CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(indices));
    }

    public void Dispose()
    {
        SphereMesh.Dispose();
        BoxMesh.Dispose();
        ConeMesh.Dispose();
        CylinderMesh.Dispose();
        DodecahedronMesh.Dispose();
        PlaneMesh.Dispose();
        SkyboxSphereMesh.Dispose();
        PlanetGroundMesh.Dispose();
        PlanetPatchMesh.Dispose();
    }
}
