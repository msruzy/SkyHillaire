#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(std140, set = 0, binding = 1) uniform FogUbo {
    mat4 uInvProj;
    mat4 uCameraWorld;
    vec4 uFogParams; // x = density, y = heightFalloff, z = baseHeight, w = maxOpacity
    vec4 uFogExtra;  // x = cameraHeightM, y = nightBlur, z = cubeSize, w = pmremMaxMip
} uFog;

layout(set = 0, binding = 2) uniform sampler2D uSceneColor;
layout(set = 0, binding = 3) uniform sampler2D uSceneDepth;
layout(set = 0, binding = 4) uniform samplerCube uSkyCube;
layout(set = 0, binding = 5) uniform samplerCube uPmremCube;

void main()
{
    vec4 baseColor = textureLod(uSceneColor, vUv, 0.0);
    float rawDepth = textureLod(uSceneDepth, vUv, 0.0).r;
    if (rawDepth >= 0.99999)
    {
        outColor = baseColor;
        return;
    }

    vec2 ndc = vUv * 2.0 - 1.0;
    vec4 viewH = uFog.uInvProj * vec4(ndc, rawDepth, 1.0);
    vec3 viewPos = viewH.xyz / viewH.w;
    float distM = length(viewPos);
    vec3 dir = normalize((uFog.uCameraWorld * vec4(normalize(viewPos), 0.0)).xyz);

    vec3 upN = normalize(uAtmo.upVector_gradeW.xyz);
    float rayUp = dot(dir, upN);

    float H = max(uFog.uFogParams.y, 0.01);
    float a = (uFog.uFogExtra.x - uFog.uFogParams.z) / H;
    float x = distM * rayUp / H;
    float lowest = a + min(x, 0.0);
    float ux = abs(x);
    float fraction = (ux < 1e-4)
        ? (1.0 - ux * (0.5 - ux / 6.0))
        : ((1.0 - exp(-ux)) / max(ux, 1e-4));

    float opticalDepth = uFog.uFogParams.x * 1e-3 * distM * exp(-max(lowest, -80.0)) * fraction;
    float amount = min(1.0 - exp(-opticalDepth), uFog.uFogParams.w);

    vec3 horiz = dir - upN * rayUp;
    float hLen = length(horiz);
    float minTanSharp = 1.0 / max(1.0, uFog.uFogExtra.z);
    vec3 sharpDir = normalize(horiz + upN * max(abs(rayUp), hLen * minTanSharp));
    vec3 fogColor = textureLod(uSkyCube, sharpDir, 0.0).rgb;

    float nightBlur = uFog.uFogExtra.y;
    if (nightBlur > 0.0)
    {
        float sinSun = dot(normalize(uAtmo.sunDirection_sunDiscCos.xyz), upN);
        float s0 = sin(-16.0 * PI / 180.0);
        float s1 = sin(-10.0 * PI / 180.0);
        float night = 1.0 - smoothstep(s0, s1, sinSun);
        if (night > 0.0)
        {
            float minTanNight = tan(3.0 * PI / 180.0);
            vec3 nightDir = normalize(horiz + upN * max(abs(rayUp), hLen * minTanNight));
            vec3 blurred = textureLod(uPmremCube, nightDir, nightBlur * uFog.uFogExtra.w).rgb;
            fogColor = mix(fogColor, blurred, night);
        }
    }

    outColor = vec4(mix(baseColor.rgb, fogColor, amount), baseColor.a);
}
