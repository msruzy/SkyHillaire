#version 450

layout(location = 0) in vec2 vUv;
layout(location = 0) out vec4 outColor;

layout(set = 0, binding = 0) uniform sampler2D hdrTex;
layout(set = 0, binding = 1) uniform sampler2D bloomTex;

layout(push_constant) uniform CompPush {
    vec4 p; // exposure, bloom strength, frame index, vignette
    vec4 q; // saturation, contrast, warmth, unused
} U;

vec3 agxContrast(vec3 x) {
    vec3 x2 = x * x;
    vec3 x4 = x2 * x2;
    return 15.5 * x4 * x2 - 40.14 * x4 * x + 31.96 * x4 - 6.868 * x2 * x + 0.4298 * x2 + 0.1191 * x - 0.00232;
}

vec3 agx(vec3 v) {
    const mat3 m = mat3(
        0.842479062253094, 0.0423282422610123, 0.0423756549057051,
        0.0784335999999992, 0.878468636469772, 0.0784336,
        0.0792237451477643, 0.0791661274605434, 0.879142973793104
    );
    const float minEv = -12.47393;
    const float maxEv = 4.026069;
    vec3 x = m * max(v, vec3(1e-10));
    x = clamp(log2(x), vec3(minEv), vec3(maxEv));
    x = (x - minEv) / (maxEv - minEv);
    return agxContrast(x);
}

vec3 agxEotf(vec3 v) {
    const mat3 mi = mat3(
        1.19687900512017, -0.0528968517574562, -0.0529716355144438,
        -0.0980208811401368, 1.15190312990417, -0.0980434501171241,
        -0.0990297440797205, -0.0989611768448433, 1.15107367264116
    );
    return mi * v;
}

vec3 agxLook(vec3 v, float sat, float power) {
    float l = dot(v, vec3(0.2126, 0.7152, 0.0722));
    vec3 p = pow(max(v, vec3(0.0)), vec3(power));
    return l + sat * (p - l);
}

float ign(vec2 p) {
    return fract(52.9829189 * fract(dot(p, vec2(0.06711056, 0.00583715))));
}

void main() {
    vec2 dims = vec2(textureSize(hdrTex, 0));
    ivec2 pc = ivec2(gl_FragCoord.xy);
    vec3 c = texelFetch(hdrTex, pc, 0).rgb;

    vec3 b = textureLod(bloomTex, vUv, 0.0).rgb * (1.0 / 8.0);
    c = mix(c, b, U.p.y);
    c *= U.p.x;

    vec2 d = (vUv - 0.5) * vec2(dims.x / max(dims.y, 1.0), 1.0);
    c *= 1.0 - U.p.w * dot(d, d);
    c *= vec3(1.0 + U.q.z, 1.0, 1.0 - U.q.z);

    float lum = dot(c, vec3(0.2126, 0.7152, 0.0722));
    c = mix(c, vec3(lum), smoothstep(0.7, 6.0, lum) * 0.55);

    vec3 o = agx(c);
    o = agxLook(o, U.q.x, U.q.y);
    o = agxEotf(o);

    float n = ign(gl_FragCoord.xy + U.p.z * 5.588238) +
              ign(gl_FragCoord.xy * 1.37 + 17.0 + U.p.z * 3.1) - 1.0;
    o += n / 255.0;

    outColor = vec4(clamp(o, vec3(0.0), vec3(1.0)), 1.0);
}
