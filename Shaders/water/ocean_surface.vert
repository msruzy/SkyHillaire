#version 450
#extension GL_GOOGLE_include_directive : enable

#include "water_common.glsl"

layout(location = 0) in vec4 aInst; // x0, z0, size, lod (per-instance)

layout(std140, set = 0, binding = 0) uniform FrameUbo {
    FrameData F;
};

layout(set = 0, binding = 3) uniform sampler2DArray dispTex;

layout(location = 0) out vec3 vRel;
layout(location = 1) out vec2 vXz;
layout(location = 2) out float vHeight;

void main() {
    uint vi = uint(gl_VertexIndex);
    uint n = uint(F.lodP.y);
    vec2 g = vec2(float(vi % (n + 1u)), float(vi / (n + 1u)));
    float spacing = aInst.z / float(n);
    vec2 xz = aInst.xy + g * spacing;

    // CDLOD morph towards the next coarser level
    float R = F.lodP.x * exp2(aInst.w);
    float d = distance(vec3(xz.x, 0.0, xz.y), F.camPos.xyz);
    float mk = clamp((d - 0.8 * R) / (0.2 * R), 0.0, 1.0);
    xz -= fract(g * 0.5) * 2.0 * spacing * mk;
    float eff = spacing * (1.0 + mk);

    vec3 disp = vec3(0.0);
    for (uint c = 0u; c < WATER_CASCADES; c++) {
        float texel = F.cascL[c >> 2u][int(c & 3u)] / WATER_TEX_N;
        float lod = log2(max(eff / texel, 1.0)) + 0.5;
        if (lod < WATER_LOGN) {
            vec2 uv = xz * F.cascInvL[c >> 2u][int(c & 3u)];
            disp += textureLod(dispTex, vec3(uv, float(c)), lod).xyz;
        }
    }

    vec3 world = vec3(xz.x + disp.x, disp.y, xz.y + disp.z);
    vRel = world - F.camPos.xyz;
    gl_Position = F.viewProj * vec4(vRel, 1.0);
    vXz = xz;
    vHeight = disp.y;
}
