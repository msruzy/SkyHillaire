#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

struct StarInstance
{
    vec4 dirEq_flux;     // xyz = equatorial direction, w = flux
    vec4 tone_twinkle;   // x = tone, y = phase, z = speed, w = pad
};

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(std140, set = 0, binding = 1) uniform StarUbo {
    mat4 uViewProjNoTrans;
    mat4 uStarOrientation;
    vec4 uStarParams;   // x = intensity, y = sizePx, z = magContrast, w = contrast
    vec4 uScreenParams; // x = width, y = height, z = twinkle, w = pixelRatio
} uStars;

layout(std430, set = 0, binding = 2) readonly buffer StarBuffer {
    StarInstance stars[];
};

layout(set = 0, binding = 3) uniform sampler2D uTransmittanceLut;
layout(set = 0, binding = 4) uniform sampler2D uSkyViewLut;
layout(set = 0, binding = 5) uniform sampler3D uGradeColorize;
layout(set = 0, binding = 6) uniform sampler3D uGradeFillGain;

layout(location = 0) out vec2 vQuadUv;
layout(location = 1) out vec3 vStarEnergy;
layout(location = 2) out float vSigma;
layout(location = 3) out float vTone;

const vec2 QUAD_POS[6] = vec2[6](
    vec2(-0.5, -0.5), vec2(0.5, -0.5), vec2(0.5, 0.5),
    vec2(-0.5, -0.5), vec2(0.5, 0.5), vec2(-0.5, 0.5)
);

void main()
{
    StarInstance st = stars[gl_InstanceIndex];
    vec3 dirEq = st.dirEq_flux.xyz;
    float flux = st.dirEq_flux.w;
    float tone = st.tone_twinkle.x;
    float phase = st.tone_twinkle.y;
    float speed = st.tone_twinkle.z;

    vec3 dir = normalize((uStars.uStarOrientation * vec4(dirEq, 0.0)).xyz);
    vec3 up = normalize(uAtmo.upVector_gradeW.xyz);
    vec3 sunDir = normalize(uAtmo.sunDirection_sunDiscCos.xyz);

    float bottomRadius = uAtmo.mieAbsorption_bottomRadius.w;
    float topRadius = uAtmo.absorptionExtinction_topRadius.w;
    float viewHeight = max(uAtmo.absorptionTentExtra.z, bottomRadius + 0.01);
    float cz = clamp(dot(dir, up), -1.0, 1.0);

    bool hitsGround = raySphereIntersectNearest(up * viewHeight, dir, vec3(0.0), bottomRadius) >= 0.0;
    float openSky = hitsGround ? 0.0 : 1.0;

    vec2 tUv = transmittanceLutParamsToUv(viewHeight, cz, bottomRadius, topRadius);
    vec3 T = viewHeight < topRadius ? textureLod(uTransmittanceLut, tUv, 0.0).rgb : vec3(1.0);

    float lightViewCos = computeLightViewCosAngle(dir, up, sunDir);
    vec2 svSize = vec2(textureSize(uSkyViewLut, 0));
    vec2 svUv = skyViewLutParamsToUv(hitsGround, cz, lightViewCos, viewHeight, bottomRadius, svSize);
    vec3 skyColor = textureLod(uSkyViewLut, svUv, 0.0).rgb * uAtmo.absorptionTentExtra.y * uAtmo.sunColor_sunDiscCosInner.xyz;

    if (uAtmo.sunDiscParams.w > 0.5)
    {
        skyColor = applySkyGrade(skyColor, cz, lightViewCos, uAtmo, uGradeColorize, uGradeFillGain, 1.0);
    }
    skyColor *= uAtmo.skyLuminanceFactor_milkyWayIntensity.xyz;

    const float ENERGY_SCALE = 10.0;
    float sigmaBase = max(uStars.uStarParams.y * uStars.uScreenParams.w, 0.35);
    float compressedFlux = pow(max(flux, 1e-8), uStars.uStarParams.z);
    float S = ENERGY_SCALE * uStars.uStarParams.x * compressedFlux;

    // Horizon scintillation
    float airmass = 1.0 / max(cz, 0.15);
    float scin = 1.0 + uStars.uScreenParams.z * clamp((airmass - 1.0) * 0.25, 0.0, 1.0) *
                 sin(uAtmo.nightParams.w * speed + phase);

    // Core-clipping growth for very bright stars (matches SkyStars.ts)
    float twoPiS2 = 2.0 * PI * sigmaBase * sigmaBase;
    float peak = (S * scin * luminanceRec709(T)) / twoPiS2;

    float skyLum = luminanceRec709(skyColor);
    float contrastRatio = peak / (uStars.uStarParams.w * skyLum + 1e-12);
    float twilightFade = smoothstep(-2.0, 2.0, log2(max(contrastRatio, 1e-12)));

    vec3 energy = T * (S * scin * twilightFade * openSky);
    float sigma = sigmaBase * max(1.0, sqrt(max(peak, 1.0) * 0.4));

    vec2 q = QUAD_POS[gl_VertexIndex];
    vQuadUv = q + 0.5;
    vStarEnergy = energy;
    vSigma = sigma;
    vTone = tone;

    float maxE = max(energy.x, max(energy.y, energy.z));
    if (maxE <= 1e-4)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        return;
    }

    vec4 clipCenter = uStars.uViewProjNoTrans * vec4(dir, 0.0);
    if (clipCenter.w <= 0.0)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        return;
    }

    // Offset in NDC pixels (±3σ quad) on the far plane (z = w)
    vec2 ndcCenter = clipCenter.xy / clipCenter.w;
    vec2 quadSizeNdc = (sigma * 6.0) * (2.0 / uStars.uScreenParams.xy);
    gl_Position = vec4((ndcCenter + q * quadSizeNdc) * clipCenter.w, clipCenter.w, clipCenter.w);
}
