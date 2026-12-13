#version 450

layout(location = 0) in vec2 vQuadUv;
layout(location = 1) in vec3 vStarEnergy;
layout(location = 2) in float vSigma;
layout(location = 3) in float vTone;

layout(location = 0) out vec4 outColor;

const float PI = 3.1415926535897932;

void main()
{
    vec2 d = (vQuadUv - 0.5) * (vSigma * 6.0);
    float s2 = vSigma * vSigma;
    float psf = exp(-dot(d, d) / (2.0 * s2)) / (2.0 * PI * s2);
    vec3 tint = mix(vec3(1.0, 0.8, 0.6), vec3(0.78, 0.86, 1.0), vTone);
    outColor = vec4(tint * vStarEnergy * psf, 1.0);
}
