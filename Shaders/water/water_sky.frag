#version 450
#extension GL_GOOGLE_include_directive : enable

#include "water_common.glsl"

layout(location = 0) in vec2 vNdc;
layout(location = 0) out vec4 outColor;

layout(std140, set = 0, binding = 0) uniform FrameUbo {
    FrameData F;
};

layout(set = 0, binding = 1) uniform sampler2D transLUT;
layout(set = 0, binding = 2) uniform sampler2D skyLUT;

#include "water_sky_funcs.glsl"
#include "water_cloud_funcs.glsl"

void main() {
    vec3 dir = normalize(F.camFwd.xyz + vNdc.x * F.camRight.xyz + vNdc.y * F.camUp.xyz);
    float pixAng = 2.0 * length(F.camUp.xyz) * F.screen.w;
    vec3 d2 = dir;
    d2.y = max(d2.y, 0.0005);
    d2 = normalize(d2);

    CloudHit hl = hitLayer(d2, F.cloudP.x);
    float el = lowEdge(hl.q, hl.t * pixAng / hl.mu, 7);
    CloudHit hh = hitLayer(d2, 4.5);
    float eh = highEdge(hh.q, hh.t * pixAng / hh.mu, 6);
    vec2 aa = vec2(fwidth(el), fwidth(eh));

    float sunT = 1.0;
    vec4 cl = cloudLayers(d2, pixAng, aa, sunT);
    vec3 L = skyAtmo(d2) * (1.0 - cl.a) + cl.rgb + sunDisk(dir) * sunT;

    outColor = vec4(L, 1.0);
}
