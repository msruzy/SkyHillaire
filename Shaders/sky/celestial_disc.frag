#version 450
#extension GL_GOOGLE_include_directive : enable

#include "../common/atmosphere_common.glsl"

layout(location = 0) in vec3 vWorldRay;
layout(location = 1) in vec2 vLocalUv;
layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform AtmoUbo {
    AtmosphereData uAtmo;
};

layout(set = 0, binding = 2) uniform sampler2D uTransmittanceLut;

void main()
{
    vec3 dir = normalize(vWorldRay);
    vec3 up = normalize(uAtmo.upVector_gradeW.xyz);
    float bottomRadius = uAtmo.mieAbsorption_bottomRadius.w;
    float topRadius = uAtmo.absorptionExtinction_topRadius.w;
    float height = max(uAtmo.absorptionTentExtra.z, bottomRadius + 0.01);

    float cz = clamp(dot(dir, up), -1.0, 1.0);
    float hitsGround = raySphereIntersectNearest(up * height, dir, vec3(0.0), bottomRadius) >= 0.0 ? 0.0 : 1.0;

    vec3 T = height < topRadius
        ? textureLod(uTransmittanceLut, transmittanceLutParamsToUv(height, cz, bottomRadius, topRadius), 0.0).rgb
        : vec3(1.0);

    float r = length(vLocalUv * 2.0 - 1.0);
    float rim = max(0.02, fwidth(r));
    float mask = (1.0 - smoothstep(1.0 - rim, 1.0, r)) * hitsGround;
    outColor = vec4(T * uAtmo.sunColor_sunDiscCosInner.xyz * uAtmo.sunDiscParams.y, mask);
}
