using System.Numerics;
using System.Runtime.InteropServices;

namespace PmndrsSky.Sky;

[StructLayout(LayoutKind.Sequential)]
public struct AtmosphereUbo
{
    public Vector4 RayleighScattering_RayleighExpScale;
    public Vector4 MieScattering_MiePhaseG;
    public Vector4 MieExtinction_MieExpScale;
    public Vector4 MieAbsorption_BottomRadius;
    public Vector4 AbsorptionExtinction_TopRadius;
    public Vector4 GroundAlbedo_MultiScatterFactor;
    public Vector4 AbsorptionTent;
    public Vector4 AbsorptionTentExtra;

    public Vector4 SunDirection_SunDiscCos;
    public Vector4 SunColor_SunDiscCosInner;
    public Vector4 SunDiscParams;
    public Vector4 UpVector_GradeW;

    public Vector4 SkyLuminanceFactor_MilkyWayIntensity;
    public Vector4 MoonDirection_MoonDiscCos;
    public Vector4 MoonColor_MoonIntensity;
    public Vector4 MoonFlags;
    public Vector4 NightParams;

    public Matrix4x4 GradeMatrix;
    public Matrix4x4 MilkyWayMatrix;
}

[StructLayout(LayoutKind.Sequential)]
public struct CameraUbo
{
    public Matrix4x4 InvProj;
    public Matrix4x4 CameraWorld;
    public Vector4 CameraPosKm_KmPerSlice;
    public Vector4 DepthParams;
}

[StructLayout(LayoutKind.Sequential)]
public struct StarUbo
{
    public Matrix4x4 ViewProjNoTrans;
    public Matrix4x4 StarOrientation;
    public Vector4 StarParams;
    public Vector4 ScreenParams;
}

[StructLayout(LayoutKind.Sequential)]
public struct HazeUbo
{
    public Matrix4x4 InvProj;
    public Matrix4x4 CameraWorld;
    public Vector4 CameraPosKm_KmPerSlice;
    public Vector4 HazeParams;
    public Vector4 BlendParams;
}

[StructLayout(LayoutKind.Sequential)]
public struct HazeShadowUbo
{
    public Matrix4x4 InvProj;
    public Matrix4x4 CameraWorld;
    public Matrix4x4 LightViewProj;
    public Vector4 CameraPosKm_MaxDistM;
    public Vector4 CameraPosWorld_Steps;
}

[StructLayout(LayoutKind.Sequential)]
public struct FogUbo
{
    public Matrix4x4 InvProj;
    public Matrix4x4 CameraWorld;
    public Vector4 FogParams;
    public Vector4 FogExtra;
}

[StructLayout(LayoutKind.Sequential)]
public struct SceneCameraUbo
{
    public Matrix4x4 ViewProj;
    public Matrix4x4 LightViewProj;
    public Vector4 CameraPos_PmremMaxMip;
    public Vector4 SunLightColor_Intensity;
    public Vector4 MoonLightColor_Intensity;
    public Vector4 AmbientSky_Intensity;
    public Vector4 AmbientGround_Pad;
}

[StructLayout(LayoutKind.Sequential)]
public struct TonemapPush
{
    public float Exposure;
    public int ToneMapper;
    public float DitherStrength;
    public float Bits;
}

[StructLayout(LayoutKind.Sequential)]
public struct PmremDownsamplePush
{
    public uint DstSize;
}

[StructLayout(LayoutKind.Sequential)]
public struct PmremFisPush
{
    public uint OutSize;
    public uint Samples;
    public float Roughness;
    public float LodBias;
}

[StructLayout(LayoutKind.Sequential)]
public struct PmremIntegPush
{
    public uint OutSize;
    public uint SrcSize;
    public float Roughness;
    public float Pad;
}

[StructLayout(LayoutKind.Sequential)]
public struct GroundedSkyboxPush
{
    public Matrix4x4 ViewProj;
    public Vector4 CameraPos; // xyz = camera world pos (m), w = unused
    public Vector4 Params;    // x = heightM, y = radiusM, z = reflective (0/1), w = exposure
}

[StructLayout(LayoutKind.Sequential)]
public struct LutViewerPush
{
    public int Mode;       // 0 = 2D LUT, 1 = 3D RGB, 2 = 3D Alpha
    public float SliceW;
    public float Exposure;
    public float ApplySrgb;
}

