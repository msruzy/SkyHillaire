using System.Numerics;
using System.Runtime.InteropServices;

namespace PmndrsSky.Water;

[StructLayout(LayoutKind.Sequential)]
public struct WaterInt4
{
    public int X;
    public int Y;
    public int Z;
    public int W;

    public WaterInt4(int x, int y, int z, int w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }
}

/// <summary>
/// 384-byte Frame UBO matching FrameData in Shaders/water/water_common.glsl and FRAME_WGSL in common.js.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WaterFrameUbo
{
    public Matrix4x4 ViewProj;
    public Vector4 CamPos;
    public Vector4 CamRight;
    public Vector4 CamUp;
    public Vector4 CamFwd;
    public Vector4 SunDir;
    public Vector4 Screen;
    public Vector4 CascL0;
    public Vector4 CascL1;
    public Vector4 CascInvL0;
    public Vector4 CascInvL1;
    public Vector4 WindP0;
    public Vector4 WindP1;
    public Vector4 LodP;
    public Vector4 Post;
    public Vector4 Atmo;
    public Vector4 WaterCol;
    public Vector4 SssCol;
    public Vector4 FoamP;
    public Vector4 FogExt;
    public Vector4 CloudP;
}

/// <summary>
/// 224-byte Sim UBO matching SimData in Shaders/water/water_sim_common.glsl and SIM_STRUCT in sim.js.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WaterSimUbo
{
    public Vector4 L0;
    public Vector4 L1;
    public Vector4 KMin0;
    public Vector4 KMin1;
    public Vector4 KMax0;
    public Vector4 KMax1;
    public Vector4 FoamDecay0;
    public Vector4 FoamDecay1;
    public Vector4 FoamThresh0;
    public Vector4 FoamThresh1;
    public Vector4 Wind;
    public Vector4 Swell;
    public Vector4 Misc;
    public Vector4 TimeP;
}

/// <summary>
/// 144-byte Foam UBO matching FoamUbo in Shaders/water/foam_update.comp and FoamU in sim.js.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct WaterFoamUbo
{
    public WaterInt4 Snap0;
    public WaterInt4 Snap1;
    public Vector4 P0;
    public Vector4 P1;
    public Vector4 CascL0;
    public Vector4 CascL1;
    public Vector4 CascInvL0;
    public Vector4 CascInvL1;
    public Vector4 Drift;
}

[StructLayout(LayoutKind.Sequential)]
public struct WaterAtmoUbo
{
    public Vector4 Haze;
}

[StructLayout(LayoutKind.Sequential)]
public struct WaterBloomPush
{
    public Vector4 Texel;
}

[StructLayout(LayoutKind.Sequential)]
public struct WaterCompositePush
{
    public Vector4 P;
    public Vector4 Q;
}
