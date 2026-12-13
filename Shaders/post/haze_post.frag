#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(std140, set = 0, binding = 1) uniform HazeUbo {
    mat4 uInvProj;
    mat4 uCameraWorld;
    vec4 uCameraPosKm_kmPerSlice; // xyz = planet-centered km, w = kmPerSlice
    vec4 uHazeParams;             // x = strength, y = policy (0=auto,1=ap,2=raymarch), z = apDistanceScale, w = resZ
    vec4 uBlendParams;            // x = altStartKm, y = altEndKm, z = shadowShaftsEnabled, w = debugMode
} uHaze;

layout(set = 0, binding = 2) uniform sampler2D uSceneColor;
layout(set = 0, binding = 3) uniform sampler2D uSceneDepth;
layout(set = 0, binding = 4) uniform sampler3D uAerialPerspectiveLut;
layout(set = 0, binding = 5) uniform sampler2D uTransmittanceLut;
layout(set = 0, binding = 6) uniform sampler2D uMultiScatterLut;
layout(set = 0, binding = 7) uniform sampler3D uGradeColorize;
layout(set = 0, binding = 8) uniform sampler3D uGradeFillGain;
layout(set = 0, binding = 9) uniform samplerCube uSkyCube;
layout(set = 0, binding = 10) uniform sampler2D uShadowDeficitTex;

void main()
{
    vec4 baseColor = textureLod(uSceneColor, vUv, 0.0);
    float rawDepth = textureLod(uSceneDepth, vUv, 0.0).r;
    bool isSky = rawDepth >= 0.99999;

    vec2 ndc = vUv * 2.0 - 1.0;
    vec4 viewH = uHaze.uInvProj * vec4(ndc, rawDepth, 1.0);
    vec3 viewPos = viewH.xyz / viewH.w;
    float distM = length(viewPos);
    float distKm = distM * 0.001 * uHaze.uHazeParams.z;

    vec3 worldRayDir = normalize((uHaze.uCameraWorld * vec4(normalize(viewPos), 0.0)).xyz);
    float luminanceScale = uAtmo.absorptionTentExtra.y;
    float strength = uHaze.uHazeParams.x;

    // 1. Aerial Perspective 3D Froxel LUT lookup
    float resZ = uHaze.uHazeParams.w;
    float kmPerSlice = uHaze.uCameraPosKm_kmPerSlice.w;
    float slice = distKm / max(kmPerSlice, 1e-4);
    float w = sqrt(clamp(slice / resZ, 0.0, 1.0));
    vec4 ap = textureLod(uAerialPerspectiveLut, vec3(vUv, w), 0.0);

    vec3 apRgb = ap.rgb * luminanceScale * strength;
    float apA = clamp(ap.a * strength, 0.0, 1.0);

    // 2. High-altitude / long-range raymarch fallback (Auto or Raymarch policy)
    float policy = uHaze.uHazeParams.y;
    float altKm = max(0.0, uAtmo.nightParams.z * 0.001);
    float altWeight = smoothstep(uHaze.uBlendParams.x, uHaze.uBlendParams.y, altKm);
    float coverageKm = resZ * kmPerSlice;
    float rangeWeight = smoothstep(coverageKm * 0.75, coverageKm, distKm);
    float raymarchWeight = policy > 1.5 ? 1.0 : (policy < 0.5 ? max(altWeight, rangeWeight) : 0.0);

    if (!isSky && raymarchWeight > 0.001)
    {
        vec3 startPos = uHaze.uCameraPosKm_kmPerSlice.xyz;
        float topRadius = uAtmo.absorptionExtinction_topRadius.w;
        float bottomRadius = uAtmo.mieAbsorption_bottomRadius.w;
        if (moveToTopAtmosphere(startPos, worldRayDir, topRadius))
        {
            float lenToAtmo = length(startPos - uHaze.uCameraPosKm_kmPerSlice.xyz);
            float tGround = raySphereIntersectNearest(startPos, worldRayDir, vec3(0.0), bottomRadius);
            float surfKm = (tGround > 0.0 && distKm > tGround * 0.998) ? max(distKm, tGround) : distKm;
            float marchKm = max(surfKm - lenToAtmo, 0.0);
            float hash01 = fract(sin(dot(vUv, vec2(12.9898, 78.233))) * 43758.5453);

            RaymarchResult rm = integrateScatteredLuminance(
                startPos,
                worldRayDir,
                normalize(uAtmo.sunDirection_sunDiscCos.xyz),
                uAtmo,
                uTransmittanceLut,
                uMultiScatterLut,
                48.0,
                false,
                true,
                marchKm,
                hash01,
                false);

            vec3 rmRgb = rm.L * luminanceScale * strength;
            float meanT = (rm.transmittance.x + rm.transmittance.y + rm.transmittance.z) / 3.0;
            float rmA = clamp((1.0 - meanT) * strength, 0.0, 1.0);

            apRgb = mix(apRgb, rmRgb, raymarchWeight);
            apA = mix(apA, rmA, raymarchWeight);
        }
    }

    // 3. Sun color, SkyGrade, and SkyLuminanceFactor matching SkyAtmosphereMesh
    apRgb *= uAtmo.sunColor_sunDiscCosInner.xyz;

    vec3 upVec = normalize(uAtmo.upVector_gradeW.xyz);
    vec3 sunDir = normalize(uAtmo.sunDirection_sunDiscCos.xyz);
    float vzc = clamp(dot(worldRayDir, upVec), -1.0, 1.0);
    float lvc = computeLightViewCosAngle(worldRayDir, upVec, sunDir);

    if (uAtmo.sunDiscParams.w > 0.5)
    {
        apRgb = applySkyGrade(apRgb, vzc, lvc, uAtmo, uGradeColorize, uGradeFillGain, apA);
    }
    apRgb *= uAtmo.skyLuminanceFactor_milkyWayIntensity.xyz;

    // 4. Composite over geometry and blend to sky cube at full attenuation
    vec3 composited = baseColor.rgb * (1.0 - apA) + apRgb;
    vec3 skyAtDir = textureLod(uSkyCube, worldRayDir, 0.0).rgb;
    composited = mix(composited, skyAtDir, apA);

    // 5. Optional shadowed haze light shafts
    if (uHaze.uBlendParams.z > 0.5)
    {
        vec3 deficit = textureLod(uShadowDeficitTex, vUv, 0.0).rgb;
        if (isSky)
        {
            vec3 skyShaft = deficit * strength * uAtmo.sunColor_sunDiscCosInner.xyz;
            if (uAtmo.sunDiscParams.w > 0.5)
            {
                skyShaft = applySkyGrade(skyShaft, vzc, lvc, uAtmo, uGradeColorize, uGradeFillGain, 0.0);
            }
            skyShaft *= uAtmo.skyLuminanceFactor_milkyWayIntensity.xyz;
            vec3 skyRemoved = min(skyShaft, max(baseColor.rgb, vec3(0.0)));
            outColor = vec4(baseColor.rgb - skyRemoved, baseColor.a);
            return;
        }
        else
        {
            vec3 geomRemoved = max(apRgb, vec3(0.0)) * clamp(deficit, vec3(0.0), vec3(1.0));
            outColor = vec4(composited - geomRemoved, baseColor.a);
            return;
        }
    }

    outColor = vec4(isSky ? baseColor.rgb : composited, baseColor.a);
}
