#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 0, binding = 0) uniform sampler2D uLut2D;
layout(set = 0, binding = 1) uniform sampler3D uLut3D;

layout(push_constant) uniform LutViewPush {
    int uMode;       // 0 = 2D LUT, 1 = 3D LUT RGB slice, 2 = 3D LUT Alpha slice
    float uSliceW;   // normalized [0, 1] Z coordinate for 3D LUT
    float uExposure; // linear visualization gain
    float uApplySrgb;
} uPush;

vec3 linearToSrgb(vec3 c)
{
    vec3 lo = c * 12.92;
    vec3 hi = 1.055 * pow(max(c, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055;
    return mix(lo, hi, step(vec3(0.0031308), c));
}

void main()
{
    vec3 col;
    if (uPush.uMode == 0)
    {
        col = textureLod(uLut2D, vUv, 0.0).rgb * uPush.uExposure;
    }
    else
    {
        vec4 s = textureLod(uLut3D, vec3(vUv, uPush.uSliceW), 0.0);
        col = (uPush.uMode == 2) ? vec3(s.a) : (s.rgb * uPush.uExposure);
    }

    col = col / (1.0 + max(col, vec3(0.0)));
    if (uPush.uApplySrgb > 0.5)
    {
        col = linearToSrgb(clamp(col, 0.0, 1.0));
    }
    outColor = vec4(col, 1.0);
}
